# Syllamend desktop feature comparison

The reference is the [classic desktop](../voxloom/window.py).
This review covers the local Windows x64 [Avalonia 0.6 preview](README.md).
The two desktops use a shared processing engine. Matching controls do not
imply that every combination of audio, operating system and model has been tested.

## What is available

| Area | Classic workflow | Avalonia 0.6 |
| --- | --- | --- |
| Audio and transport | Load or drop audio, choose a channel, audition A/B or a time range | Open audio or sessions, play, pause, stop, repeat, A/B and removed signal, level matching. Escape stops playback before clearing a selection. |
| [Waveform](src/Timeline.cs) | Zoom, pan, amplitude, regions and event rows | Waveform and spectrogram, visible-lane autoscale, manual vertical multiplier, speech shading and [clickable event rows](src/Timeline.Events.cs). Click a sound to select the analyzed track, channel and time. |
| [Cleanup](src/Filters.cs) | Neural and spectral denoising, captured background, notch, speech EQ, dynamics, repairs, level | Ten cleanup and repair choices plus peak and integrated loudness normalization. The two level modes are in the filter list. Settings include parameter guidance. |
| [Chain](src/Studio.Chain.cs) | Three starting presets, reordered stages, speech and transcript follow-up | All three presets, bypass, preview, filter history, named chains, separate input and scope. An installed recognizer chosen inside Models also updates the open chain. |
| [Speech](src/Studio.Processing.cs) | Silero VAD, Whisper and Vosk, selected or all phrases | Channel-specific text, notes and markers. Whisper has Auto and the languages from the bundled [tokenizers](src/Studio.Languages.cs). Vosk uses its own language. |
| [Review](src/Studio.FindTranscript.cs) | Select a row, listen, correct text and save | Ctrl+F searches active-channel phrases with review filtering and audition. Timed phrase edits affect subtitles. Free-form notes stay separate. Right-click for text actions. |
| [Sound and voice search](src/Studio.Analysis.cs) | FlexSED, CLAP, optional translation, WeSpeaker | Original query labels, validated English descriptions, independent per-channel detections, comparison with a reference and optional low scores. Similarity cannot identify a person. |
| [Intelligibility](src/Studio.Intelligibility.cs) | Per-channel report and excerpt selection | Paired A/B scores, signed change, medians, sample counts, insufficient speech guidance, audition and navigation. The current B mix participates. |
| [Models](src/Studio.Models.cs) | Download, import, inspect files and use a recognizer | Open an upstream source or installed folder, copy a URL, install, retry, import ZIPs or choose a local Vosk model. A missing model offers a shortcut. |
| [Export](src/Studio.Export.cs) | WAV, FLAC, OGG, TXT, SRT and marker JSON | Both tracks or an excerpt, keeping the original channel count. Transcript editor and latest subtitles have separate commands. JSON retains the classic schema identifier for compatibility. |
| [Project](src/Studio.Session.cs) | Separate exports | Self-contained sessions, recovery copies, undo and redo across reopening, channel drafts and profiles. Save a separate copy when moving from older builds. |

## Remaining differences

- **Layout.** The classic [splitters and tabs](../voxloom/window.py)
  let users resize the workspace. The [preview layout](src/Studio.Layout.cs)
  switches density automatically with a minimum window of 940 × 530 logical
  units. The transcript is visible while editing, but the full editor,
  chain, search results and reports use overlay panels. There is no saved
  custom panel arrangement.
- **Navigation.** The classic [wheel bindings](../voxloom/timeline.py)
  and double-click-to-fit differ. The preview uses wheel to zoom, Shift
  to pan, Alt to adjust height and F or right-click to fit. Ctrl+S saves a
  session. Ctrl+E exports audio. The classic single processing undo has
  become the session-wide Ctrl+Z history.
- **Long recordings.** The current [painter](src/TrackPainter.cs) still
  scans the visible samples when rebuilding the waveform. Large sessions,
  history and reopening can require substantial RAM. The desktop does not
  yet use a disk-backed audio cache.
- **Platform.** The preview uses Windows playback and packaging. A local
  Windows installer is not a Linux or macOS release. Classic remains the
  starting point for those platforms.

## Suggested next iterations

1. **Resizable workspace.** Add splitters and a collapsible transcript or
   event pane. Keep the selected interval and playback state when switching
   panels. Test 1280 × 720 and high-DPI displays with both languages and
   a keyboard-only workflow.
2. **Long recordings.** Measure first render, pan latency and peak memory on
   30-, 60- and 120-minute stereo recordings. Cache per-channel waveform
   extrema and invalidate only edited ranges. Verify peaks and exported
   PCM against the current renderer before changing defaults.
3. **Move work from classic.** Preview marker JSON before import, verify
   duration, channel count and sample rate, and offer an undoable merge or
   replacement. Never open a source path taken directly from an imported file.
4. **Denoising decisions.** Compare several chains on one passage at matched
   listening levels. Include the removed signal, a before/after transcript
   and optional SQUIM scores. Keep the final choice with the listener.
