# Syllamend Avalonia 0.6.0 Preview

Restore a recording, mark speech and edit a timed transcript in one Windows
workspace. The preview installs alongside [Syllamend Classic](../README.md)
and uses its own preferences and model folder.

[**Explore the interactive feature map**](https://suroviimustang-ai.github.io/Syllamend/)
to see how a recording moves from cleanup to a timed transcript and what
each export contains. The guide runs in your browser without an installation.

![The English Avalonia workspace with five detected phrases, A/B waveforms and an editable transcript](screenshots/wave-en.png)

[Release downloads](https://github.com/suroviimustang-ai/Syllamend/releases/tag/avalonia-v0.6.0) ·
[Build from source](#engine-and-build) · [Changes](CHANGELOG.md) ·
[Feature comparison and limitations](PORTING.md) · [Model sources](../docs/MODULES.md)

## Install the Windows preview

1. Download the [Windows x64 installer](https://github.com/suroviimustang-ai/Syllamend/releases/download/avalonia-v0.6.0/Syllamend-Avalonia-Setup-0.6.0-Compact-win-x64.exe) and
   its [SHA-256 checksum](https://github.com/suroviimustang-ai/Syllamend/releases/download/avalonia-v0.6.0/Syllamend-Avalonia-Setup-0.6.0-Compact-win-x64.exe.sha256).
   The setup is unsigned. In PowerShell, open the download directory and
   compare the result below with the checksum before running setup.

   ```powershell
   Get-FileHash .\Syllamend-Avalonia-Setup-0.6.0-Compact-win-x64.exe -Algorithm SHA256
   ```

2. Run setup on Windows 10 or 11 x64. Choose English or Russian. Start
   **Syllamend Avalonia** from the Start menu. The compact installer
   includes the .NET runtime, a local audio engine, Silero VAD, RNNoise
   and a synthetic English demo. No separate Python or .NET install is needed.
3. Start with **Find speech** or a built-in filter. Open **Models** and
   install **Whisper Small** for multilingual transcription or
   **DeepFilterNet3** for neural cleanup. Installation checks the files
   and selects an individually downloaded recognizer. Optional models
   require an initial download or an imported ZIP pack.
4. Review the [model sources and licenses](../docs/MODULES.md) before use.
   Audio processing runs locally. Model downloads are explicit.
5. Uninstall from **Settings → Apps → Installed apps**. Personal preferences,
   recovery copies and downloaded models stay under
   %LOCALAPPDATA%\Syllamend-Avalonia.

## Try it

1. Open **Syllamend Avalonia** from the Start menu. Keep the
   application beside the `demo` directory. The local publish includes .NET 10.
2. The first screen shows synthetic English speech mixed with noise, a real
   DeepFilterNet3 result, and the unedited Whisper Small transcript. Click a
   phrase and press **Space**. Press **1**, **2**, **3** to hear the original,
   the current mix or what was removed. Playback never starts automatically.
3. Use **Open** or drop a local file on the window. Select Stereo, L or R. A solo
   channel plays in both ears. Each waveform lane scales independently for
   display. Uncheck **View → Auto scale waveforms** to compare amplitudes on
   a shared scale. Hold **Alt** and scroll to change waveform height from
   0.25× to 16×. **Alt+0** resets this multiplier. Badges show the
   combined display scale for each visible lane. Playback and export levels
   stay unchanged.
4. Pick a filter. The sliders icon beside its name opens its settings. Hover
   over each name, slider or number for guidance. **Apply** processes the
   current A or B track and the selected time range. Press **Esc** first to
   work on the whole recording. **+** adds a copy to the chain.
5. Choose A or B, then **Find speech**. Leave **All** checked to transcribe
   every marked phrase in order. It detects speech automatically if no markers exist.
   Uncheck **All** to transcribe just the selection. The channel selector
   recalls separate markers, selections and transcript drafts.
   The tag above the transcript identifies the source used in the last analysis.
   Choose **Process → Transcribe selection** for just the selected interval.
   **Edit** lets you add a marker, correct text or remove a marker.
   **Edit → Transcript history** restores earlier versions of the markers and
   text for the current recording without changing sound. Up to 12 earlier
   versions stay in memory. Open the transcript editor to add notes or compare
   multiple runs. Edit individual phrases to correct timed subtitles. Hover
   over a flagged phrase to review the model's suggestion and listen before saving.
6. **Save** keeps the editable session. **Export** lets you save A or B,
   full length or selection, in WAV, FLAC or
   OGG format with the original channel layout. Use **File** for TXT, SRT
   or JSON with timestamps. The original file path is protected.

The first launch uses English. **RU** and **EN** switch the interface language.
The preview saves this choice, waveform scaling, the last folder used for
opening audio and any custom Vosk folder
in `%LOCALAPPDATA%\Syllamend-Avalonia\preferences.json`. The verification
commands leave these settings untouched.
The language beside the recognition model controls speech recognition separately.
Choose **Auto** for automatic detection or pick a language by name. Whisper
Base and Small offer 99 explicit language choices. Large v3 Turbo adds
Cantonese. Switching from Cantonese to a model without that option resets
Whisper to Auto. Vosk uses the language of its own model. The same choices
apply in the processing chain.

| Input | Action |
| --- | --- |
| Space / Home / L | Play or pause / stop / toggle loop |
| Click / drag | Seek / select a time interval |
| Esc | Stop playback, or clear the selection when already stopped |
| Wheel / Shift + wheel | Zoom around the pointer / pan |
| Alt + wheel / Alt+0 | Adjust waveform height / reset vertical zoom |
| Ctrl+F | Find a phrase in the current channel's transcript |
| Z / F | Fit selection / fit recording |
| Ctrl+O / Ctrl+Shift+O | Open audio or session / open a session |
| Ctrl+S / Ctrl+Shift+S | Save session / save session as |
| Ctrl+E | Export A or B as audio |
| Ctrl+K | Open the processing chain and My chains |
| Ctrl+Z / Ctrl+Y or Ctrl+Shift+Z | Undo / redo in the main workspace |

## Save and reopen a session

1. Finish edits in the open panel. Choose **File → Save session** and give the
   file a name such as `Interview.syllamend`. **Ctrl+S** updates that file.
   Use **Ctrl+Shift+S** to keep a separate version before trying other filters.
2. To continue on this or another Windows PC running the preview, open the
   session with **Ctrl+O**, drop it on the editor or pass its path to the EXE.
   Playback stays paused at the saved cursor. You can move the original file
   without losing the ability to listen, edit, process and export.
3. Open **Chain** to review the restored order, bypass switches, selected step,
   filter parameters, noise profiles, input, scope and final speech task.
   The recognizer, spoken language, batch mode and Silero parameters travel
   with the recording.
4. Switch between channels to see each channel's markers, selected interval,
   playhead, edits, notes, latest timed captions and history. The session also
   keeps the current A/B or difference monitor, wet mix, level matching,
   repeat, zoom, waveform scaling, spectrogram mode, sound query and FlexSED
   results. **Ctrl+Z** restores the state before the last edit.

An asterisk in the window title marks unsaved edits. Before replacing the
recording or closing the window, choose **Save session**, **Discard** or
**Cancel**. Navigation alone can change the cursor and zoom. Save explicitly
to keep the current view.

The session contains the entire decoded recording in float32 PCM, including
audio outside the selection, the original path, the processed track when
present, edit history, any noise profiles and private text. Share an
exported clip if you only intend to share an excerpt. Keep the original
file separately for its encoded bytes and tags. Model weights, custom Vosk
folders, window size and interface language remain local. Reconnect a custom
Vosk folder through **Models** on a new computer.

Allow about 23 MB per minute for each stereo track at 48 kHz. Saving writes
a temporary sibling file, so leave room for another copy during replacement.
The reader checks the format, lengths, SHA-256 and settings before replacing
your current work. Limits are 1.5 GiB per audio block, 6 GiB of audio overall
and 64 MiB of metadata. Both the current and incoming project must fit in RAM.

### Autosave and recovery

**File → Autosave and recovery** controls a separate local copy of changed
work. The default interval is one minute. Choose 30 seconds, 1, 3 or 5 minutes,
or turn automatic backups off. **Back up now** creates a recovery point on
demand. The footer displays the most recent backup time. Keep using **Ctrl+S**
to save a named project. A backup never updates the named file.

After an interruption, open the app and choose **Recover**. The restored
session is unsaved. Use **Ctrl+S** to choose a location. Close the recovery
panel to decide later or delete a specific copy after confirmation. Copies
being edited in another window stay hidden. An ordinary save, confirmed
discard or normal exit clears the corresponding active backup. Closing the
recovery panel alone keeps the listed copies.

Backups include the full audio and text. They are stored unencrypted in
`%LOCALAPPDATA%\Syllamend-Avalonia\Recovery`. Leave room for a replacement
copy while the app is writing. Recovery can only restore the last complete
backup. Confirm changes in filter and marker dialogs to include them.
Typing in the transcript editor is backed up even with that editor open.

### Editing history

Use the arrows in **Speech cleanup** or **Edit → Undo / Redo**. The chain
dialog also has arrows for recent chain edits. One run, including follow-up
recognition, is one undo action. Chain changes, marker edits and transcript
notes have separate steps. Making a new edit clears the redo branch.
The history retains up to 24 steps across both directions. Older audio
versions roll off as the extra audio approaches 512 MiB, with room for a
single larger step. Session format limits can shorten the saved history.
This preview reads 0.4 and 0.5 sessions. Use **Save session as** to keep an
original for an older build. Previous versions may reject new settings,
including manual vertical zoom or additional language codes.

### Reuse a chain

1. Press **Ctrl+K**, set up the filters and final speech action, then choose
   **My chains**. Enter a name and click **Save current**.
2. Open another recording. Return to **My chains** and review the saved
   steps. **Load chain** replaces the editor steps and restores the speech
   detection settings, recognizer, language and final action. **Append steps**
   adds filters only. The current input, channel and selection remain yours.
3. Preview the result or run the chain. Use **Update**, **Rename** or
   **Delete** to manage saved entries. Library changes affect the local
   preset files independently of session edits.

Recipes are stored in `%LOCALAPPDATA%\Syllamend-Avalonia\Chains`. They
contain parameters only. Spectral Gate estimates the noise automatically
until you capture a sample from the new recording. The original noise
sample stays in the full session.

## From noisy audio to text

![Processing chain and speech options](screenshots/chain-empty-en.png)

1. Open **Chain**. Choose **A** for repeatable processing of the source or
   **B** to continue from the current mix. Verify the channel and time range.
2. Choose **Gentle speech cleanup**, **Mains hum** or **Speech with clicks**,
   then **Add preset**. Each preset appends three steps. Change the fundamental
   for mains hum if necessary. You can also add individual filters.
3. Click any step to edit it. The list runs from top to bottom. Uncheck a
   step to bypass it. Use the arrows to change the order. The copy and trash
   icons duplicate and remove a step. A chain holds up to 32 steps.
4. **Preview** renders up to ten seconds from the selection or cursor. Switch
   between before and after, match levels and close to keep editing. An
   adaptive filter may sound slightly different with more context.
5. Under **After filters**, keep **Audio only** or choose speech markers or
   markers with transcription. **Silero** changes the threshold and pause
   length. For transcription, choose Whisper and the spoken language or a
   local Vosk model. With no active steps, these two analysis modes work
   directly on the chosen input.
6. **Run chain** renders B. Each step receives the previous step's output.
   Partial edits use short edge fades. Other channels and existing edits
   outside the range are retained. On interruption the last completed step
   remains available. **Ctrl+Z** restores the previous audio, mix and markers.

**Strength** belongs to one filter. The separate **B mix** slider blends
the final track with the original across the whole recording, including
export. A new processing run starts the resulting mix at 100%. Matching
levels only affects monitoring. Δ is the difference before level matching.

| Processor | Useful for |
| --- | --- |
| DeepFilterNet3 / RNNoise | Speech in background noise. Check quiet voices in Δ. |
| Spectral Gate | Adaptive cleanup or a captured sample of noise. Select at least 0.1 s of background, open settings, capture and save. Clear the selection before processing a whole track. |
| Harmonic notch | Tunable hum frequency, number of harmonics including the first, optional low cut. |
| Speech equalizer | 320 Hz body, 3 kHz clarity, 8 kHz treble at sample rates above 16 kHz. |
| Speech leveler | Even out loud and quiet words after cleanup. |
| Remove clicks / De-esser / Pause expander | Short impulses, sibilants or noisy gaps. |
| Repair clipping | Experimental peak reconstruction. Listen for artifacts. |
| Loudness / Peak | Integrated LUFS or sample peak in dBFS. Use Peak for excerpts below 0.4 s. |

## Search and review

- Press **Ctrl+F** to search the text of timed phrases on the active channel.
  Matching ignores case. Use the review checkbox for flagged phrases and
  recognition errors. **↑ / ↓** move between hits, **Ctrl+Enter** plays or
  stops the result, and **Enter** selects it on the timeline. Search excludes
  free-form notes and earlier runs. Right-click in the phrase or transcript
  editor for text editing commands.
- Select 2–5 seconds from a single speaker and open **Similar voice**.
  Compare matches with the reference before selecting a result. Similarity
  does not establish identity.
- **Sound search** uses FlexSED and CLAP. Pick a channel and the full recording
  or selection. Enter up to six descriptions separated by commas. Event times
  stay relative to the original recording. Review the offline English translation of Russian
  requests before searching. Different labels have separate colored rows on
  the analyzed channel. Click a row to select its track, channel and interval,
  then press Space. **Process → Sound search results** reopens the list.
  Review detections by ear.
- **Intelligibility** estimates STOI using SQUIM over voiced excerpts.
  The current selection is used by default. Choose a passage of at least
  one second or switch to the full recording. Compare A and the current B
  mix side by side with their signed change and median per channel. Use the
  A and B buttons to audition the same passage, then click the waveform
  icon to select it. Missing scores appear as a dash. The median requires
  all sampled scores on that track. The score cannot tell you which words
  a listener understood.
- **Models** lists local files, source links and sizes. Choose **Install**
  to request a download or **Import ZIP** to install up to six Syllamend
  packs at once. A successful individual recognizer installation selects it.
  Importing ZIPs preserves your current choice. Select **Use** for a ready
  recognizer, including from inside an open chain. **Source** opens the
  upstream site. The folder icon opens that model's files, while **Models
  folder** opens the writable download location. Missing models offer a
  shortcut to the corresponding entry. Downloads require an explicit click.
  **Retry** can resume a partial transfer if supported by the server.
  Files are checked against the local catalog before activation.
  **Vosk folder** connects a compatible extracted model containing am, conf and graph.

## Engine and build

Use Windows x64, Python 3.11 x64, the .NET 10 SDK and Inno Setup 6.
Clone the entire repository. Run these commands from its root in
PowerShell. The worker uses the same Python dependencies as Classic.
See the [Windows build guide](../docs/BUILDING.md#windows) for prerequisites.

~~~powershell
py -3.11 -m venv .venv311
.\.venv311\Scripts\python.exe tools\install_dependencies.py
.\avalonia\build.ps1
.\avalonia\packaging\windows\build-engine.ps1 -Compact
.\avalonia\packaging\windows\build-offline.ps1 -Compact
~~~

The installer and checksum appear in **avalonia/release**. To try the
build directly, start **avalonia/app/Syllamend.Avalonia.exe**. Keep app,
engine and demo together. The synthetic audio, noise, reference cleanup
and example transcript are checked in so the first launch works offline.

For development, build just the desktop after installing Python dependencies.
When no bundled worker is present the app locates the repository's .venv311
and main.py. SYLLAMEND_CORE overrides that location with an absolute,
trusted path. The desktop uses Avalonia 12, NAudio and a float32 NPY bridge.

To make a personal full offline installer, first prepare all optional packs
in the repository's models folder using the [Windows instructions](../docs/BUILDING.md#windows).
Run both packaging scripts without -Compact. Rebuilding the frozen worker
replaces the generated **avalonia/engine** directory. Model licenses apply
separately. Public preview builds omit the ten optional packs.

## Verification

Change into **avalonia** before running checks. For a fresh compact build
use the following PowerShell command. It uses an isolated model folder and
checks the catalog, bundled VAD, spectral cleanup and RNNoise.

~~~powershell
$check = Start-Process .\app\Syllamend.Avalonia.exe -ArgumentList '--verify-compact artifacts' -PassThru -Wait -WindowStyle Hidden
Get-Content .\artifacts\compact-check.txt
if ($check.ExitCode) { throw 'Compact verification failed' }
~~~

For a full offline build use these additional checks. Run them in a disposable
checkout because core verification regenerates the demo cache.

```powershell
$exe = (Resolve-Path .\app\Syllamend.Avalonia.exe).Path
foreach ($test in '--verify-core demo','--verify-chain demo','--verify-tools demo','--capture artifacts','--verify-session artifacts','--capture-tools artifacts','--verify-workflow artifacts') {
    $process = Start-Process -FilePath $exe -ArgumentList $test -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "Check failed $test" }
}
```

The full verification sequence requires all local models. Core verification
regenerates the example cache and checks the two-channel recording, Whisper
Small, English Vosk, cleanup, WAV round trip, cancellation and source protection.
Tools verification imports a local copy of DeepFilterNet3 into a temporary
model library, then checks rejection of a modified pack. UI verification
renders the actual window, checks both languages, tooltips and stereo controls.
The first UI check writes `Stereo-session.syllamend` into the reports folder.
Run `--verify-session` in a second process with that folder to compare a
resaved file byte for byte, test invalid files, restore undo, and run the
saved filters without the original recording. The workflow test checks the
recovery store, autosave, undo and redo, and the chain library with temporary
user storage.
Check the `artifacts/*check.txt` reports for PASS and the device report
for the status of the silent playback test.
The two WAV inputs can be regenerated with the sibling project's Python
environment and `tools/make-demo.py` when its synthetic speech fixture is present.

Use `--verify-offline artifacts` to run all ten packs using only the bundled
engine with an empty custom model directory. The optional online check
`--verify-download artifacts` exercises the actual Install button in a
temporary model store and runs DeepFilterNet3 on the example. Set
`SYLLAMEND_QA_MODELS` to a comma-separated selection of `DeepFilterNet3`,
`vosk-en`, `wespeaker-resnet34`, `squim-objective`, `whisper-base` for more tests.
Set `SYLLAMEND_QA_RETRY=1` to also test recovery from a blocked download
cache in this isolated profile.

This preview has no automatic updates. Audio stays in memory, so try a
short recording first.
