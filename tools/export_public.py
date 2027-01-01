"""Create a new, allowlisted source tree. Never export the working directory wholesale."""

import argparse
import hashlib
import json
import re
import shutil
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOP = (
    ".editorconfig",
    ".gitattributes",
    "PSScriptAnalyzerSettings.psd1",
    "requirements-dev.txt",
    "README.md",
    "LICENSE",
    "THIRD_PARTY_NOTICES.md",
    "CHANGELOG.md",
    "CONTRIBUTING.md",
    "SECURITY.md",
    ".gitignore",
    "pyproject.toml",
    "requirements.txt",
    "requirements-neural.txt",
    "requirements-flexsed.txt",
    "requirements-lock.txt",
    "model-sources.json",
    "main.py",
    "run.ps1",
    "build.ps1",
    "build-flexsed.ps1",
    "Syllamend.spec",
)
TOOLS = (
    "check_style.py",
    "check_powershell.ps1",
    "prepare_models.py",
    "prepare_flexsed.py",
    "prepare_query_translation.py",
    "prepare_assets.py",
    "prepare_speech_fixture.ps1",
    "collect_licenses.py",
    "check_qt_imports.py",
    "verify_release.py",
    "finalize_flexsed_release.py",
    "check_startup.py",
    "recipe_chain_dsp.py",
    "export_public.py",
    "install_dependencies.py",
    "ci_install.py",
    "doctor.py",
    "build_portable.py",
    "build_model_packs.py",
    "package_release.py",
    "prepare_speech_fixture.py",
    "prepare_vosk_fixture.py",
    "run_strong_noise_demo.py",
    "verify_native_bundle.py",
    "check_package.py",
    "release_assets.py",
    "windows_runtime.py",
)
DOCS = (
    "feature-map/index.html",
    "ARCHITECTURE.md",
    "RELEASING.md",
    "LICENSES.md",
    "BUILDING.md",
    "CODING_STANDARDS.md",
    "PUBLISHING.md",
    "DOWNLOADS.md",
    "MODULES.md",
    "CLEANUP_GUIDE.md",
    "DEMO.md",
    "STRONG_NOISE_DEMO.md",
    "RELEASE_NOTES.md",
)


# Keep generated builds, user sessions, recordings and QA logs out of source
# distributions. New desktop files must be reviewed and listed individually.
AVALONIA_SOURCES = (
    ".gitignore",
    "build.ps1",
    "CHANGELOG.md",
    "PORTING.md",
    "README.md",
    "packaging/windows/build-engine.ps1",
    "packaging/windows/build-offline.ps1",
    "packaging/windows/collect-desktop-notices.ps1",
    "packaging/windows/engine.py",
    "packaging/windows/engine.spec",
    "packaging/windows/Syllamend-Avalonia.iss",
    "src/Audio.cs",
    "src/ChainChecks.cs",
    "src/Checks.cs",
    "src/Engine.cs",
    "src/Engine.Tools.cs",
    "src/Filters.cs",
    "src/inspect_models.py",
    "src/OfflineChecks.cs",
    "src/Processing.cs",
    "src/Program.cs",
    "src/RecoveryStore.cs",
    "src/RecoveryStoreChecks.cs",
    "src/SessionFile.cs",
    "src/SessionFileChecks.cs",
    "src/Studio.Analysis.cs",
    "src/Studio.Capture.cs",
    "src/Studio.Chain.cs",
    "src/Studio.ChainLibrary.cs",
    "src/Studio.ChainLibraryChecks.cs",
    "src/Studio.cs",
    "src/Studio.Dialogs.cs",
    "src/Studio.DownloadCheck.cs",
    "src/Studio.Export.cs",
    "src/Studio.FindTranscript.cs",
    "src/Studio.FindTranscriptChecks.cs",
    "src/Studio.History.cs",
    "src/Studio.Intelligibility.cs",
    "src/Studio.IntelligibilityChecks.cs",
    "src/Studio.Languages.cs",
    "src/Studio.Layout.cs",
    "src/Studio.Menu.cs",
    "src/Studio.ModelActionChecks.cs",
    "src/Studio.ModelActions.cs",
    "src/Studio.Models.cs",
    "src/Studio.Playback.cs",
    "src/Studio.Preview.cs",
    "src/Studio.Processing.cs",
    "src/Studio.Recovery.cs",
    "src/Studio.Session.cs",
    "src/Studio.SessionChecks.cs",
    "src/Studio.SessionFilters.cs",
    "src/Studio.SessionIO.cs",
    "src/Studio.SessionSpeech.cs",
    "src/Studio.SoundLaneChecks.cs",
    "src/Studio.Startup.cs",
    "src/Studio.Transcript.cs",
    "src/Studio.WorkflowChecks.cs",
    "src/Syllamend.Avalonia.csproj",
    "src/Timeline.cs",
    "src/Timeline.Events.cs",
    "src/Timeline.Gain.cs",
    "src/Timeline.GainChecks.cs",
    "src/TrackPainter.cs",
    "src/Transport.cs",
    "src/Ui.cs",
    "tools/make-demo.py",
)

