using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using Microsoft.Data.Sqlite;

namespace VidLingo
{
    public static class Exporter
    {
        static readonly string[] Cols = { "English", "IPA", "Part of speech", "Arabic", "Definition", "Example (EN)", "Example (AR)", "Source video", "Time", "Added" };

        static string[] Row(VocabItem v)
        {
            return new[] { v.Word, v.Ipa, v.Pos, v.Ar, v.Definition, v.ExampleEn, v.ExampleAr, v.Source, Util.FmtTime(v.VideoTime), v.Added };
        }

        // ---------- CSV (opens in Excel, UTF-8 with BOM) ----------
        public static void Csv(List<VocabItem> items, string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", Cols.Select(Q)));
            foreach (var v in items) sb.AppendLine(string.Join(",", Row(v).Select(Q)));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }
        static string Q(string s) { return "\"" + (s ?? "").Replace("\"", "\"\"") + "\""; }

        // ---------- XLSX (hand-written minimal OOXML) ----------
        public static void Xlsx(List<VocabItem> items, string path)
        {
            if (File.Exists(path)) File.Delete(path);
            using var fs = new FileStream(path, FileMode.Create);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
            void Add(string name, string content)
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(content);
            }
            Add("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>");
            Add("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add("xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Vocabulary\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
            Add("xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/></cellXfs></styleSheet>");
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><cols><col min=\"1\" max=\"1\" width=\"18\" customWidth=\"1\"/><col min=\"2\" max=\"3\" width=\"14\" customWidth=\"1\"/><col min=\"4\" max=\"4\" width=\"28\" customWidth=\"1\"/><col min=\"5\" max=\"7\" width=\"46\" customWidth=\"1\"/><col min=\"8\" max=\"10\" width=\"22\" customWidth=\"1\"/></cols><sheetData>");
            void Row(int r, string[] cells, int style)
            {
                sb.Append("<row r=\"").Append(r).Append("\">");
                for (int c = 0; c < cells.Length; c++)
                {
                    var addr = ((char)('A' + c)).ToString() + r;
                    sb.Append("<c r=\"").Append(addr).Append("\" t=\"inlineStr\" s=\"").Append(style).Append("\"><is><t xml:space=\"preserve\">")
                      .Append(Esc(cells[c] ?? "")).Append("</t></is></c>");
                }
                sb.Append("</row>");
            }
            Row(1, Cols, 1);
            int n = 2;
            foreach (var v in items) Row(n++, Exporter.Row(v), 0);
            sb.Append("</sheetData></worksheet>");
            Add("xl/worksheets/sheet1.xml", sb.ToString());
        }

