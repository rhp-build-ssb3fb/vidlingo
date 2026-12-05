# VidLingo

Free, open-source Windows 10/11 desktop app for learning English from your own video files, in the style of the Language Reactor browser extension.

**Status: built by GitHub Actions, NOT yet tested on Windows.** Please report problems as issues. A log is written to `%APPDATA%\VidLingo\log.txt`.

## What it does
- Plays MP4 / MKV (and most other formats) with LibVLC.
- Reads embedded subtitle tracks and external `.srt` / `.ass` / `.vtt` files. Image-based tracks (PGS, VobSub) are read with Windows OCR.
- Dual subtitles: English on top, Arabic below, synchronised. Arabic comes from an Arabic track or file; if none exists it is translated online (optional, cached).
- Every English subtitle word is clickable. A dictionary popup opens over the video: Arabic meaning, English definition, pronunciation, examples (with Arabic), synonyms, antonyms and word forms. Offline dictionary built from Wiktionary + WordNet + Tatoeba.
- Star words to save them. Saved words are highlighted in the subtitles. Vocabulary list (English / Arabic card view), dictionary search (English or Arabic), spaced-repetition review, export to Anki (.apkg), Excel (.xlsx) and CSV.

## Player features (v1.1)
- Drag and drop: video files (one or many) and subtitle files (.srt .ass .ssa .vtt) onto the window or the video.
- Seek: Left / Right 5 s, Shift 10 s, Ctrl 30 s, also as buttons (-30 -10 -5 +5 +10 +30). Click or drag the timeline. Hover the timeline for a thumbnail, time and the subtitle at that point. 0-9 keys jump to 0-90%. Go to time (Ctrl+G). Chapters.
- Speed 0.25x to 3x, frame step (. and ,), A-B loop (L), volume 0-150% (Up/Down, mouse wheel), mute, fullscreen (F, Enter, double-click) with auto-hiding controls.
- Playlist: all videos of the folder are queued in natural order, previous / next (PageUp / PageDown), auto-play next, add more videos, playlist tab.
- Resume position per file, recent files list.
- Audio track, English track and Arabic track switching (buttons or K / J / U keys).
- Subtitles: delay (Z / X, menu), size (+ / -), font, bold, background, vertical position, show / hide (V), hide Arabic line (H), audio delay.
- Screenshot (S, saved to Pictures\VidLingo), always on top (T), aspect ratio, copy subtitle text (Ctrl+C), keyboard shortcut list (F1).
- Language learning: previous / next line (A / D), replay line (R), loop the current line (C), pause after each line (B), transcript tab (click a line to jump), word click dictionary popup, saved words highlighted, review, Anki / Excel / CSV export.

## Learning system (v1.3)
- Word states, like Language Reactor's Smart Highlighting: Known (green), Marked to learn (purple), Don't learn (grey), Special (teal). A state is stored on the word itself, so its other forms follow it (plurals, conjugations). Right-click any subtitle word to set or clear its state, or use the state chips inside the dictionary popup.
- What to learn: a new panel tab that ranks the words of the current video by how often they appear, with All words / Marked / Saved tabs, search and state filters. Click the state pill on a row to cycle the word's state.
- PhrasePump: a sentence-by-sentence review, after Language Reactor's exercise of the same name. It takes sentences containing words you saved or marked (words due for review first) and asks Known / Learn / Don't learn, using the same states as the subtitles.
- Anki export with pictures and sound: when exporting to `.apkg` the app can cut a screenshot and a 3 second audio clip for each word from the video it came from, so the flashcard carries the scene and the pronunciation. Answer No for the old text-only deck.

## Keys
Press F1 in the app for the full list. Main ones: Space play/pause, Left/Right seek, A / D previous / next line, R replay line, C loop line, F fullscreen, Esc close popup.

## Install
Download `VidLingo-Setup-vX.Y.Z.exe` (small installer, includes the video engine) or the portable `.zip` from Releases. Needs Windows 10 (1903 or later) or Windows 11; it uses the .NET Framework 4.8 that Windows already has.
On first run the app offers to download two optional components, once: the offline dictionary (about 24 MB) and the video tools (ffmpeg, about 12 MB; for embedded subtitles, OCR and timeline thumbnails). You can also do it later from More > Components, or install them from the `vidlingo-pack-*.zip` files on the release page ("Install from a zip file").
For OCR of image subtitles Windows needs the English OCR language pack (Settings > Time & language > Language & region).

## Build
GitHub Actions (`.github/workflows/build.yml`) builds the dictionary (`tools/build_dict.py`), publishes the app and creates the release. Bump `VERSION` to release a new version.

Licence: GPL-3.0-or-later. See THIRD_PARTY_NOTICES.md.