# Synthetic speech, the two cached demo tracks, their transcript and reviewed
# screenshots. Pin all eight so a local replacement cannot be published by name.
AVALONIA_FIXTURES = {
    "avalonia/demo/deepfilter.npy": "76fc5eedf4e0038cd990693d97acda9267f976a02c9d659c36262fd3c2095ec0",
    "avalonia/demo/source.npy": "fae084ea4a2e60f151ae5f463d1e76444b39177d8bb8fbdb1b3f2d99993fcda4",
    "avalonia/demo/Stereo test.wav": "833fa162cd03c4b5781dbcc284c666e08e0b11c1fe3891cad00c719572cb17ae",
    "avalonia/demo/transcript.json": "66e62c88f9385dbd4bcea76226ae8b1fced9e69983d41f38e2f081aacc0912fc",
    "avalonia/demo/Voice in noise.wav": "b2efeb8a37f1461ecad74fe743aa0d4ab14b1a00ce08a2c2cbcecc0bc3e28fdf",
    "avalonia/screenshots/chain-empty-en.png": "958dcaa7c159f486b9b84c24d0023026229714837703b294b75cac0c14e8471a",
    "avalonia/screenshots/startup-en.png": "3c9ca2000a16abcdf1c21b7ababb50cbd6933d19f789e37bb04b741af18a737a",
    "avalonia/screenshots/wave-en.png": "faf0dae726c3aad0d456661ab3d679d80f0523986c05d08c3b9eeb99a70234e7",
}

