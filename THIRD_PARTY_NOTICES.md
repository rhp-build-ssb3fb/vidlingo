# Third-party components

VidLingo itself is licensed under GPL-3.0-or-later (see LICENSE). It bundles or uses:

| Component | Use | Licence |
|---|---|---|
| LibVLC / VLC media player engine (VideoLAN) via LibVLCSharp | video and audio playback | LGPL-2.1-or-later (LibVLCSharp: LGPL-2.1) |
| FFmpeg (minimal static build compiled in CI from https://github.com/FFmpeg/FFmpeg, LGPL configuration; falls back to the BtbN shared LGPL build) | reading subtitle tracks, rendering image subtitles for OCR, thumbnails | LGPL-2.1-or-later (source: https://ffmpeg.org) |
| Microsoft.Data.Sqlite / SQLitePCLRaw | local databases | MIT / Apache-2.0 |
| PdfPig (UglyToad) | reading the text out of PDF files in Learn mode | Apache-2.0 |
| System.Speech | offline pronunciation (Windows speech engine) | MIT |
| .NET 8 runtime, WPF | application runtime | MIT |
| Windows.Media.Ocr | OCR of image subtitles (part of Windows, not redistributed) | Windows licence |
| Wiktionary data via kaikki.org (wiktextract) | definitions, IPA, Arabic translations, word forms, audio links | CC BY-SA 4.0 and GFDL. Entries are derived from Wiktionary contributors, https://en.wiktionary.org |
| Princeton WordNet 3.0 (via NLTK) | synonyms, antonyms, fallback definitions | WordNet 3.0 licence (permissive, attribution) |
| Tatoeba | English-Arabic example sentence pairs | CC BY 2.0 FR, https://tatoeba.org |
| Wikimedia Commons pronunciation recordings (linked online, not bundled) | optional human audio | per-file CC licences |
| Google Translate web endpoint / MyMemory | optional online fallback (only if no Arabic subtitle exists or a word has no offline Arabic) | their own terms; the unofficial Google endpoint can stop working at any time |

The dictionary file (data/dict.db) is a derived database of the CC BY-SA sources above and is shared under CC BY-SA 4.0.
