#!/usr/bin/env python3
"""Builds dict.db for VidLingo from open data:
 - Wiktionary via kaikki.org (CC BY-SA 4.0): definitions, IPA, audio, forms, Arabic translations
 - Princeton WordNet via NLTK (WordNet licence): synonyms, antonyms, fallback definitions
 - Tatoeba (CC BY 2.0 FR): English-Arabic example sentence pairs
usage: build_dict.py KAIKKI_JSONL OUT_DB [TATOEBA_DIR]"""
import sys, json, re, sqlite3, zlib, os, bz2, collections

kaikki, out = sys.argv[1], sys.argv[2]
tdir = sys.argv[3] if len(sys.argv) > 3 else None
TASHKEEL = re.compile('[\u064B-\u065F\u0670\u06D6-\u06ED\u0640]')
WORD = re.compile(r"^[a-zA-Z][a-zA-Z'\-]*$")
POSMAP = {'noun': 'n', 'verb': 'v', 'adj': 'a', 'adv': 'r'}

def ar_clean(s):
    s = TASHKEEL.sub('', s).strip()
    return s

from nltk.corpus import wordnet as wn
wn_words = set()
for l in wn.all_lemma_names():
    if WORD.match(l):
        wn_words.add(l.lower())
print('wordnet words', len(wn_words), flush=True)

def wn_info(w, pos_letter):
    syn, ant, defs, exs = [], [], [], []
    wp = {'n': wn.NOUN, 'v': wn.VERB, 'a': wn.ADJ, 'r': wn.ADV}[pos_letter]
    for ss in wn.synsets(w, pos=wp)[:6]:
        for l in ss.lemmas():
            n = l.name().replace('_', ' ')
            if n.lower() != w and n not in syn and l.name().lower() != w:
                if l.synset() is ss and any(x.name().lower() == w for x in ss.lemmas()):
                    syn.append(n)
            for a in l.antonyms():
                an = a.name().replace('_', ' ')
                if an not in ant and l.name().lower() == w:
                    ant.append(an)
        defs.append(ss.definition())
        exs.extend(ss.examples()[:1])
    return syn[:10], ant[:6], defs, exs

# ---------- Tatoeba ----------
pairs_by_word = {}
def load_tatoeba():
    if not tdir:
        return
    def rd(name):
        p = os.path.join(tdir, name)
        return bz2.open(p, 'rt', encoding='utf-8')
    ara = {}
    with rd('ara_sentences.tsv.bz2') as f:
        for line in f:
            p = line.rstrip('\n').split('\t')
            if len(p) >= 3:
                ara[p[0]] = p[2]
    links = {}
    with rd('ara-eng_links.tsv.bz2') as f:
        for line in f:
            p = line.rstrip('\n').split('\t')
            if len(p) >= 2 and p[0] in ara:
                links.setdefault(p[1], p[0])
    eng = {}
    with rd('eng_sentences.tsv.bz2') as f:
        for line in f:
            p = line.rstrip('\n').split('\t')
            if len(p) >= 3 and p[0] in links:
                eng[p[0]] = p[2]
    pairs = sorted(((e, ara[links[i]]) for i, e in eng.items() if 20 <= len(e) <= 110 and len(ara[links[i]]) <= 140), key=lambda x: len(x[0]))
    print('tatoeba pairs', len(pairs), flush=True)
    for en, ar in pairs:
        for tok in set(re.findall(r"[a-z][a-z'\-]*", en.lower())):
            lst = pairs_by_word.setdefault(tok, [])
            if len(lst) < 3:
                lst.append([en, ar])
load_tatoeba()

# ---------- Wiktionary ----------
words = {}      # w -> {pos -> block}
forms = {}      # form -> lemma
ar_rev = collections.defaultdict(set)
ipa_of, aud_of, hyp_of = {}, {}, {}

def add_ar(block, w, lst):
    for a in lst:
        a = ar_clean(a)
        if a and a not in block['r']:
            block['r'].append(a)