PUBLIC_DEMO_AUDIO = {
    "assets/benchmarks/strong-noise/audio/00-clean.wav": "f5ae7c53857f0629eaa9d0513cfe850c86f126cf8b923526a57f979eac261850",
    "assets/benchmarks/strong-noise/audio/01-noisy.wav": "3b1211ac34afb22d9509c55604d377d97b395ac1e40118f648f8910640deeee2",
    "assets/benchmarks/strong-noise/audio/02-notch.wav": "cce31d5c9b9261dc6b111ec65b7cc755370ed8fabf8ab574561920d77adb3f5b",
    "assets/benchmarks/strong-noise/audio/03-speech-eq.wav": "207ed91439961340713cbca79f7a45de089e25536ae833870295eda43352b006",
    "assets/benchmarks/strong-noise/audio/04-spectral-adaptive.wav": "4829b079ae78c9942cfa0b9228aea82b3c3f8b3f69186d216b1b2c7341a0330f",
    "assets/benchmarks/strong-noise/audio/05-spectral-profile.wav": "921568a6652be69d636802a5d84d2911cc8e493726d0f7b53f872725b3b2fe18",
    "assets/benchmarks/strong-noise/audio/06-rnnoise.wav": "a97b7dda21aa48bccc33de9e437fe3cbe133ba4c2d07afefb1ded675468a15da",
    "assets/benchmarks/strong-noise/audio/07-deepfilter-80.wav": "3dfa3f70eb7cf266f1f70d4b6aaed003dd191f69b562f7e4e8283144cb3cb115",
    "assets/benchmarks/strong-noise/audio/08-deepfilter-100.wav": "29747926c1d330e3f58ba76ed7f558b2c374a1faf0bfe7c710469317876f9e86",
    "assets/benchmarks/strong-noise/audio/09-chain.wav": "b076cbcc47b298a193db7de415ea39272bffe918157a1780fbeeb2b60caaa0d4",
}


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def export(destination):
    destination.mkdir(parents=True, exist_ok=False)
    paths = [ROOT / name for name in TOP]
    paths += [ROOT / "tools" / name for name in TOOLS]
    paths += [ROOT / "docs" / name for name in DOCS]
    paths += [ROOT / "avalonia" / name for name in AVALONIA_SOURCES]
    paths += [ROOT / name for name in AVALONIA_FIXTURES]
    paths += [ROOT / "packaging/Syllamend-FlexSED.iss"]
    paths += [
        ROOT / "packaging/Syllamend-Compact.iss",
        ROOT / "packaging/Syllamend-Upgrade.iss",
        ROOT / "packaging/Syllamend.iss",
        ROOT / "packaging/tool-sources.json",
    ]
    for folder in ("voxloom", "tests", "assets", "licenses", ".github"):
        paths += [
            p
            for p in (ROOT / folder).rglob("*")
            if p.is_file()
            and "__pycache__" not in p.parts
            and p.suffix not in (".pyc", ".log")
        ]
    manifest = []
    for source in sorted(set(paths)):
        relative = source.relative_to(ROOT)
        if relative.parts[0] == "avalonia" and source.resolve() != source:
            raise ValueError(f"Unexpected link in desktop sources: {relative}")
        approved = AVALONIA_FIXTURES.get(relative.as_posix())
        if approved is not None:
            if digest(source) != approved:
                raise ValueError(f"Unreviewed desktop fixture: {relative}")
        elif source.suffix.lower() in (
            ".wav",
            ".flac",
            ".mp3",
            ".ogg",
            ".aac",
            ".m4a",
            ".srt",
            ".pt",
            ".pth",
            ".npy",
            ".npz",
            ".bin",
            ".safetensors",
        ):
            if PUBLIC_DEMO_AUDIO.get(relative.as_posix()) != digest(source):
                raise ValueError(
                    f"Private/binary data in public source list: {relative}"
                )
        if source.stat().st_size >= 95 * 1024**2:
            raise ValueError(f"File too large for public sources: {relative}")
        if source.suffix not in (".png", ".ico", ".icns", ".wav", ".npy"):
            content = source.read_text(encoding="utf-8-sig", errors="replace")
            # Literal local-user paths and likely credential formats, not generic examples.
            if re.search(
                r"(?i)[a-z]:[/\\]Users[/\\]sever|gh[pousr]_[A-Za-z0-9]{30,}|hf_[A-Za-z0-9]{30,}",
                content,
            ):
                raise ValueError(f"Potential private information: {relative}")
        target = destination / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, target)
        manifest.append(
            dict(
                path=relative.as_posix(),
                bytes=target.stat().st_size,
                sha256=digest(target),
            )
        )
    (destination / "SOURCE_MANIFEST.json").write_text(
        json.dumps(manifest, indent=2), encoding="utf-8"
    )
    archive = destination.parent / (destination.name + ".zip")
    with zipfile.ZipFile(
        archive, "x", compression=zipfile.ZIP_DEFLATED, compresslevel=9
    ) as zf:
        for path in sorted(destination.rglob("*")):
            if path.is_file():
                zf.write(
                    path, str(Path(destination.name) / path.relative_to(destination))
                )
    print(
        json.dumps(
            dict(
                source_tree=str(destination),
                archive=str(archive),
                files=len(manifest),
                bytes=archive.stat().st_size,
                sha256=digest(archive),
            ),
            indent=2,
        )
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "--destination", type=Path, default=ROOT / "public-export/Syllamend"
    )
    export(parser.parse_args().destination.resolve())
