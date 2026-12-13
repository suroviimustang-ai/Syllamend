# Syllamend 0.9.0

VoxLoom Studio is now Syllamend. This release adds similar-voice search and
processing chains to the offline speech restoration and transcription workspace.

## Install or upgrade

| System | Download |
| --- | --- |
| Windows 10/11 x64 | [EXE installer](https://github.com/suroviimustang-ai/Syllamend/releases/download/v0.9.0/Syllamend-0.9.0-windows-x64.exe) |
| Ubuntu 24.04 x64 | [AppImage](https://github.com/suroviimustang-ai/Syllamend/releases/download/v0.9.0/Syllamend-0.9.0-linux-x86_64.AppImage) |
| macOS 15+ Apple Silicon | [DMG](https://github.com/suroviimustang-ai/Syllamend/releases/download/v0.9.0/Syllamend-0.9.0-macos-arm64.dmg) |

On Windows, run the installer. On Ubuntu, make the AppImage executable and open
it. On macOS, drag Syllamend.app into Applications. First launch imports existing
VoxLoom preferences and reuses previously downloaded models. Existing v1 model
ZIPs work with Models → Install pack. The interface starts in English for new
profiles and also supports Russian.

## Try the new tools

- Select a clear phrase and choose **Speech → Find similar voice**. Download
  WeSpeaker ResNet34 once through **Models**. Compare the reference with the
  ranked excerpts by ear and select an excerpt on the timeline.
- Use **Process → Processing chain…** to apply filters in order, mark speech and
  transcribe the detected fragments. Choose the active channel and start from the
  original or a previous result.
- Use **Process → Speech intelligibility…** to compare SQUIM estimates on the
  same speech excerpts before and after processing.

The compact downloads include the app and built-in filters. Optional weights
install through **Models**. SHA256SUMS.txt and the native build reports accompany
the release. Windows binaries are unsigned. The macOS app is unsigned by an
Apple Developer ID and has not been notarized.

[Installation guide](https://github.com/suroviimustang-ai/Syllamend/blob/v0.9.0/docs/DOWNLOADS.md) ·
[Model sources](https://github.com/suroviimustang-ai/Syllamend/blob/v0.9.0/docs/MODULES.md) ·
[Changelog](https://github.com/suroviimustang-ai/Syllamend/blob/v0.9.0/CHANGELOG.md)
