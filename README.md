# VidLingo

Free, open-source Windows 10/11 desktop app for learning English from your own video files, in the style of the Language Reactor browser extension.

**Status: built by GitHub Actions, NOT yet tested on Windows.** Please report problems as issues. A log is written to `%APPDATA%\VidLingo\log.txt`.

## What it does
- Plays MP4 / MKV (and most other formats) with LibVLC.
- Reads embedded subtitle tracks and external `.srt` / `.ass` / `.vtt` files. Image-based tracks (PGS, VobSub) are read with Windows OCR.
- Dual subtitles: English on top, Arabic below, synchronised. Arabic comes from an Arabic track or file; if none exists it is translated online (optional, cached).
- Every English subtitle word is clickable. A dictionary popup opens over the video: Arabic meaning, English definition, pronunciation, examples (with Arabic), synonyms, antonyms and word forms. Offline dictionary built from Wiktionary + WordNet + Tatoeba.
- Star words to save them. Saved words are highlighted in the subtitles. Vocabulary list (English / Arabic card view), dictionary search (English or Arabic), spaced-repetition review, export to Anki (.apkg), Excel (.xlsx) and CSV.

## Keys
Space play/pause, Left/Right 5 s, A / D previous / next subtitle line, R replay line, F fullscreen, Esc close popup.

## Install
Download `VidLingo-Setup-vX.Y.Z.exe` (installer) or the portable `.zip` from Releases. No other install is needed (.NET, VLC and ffmpeg are bundled).
For OCR of image subtitles Windows needs the English OCR language pack (Settings > Time & language > Language & region).

## Build
GitHub Actions (`.github/workflows/build.yml`) builds the dictionary (`tools/build_dict.py`), publishes the app and creates the release. Bump `VERSION` to release a new version.

Licence: GPL-3.0-or-later. See THIRD_PARTY_NOTICES.md.