n = 0
with open(kaikki, encoding='utf-8', errors='ignore') as f:
    for line in f:
        try:
            d = json.loads(line)
        except Exception:
            continue
        if d.get('lang_code') != 'en':
            continue
        w0 = d.get('word', '')
        if not WORD.match(w0):
            continue
        w = w0.lower()
        pos = d.get('pos', '')
        # form-of lemma mapping
        lemma = None
        for s in d.get('senses', []):
            for k in ('form_of', 'alt_of'):
                if s.get(k):
                    lemma = s[k][0].get('word')
        if lemma and WORD.match(lemma) and lemma.lower() != w:
            forms.setdefault(w, lemma.lower())
            continue
        if w0 != w0.lower() and w0[1:] == w0[1:].lower() and w not in wn_words:
            pass
        n += 1
        pb = words.setdefault(w, {})
        block = pb.setdefault(pos, {'t': pos, 'g': [], 'e': [], 'r': [], 's': [], 'n': [], 'f': []})
        # syllables: Wiktionary carries real hyphenation, so the split is data and not a guess
        if w not in hyp_of:
            for hy in (d.get('hyphenations') or []):
                parts = [x for x in (hy.get('parts') or []) if x]
                if len(parts) > 1 and ''.join(parts).lower() == w:
                    hyp_of[w] = parts
                    break
        # ipa / audio
        for s in d.get('sounds', []):
            if 'ipa' in s and w not in ipa_of:
                ipa_of[w] = s['ipa']
            if 'mp3_url' in s and w not in aud_of:
                aud_of[w] = s['mp3_url']
        for s in d.get('senses', []):
            gl = s.get('glosses') or []
            if gl and len(block['g']) < 4 and gl[-1] not in block['g'] and len(gl[-1]) < 220:
                block['g'].append(gl[-1])
            for ex in s.get('examples', []):
                if ex.get('type', 'example') == 'example' and 15 <= len(ex.get('text', '')) <= 140 and len(block['e']) < 2 and ex['text'] not in block['e']:
                    block['e'].append(ex['text'])
            for t in s.get('translations', []):
                if t.get('lang_code') == 'ar' and t.get('word'):
                    add_ar(block, w, [t['word']])
            for k, dst in (('synonyms', 's'), ('antonyms', 'n')):
                for x in s.get(k, []):
                    if x.get('word') and x['word'] not in block[dst] and len(block[dst]) < 8:
                        block[dst].append(x['word'])
        for t in d.get('translations', []):
            if t.get('lang_code') == 'ar' and t.get('word'):
                add_ar(block, w, [t['word']])
        for k, dst in (('synonyms', 's'), ('antonyms', 'n')):
            for x in d.get(k, []):
                if x.get('word') and x['word'] not in block[dst] and len(block[dst]) < 8:
                    block[dst].append(x['word'])
        for fm in d.get('forms', []):
            fw = fm.get('form', '')
            tags = fm.get('tags', [])
            if WORD.match(fw) and 'alternative' not in tags and 'obsolete' not in tags and 'nonstandard' not in tags and 'table-tags' not in tags and 'inflection-template' not in tags:
                fl = fw.lower()
                if fl != w:
                    if fw not in block['f'] and len(block['f']) < 8:
                        block['f'].append(fw)
                    forms.setdefault(fl, w)
print('wiktionary entries', n, 'words', len(words), flush=True)

# ---------- assemble ----------
if os.path.exists(out):
    os.remove(out)
db = sqlite3.connect(out)
db.executescript("""
CREATE TABLE words(w TEXT PRIMARY KEY, j BLOB);
CREATE TABLE forms(f TEXT PRIMARY KEY, lemma TEXT);
CREATE TABLE arrev(a TEXT, w TEXT);
CREATE TABLE meta(k TEXT PRIMARY KEY, v TEXT);
""")
keep = set(words) & (wn_words | {w for w, pb in words.items() if any(b['r'] for b in pb.values())})
keep |= (wn_words & set(words))
cnt = 0
allw = sorted(keep | (wn_words - set(words)))
for w in allw:
    pb = words.get(w, {})
    blocks = []
    order = ['noun', 'verb', 'adj', 'adv']
    for pos in sorted(pb, key=lambda p: (0 if pb[p]['r'] else 1, order.index(p) if p in order else 9))[:5]:
        b = pb[pos]
        if pos in POSMAP:
            syn, ant, defs, exs = wn_info(w, POSMAP[pos])
            for x in syn:
                if x not in b['s'] and len(b['s']) < 10: b['s'].append(x)
            for x in ant:
                if x not in b['n'] and len(b['n']) < 6: b['n'].append(x)
            if not b['g']:
                b['g'] = defs[:3]
            if not b['e']:
                b['e'] = exs[:2]
        blocks.append({k: v for k, v in b.items() if v})
    if not blocks:
        for pl, pname in (('n', 'noun'), ('v', 'verb'), ('a', 'adj'), ('r', 'adv')):
            syn, ant, defs, exs = wn_info(w, pl)
            if defs:
                blocks.append({k: v for k, v in {'t': pname, 'g': defs[:3], 'e': exs[:2], 's': syn, 'n': ant}.items() if v})
    if not blocks:
        continue
    rec = {'p': blocks}
    if w in ipa_of: rec['i'] = ipa_of[w]
    if w in hyp_of: rec['h'] = hyp_of[w]
    if w in aud_of: rec['a'] = aud_of[w]
    if w in pairs_by_word: rec['x'] = pairs_by_word[w]
    db.execute('INSERT INTO words VALUES(?,?)', (w, zlib.compress(json.dumps(rec, ensure_ascii=False, separators=(',', ':')).encode('utf-8'), 9)))
    cnt += 1
    for b in blocks:
        for a in b.get('r', []):
            db.execute('INSERT INTO arrev VALUES(?,?)', (a, w))
fin = 0
kept_words = set(allw)
for f, l in forms.items():
    if l in kept_words and f not in kept_words:
        db.execute('INSERT OR IGNORE INTO forms VALUES(?,?)', (f, l)); fin += 1
db.execute('CREATE INDEX arrev_a ON arrev(a)')
db.execute("INSERT INTO meta VALUES('built','1')")
db.commit()
db.execute('VACUUM')
db.close()
print('words', cnt, 'forms', fin, 'size MB', os.path.getsize(out) / 1e6)