        static string Esc(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                if (ch == '&') sb.Append("&amp;");
                else if (ch == '<') sb.Append("&lt;");
                else if (ch == '>') sb.Append("&gt;");
                else if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') continue;
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        // ---------- Anki .apkg ----------
        static string H(string s) { return System.Net.WebUtility.HtmlEncode(s ?? ""); }

        // Media placeholders only resolve when the deck has those fields, so Anki leaves them empty otherwise.
        const string MediaHtml = "<div class='shot'>{{Image}}</div><div class='snd'>{{Audio}}</div>";

        /// <summary>A screenshot and an audio clip cut from the source video for one saved word.</summary>
        public class MediaClip
        {
            public string Image = "";
            public string Audio = "";
        }

        public static void Apkg(List<VocabItem> items, string path, string deckName = "VidLingo English", Dictionary<string, MediaClip> media = null)
        {
            bool withMedia = media != null && media.Count > 0;
            string tmp = Path.Combine(Path.GetTempPath(), "vidlingo_" + Guid.NewGuid().ToString("N") + ".anki2");
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long nowS = nowMs / 1000;
            long modelId = 1607392319000L + (Math.Abs((long)deckName.GetHashCode()) % 100000);
            long deckId = modelId + 1;
            using (var db = new SqliteConnection("Data Source=" + tmp + ";Pooling=False"))
            {
                db.Open();
                void Exec(string sql, params (string, object)[] ps)
                {
                    using var cmd = db.CreateCommand();
                    cmd.CommandText = sql;
                    foreach (var (k, v) in ps) cmd.Parameters.AddWithValue(k, v);
                    cmd.ExecuteNonQuery();
                }
                Exec(Schema);
                var fields = withMedia
                    ? new[] { "Word", "IPA", "POS", "Arabic", "Definition", "Example", "ExampleAr", "Source", "Image", "Audio" }
                    : new[] { "Word", "IPA", "POS", "Arabic", "Definition", "Example", "ExampleAr", "Source" };
                var flds = new JsonArray();
                for (int i = 0; i < fields.Length; i++)
                    flds.Add(new JsonObject { ["name"] = fields[i], ["ord"] = i, ["font"] = "Arial", ["size"] = 20, ["media"] = new JsonArray(), ["rtl"] = false, ["sticky"] = false });
                string css = ".card{font-family:Arial,Tahoma,sans-serif;font-size:22px;text-align:center;color:#222;background:#fff}.ar{direction:rtl;font-size:28px;color:#0b6b3a}.ipa{color:#777;font-size:16px}.pos{color:#7a5cff;font-size:14px}.ex{font-size:16px;color:#444;margin-top:10px}.def{font-size:16px;color:#555;margin-top:8px}";
                var tmpl = new JsonArray {
                    new JsonObject { ["name"] = "English to Arabic", ["ord"] = 0, ["qfmt"] = "<div style='font-size:34px'><b>{{Word}}</b></div><div class='ipa'>{{IPA}}</div><div class='pos'>{{POS}}</div>",
                        ["afmt"] = "{{FrontSide}}<hr id=answer><div class='ar'>{{Arabic}}</div><div class='def'>{{Definition}}</div><div class='ex'>{{Example}}<br>{{ExampleAr}}</div>" + MediaHtml + "<div class='ipa'>{{Source}}</div>",
                        ["bqfmt"] = "", ["bafmt"] = "", ["did"] = null, ["bfont"] = "", ["bsize"] = 0 },
                    new JsonObject { ["name"] = "Arabic to English", ["ord"] = 1, ["qfmt"] = "<div class='ar'>{{Arabic}}</div>",
                        ["afmt"] = "{{FrontSide}}<hr id=answer><div style='font-size:34px'><b>{{Word}}</b></div><div class='ipa'>{{IPA}}</div><div class='def'>{{Definition}}</div><div class='ex'>{{Example}}</div>" + MediaHtml,
                        ["bqfmt"] = "", ["bafmt"] = "", ["did"] = null, ["bfont"] = "", ["bsize"] = 0 }
                };
                var model = new JsonObject
                {
                    ["id"] = modelId, ["name"] = "VidLingo Word", ["type"] = 0, ["mod"] = nowS, ["usn"] = -1, ["sortf"] = 0, ["did"] = deckId,
                    ["tmpls"] = tmpl, ["flds"] = flds, ["css"] = css, ["latexPre"] = "\\documentclass[12pt]{article}\n\\special{papersize=3in,5in}\n\\usepackage[utf8]{inputenc}\n\\usepackage{amssymb,amsmath}\n\\pagestyle{empty}\n\\setlength{\\parindent}{0in}\n\\begin{document}\n",
                    ["latexPost"] = "\\end{document}", ["latexsvg"] = false, ["req"] = new JsonArray { new JsonArray { 0, "any", new JsonArray { 0 } }, new JsonArray { 1, "any", new JsonArray { 3 } } },
                    ["tags"] = new JsonArray(), ["vers"] = new JsonArray()
                };
                var models = new JsonObject { [modelId.ToString()] = model };
                JsonObject Deck(long id, string name) => new JsonObject
                {
                    ["id"] = id, ["name"] = name, ["mod"] = nowS, ["usn"] = -1, ["lrnToday"] = new JsonArray { 0, 0 }, ["revToday"] = new JsonArray { 0, 0 },
                    ["newToday"] = new JsonArray { 0, 0 }, ["timeToday"] = new JsonArray { 0, 0 }, ["collapsed"] = false, ["desc"] = "", ["dyn"] = 0, ["conf"] = 1,
                    ["extendNew"] = 10, ["extendRev"] = 50
                };
                var decks = new JsonObject { ["1"] = Deck(1, "Default"), [deckId.ToString()] = Deck(deckId, deckName) };
                var dconf = JsonNode.Parse(DConf);
                var conf = JsonNode.Parse("{\"activeDecks\":[1],\"addToCur\":true,\"collapseTime\":1200,\"curDeck\":1,\"curModel\":\"" + modelId + "\",\"dueCounts\":true,\"estTimes\":true,\"newBury\":true,\"newSpread\":0,\"nextPos\":1,\"sortBackwards\":false,\"sortType\":\"noteFld\",\"timeLim\":0}");
                Exec("INSERT INTO col VALUES(NULL,$crt,$mod,$scm,11,0,0,0,$conf,$models,$decks,$dconf,'{}')",
                    ("$crt", nowS - 86400), ("$mod", nowMs), ("$scm", nowMs), ("$conf", conf.ToJsonString()), ("$models", models.ToJsonString()),
                    ("$decks", decks.ToJsonString()), ("$dconf", dconf.ToJsonString()));
                long nid = nowMs, cid = nowMs;
                int due = 0;
                foreach (var v in items)
                {
                    MediaClip mc = null;
                    if (withMedia) media.TryGetValue((v.Word ?? "").ToLowerInvariant(), out mc);
                    string img = mc != null && mc.Image.Length > 0 ? "<img src=\"" + mc.Image + "\">" : "";
                    string snd = mc != null && mc.Audio.Length > 0 ? "[sound:" + mc.Audio + "]" : "";
                    var f = withMedia
                        ? new[] { H(v.Word), H(v.Ipa), H(v.Pos), H(v.Ar), H(v.Definition), H(v.ExampleEn), H(v.ExampleAr), H(v.Source), img, snd }
                        : new[] { H(v.Word), H(v.Ipa), H(v.Pos), H(v.Ar), H(v.Definition), H(v.ExampleEn), H(v.ExampleAr), H(v.Source) };
                    string flds2 = string.Join("\u001f", f);
                    string guid = Convert.ToBase64String(Compat.Sha1(Encoding.UTF8.GetBytes("vidlingo:" + v.Word))).Substring(0, 10).Replace('+', 'a').Replace('/', 'b');
                    long csum = Convert.ToInt64(Compat.Hex(Compat.Sha1(Encoding.UTF8.GetBytes(f[0]))).Substring(0, 8), 16);
                    Exec("INSERT INTO notes VALUES($id,$g,$mid,$mod,-1,'',$flds,$sfld,$csum,0,'')",
                        ("$id", nid), ("$g", guid), ("$mid", modelId), ("$mod", nowS), ("$flds", flds2), ("$sfld", f[0]), ("$csum", csum));
                    for (int ord = 0; ord < 2; ord++)
                    {
                        if (ord == 1 && string.IsNullOrWhiteSpace(v.Ar)) continue;
                        Exec("INSERT INTO cards VALUES($id,$nid,$did,$ord,$mod,-1,0,0,$due,0,0,0,0,0,0,0,0,'')",
                            ("$id", cid++), ("$nid", nid), ("$did", deckId), ("$ord", ord), ("$mod", nowS), ("$due", due));
                        due++;
                    }
                    nid++;
                }
                db.Close();
            }
            SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
            using (var fs = new FileStream(path, FileMode.Create))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(tmp, "collection.anki2");
                var mediaMap = new JsonObject();
                int mi = 0;
                if (withMedia)
                {
                    foreach (var kv in media)
                    {
                        foreach (var file in new[] { kv.Value.Image, kv.Value.Audio })
                        {
                            if (string.IsNullOrEmpty(file) || !File.Exists(file)) continue;
                            string name = mi + Path.GetExtension(file).ToLowerInvariant();
                            mediaMap[mi.ToString()] = Path.GetFileName(file);
                            zip.CreateEntryFromFile(file, name, System.IO.Compression.CompressionLevel.NoCompression);
                            mi++;
                        }
                    }
                }
                var e = zip.CreateEntry("media");
                using var w = new StreamWriter(e.Open());
                w.Write(mediaMap.ToJsonString());
            }
            try { File.Delete(tmp); } catch { }
        }

