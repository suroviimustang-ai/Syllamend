# Syllamend Avalonia changes

Version numbers here describe the separate Windows desktop preview. They do
not replace classic Syllamend release numbers.

## 0.6.0 preview

- Restored separate, clickable sound event lanes, speech shading and
  vertical waveform zoom. Sessions remember the display scale.
- Restored per-channel SQUIM comparisons, excerpt counts and medians.
  Each excerpt can be played on either track and selected on the timeline.
- Added Ctrl+F transcript search, review filtering and keyboard audition.
  Restored text editing commands on right-click and an active project link.
- Added the full spoken language list from the bundled Whisper tokenizers
  to both the main window and the chain editor.
- Models now explains each pack and offers folder, source and recognizer
  actions. A missing pack has a shortcut to the relevant installation row.
- Fixed overlapping event labels, invalid CLAP query submission, mono
  channel selection and playback restarting on Escape.

## 0.5.0 preview

- Added local autosave, an interruption recovery picker, manual recovery
  points and separate ownership for concurrent windows.
- Added undo and redo for processing, speech tasks, marker changes, notes
  and chain edits. Sessions store both history directions and read older
  0.4 projects, including their single processing undo point.
- Added a local library of named chains with preview, load, append,
  rename, update and delete actions. Captured audio stays in the session.

## 0.4.0 preview

- Save an editable recording to one portable `.syllamend` file. The session
  embeds source and processed PCM, a processing undo point, noise profiles,
  all chain steps and filter settings.
- Restore independent channel selections, markers, notes, recognition
  history, latest subtitles, sound detections and monitoring settings.
- Open sessions through the File menu, drag and drop or a command line path.
  Ctrl+S saves the session, Ctrl+Shift+S saves another version and Ctrl+E
  exports audio.
- Added a save prompt before closing or replacing edited work. Session writes
  use a temporary file and the loader checks integrity and metadata before
  applying changes.

## 0.3.0 preview

- Added a full Windows x64 setup with a private .NET runtime, an isolated
  inference worker, all ten local model packs and the example recording.
  Classic Syllamend can remain installed.
- Added an editable transcript per channel, separate marker and note exports,
  and subtitles from the latest recognition run. The editor keeps completed
  phrases after cancellation. Review flags explain why a model output needs
  a second listen.
- Restored separate selections, markers, history and cursor positions when
  switching between stereo, left and right. Removed tiny extra markers
  caused by rounding speech boundaries to a different sample rate.
- Added the **All** checkbox for batch transcription and speech detection
  limited to a selection. Sound search now accepts a channel and interval,
  and reports times relative to the original recording.
- Added **Retry** for model installation, stricter Vosk folder checks,
  per-user download storage and an isolated online installation test.
- Fixed Windows character encoding for FlexSED logging and native Vosk
  model paths that contain Cyrillic. Added a test that loads every bundled
  model and exports WAV, FLAC and OGG.
- Remember the last folder opened, interface language, waveform scale and
  custom Vosk location. Saving and reopening an entire session is not yet supported.

## 0.2.0 preview

- Added a processing chain with 32 slots, independent filter settings, guidance
  in English and Russian, presets, short previews and one-step undo.
- Connected speech detection, Whisper and Vosk, sound and voice search,
  intelligibility estimation, audio and marker export and model management.

## Initial prototype

- Introduced the Avalonia Windows prototype, local processing bridge, stereo
  display, channel monitoring, waveform and spectrogram, and A/B playback.