        const string Schema = @"
CREATE TABLE col (id integer primary key, crt integer not null, mod integer not null, scm integer not null, ver integer not null, dty integer not null, usn integer not null, ls integer not null, conf text not null, models text not null, decks text not null, dconf text not null, tags text not null);
CREATE TABLE notes (id integer primary key, guid text not null, mid integer not null, mod integer not null, usn integer not null, tags text not null, flds text not null, sfld integer not null, csum integer not null, flags integer not null, data text not null);
CREATE TABLE cards (id integer primary key, nid integer not null, did integer not null, ord integer not null, mod integer not null, usn integer not null, type integer not null, queue integer not null, due integer not null, ivl integer not null, factor integer not null, reps integer not null, lapses integer not null, left integer not null, odue integer not null, odid integer not null, flags integer not null, data text not null);
CREATE TABLE revlog (id integer primary key, cid integer not null, usn integer not null, ease integer not null, ivl integer not null, lastIvl integer not null, factor integer not null, time integer not null, type integer not null);
CREATE TABLE graves (usn integer not null, oid integer not null, type integer not null);
CREATE INDEX ix_notes_usn on notes (usn);
CREATE INDEX ix_cards_usn on cards (usn);
CREATE INDEX ix_revlog_usn on revlog (usn);
CREATE INDEX ix_cards_nid on cards (nid);
CREATE INDEX ix_cards_sched on cards (did, queue, due);
CREATE INDEX ix_revlog_cid on revlog (cid);
CREATE INDEX ix_notes_csum on notes (csum);";

        const string DConf = "{\"1\":{\"autoplay\":true,\"id\":1,\"lapse\":{\"delays\":[10],\"leechAction\":0,\"leechFails\":8,\"minInt\":1,\"mult\":0},\"maxTaken\":60,\"mod\":0,\"name\":\"Default\",\"new\":{\"bury\":true,\"delays\":[1,10],\"initialFactor\":2500,\"ints\":[1,4,7],\"order\":1,\"perDay\":20,\"separate\":true},\"replayq\":true,\"rev\":{\"bury\":true,\"ease4\":1.3,\"fuzz\":0.05,\"ivlFct\":1,\"maxIvl\":36500,\"minSpace\":1,\"perDay\":100},\"timer\":0,\"usn\":0}}";
    }
}
