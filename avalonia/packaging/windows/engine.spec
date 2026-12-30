# The inference-only worker shares its DSP/ML code and model catalogs with Syllamend.
# PyInstaller injects SPECPATH, Analysis, PYZ, EXE and COLLECT at run time.
# ruff: noqa: F821
import json
import os
import runpy
import sys
from importlib.metadata import distribution
from pathlib import Path

from PyInstaller.utils.hooks import collect_all, collect_data_files, copy_metadata
from PyInstaller.utils.win32 import winmanifest

here = Path(SPECPATH).resolve()
desktop = here.parents[1]
core = desktop.parent
assets = core / "assets"
data = [
    (str(assets / "model-catalog.json"), "assets"),
    (str(assets / "model-downloads.json"), "assets"),
    (str(assets / "translations" / "ru.json"), "assets/translations"),
    (str(core / "licenses"), "licenses"),
]
for filename in ("THIRD_PARTY_NOTICES.md", "LICENSE"):
    data.append((str(core / filename), "."))
if os.environ.get("SYLLAMEND_COMPACT") != "1":
    catalog = json.loads((assets / "model-downloads.json").read_text("utf-8"))["models"]
    for name, spec in catalog.items():
        base = Path("models") / spec.get("bundled_folder", name)
        for filename in spec["files"]:
            source = base / filename
            data.append((str(core / source), str(source.parent)))
binaries = [
    (str(distribution("pyrnnoise").locate_file("pyrnnoise/rnnoise.dll")), "native")
]
hidden = [
    "df.deepfilternet3",
    "transformers.models.clap.modeling_clap",
    "transformers.models.clap.configuration_clap",
    "transformers.models.roberta.tokenization_roberta_fast",
    "transformers.models.marian.modeling_marian",
    "transformers.models.marian.configuration_marian",
    "transformers.models.marian.tokenization_marian",
    "av.filter.graph",
    "sentencepiece",
    "sacremoses",
    "soundfile",
    "av",
    "onnxruntime",
    "torch",
    "torchaudio",
    "libdf",
    "PyQt6.QtCore",
]
data += collect_data_files("df")
for package in ("faster_whisper", "ctranslate2", "noisereduce", "vosk"):
    resources, libraries, modules = collect_all(package)
    data += resources
    binaries += libraries
    hidden += modules
for name in (
    "deepfilternet",
    "faster-whisper",
    "noisereduce",
    "pyrnnoise",
    "transformers",
    "einops",
    "vosk",
):
    data += copy_metadata(name)
a = Analysis(
    [str(here / "engine.py")],
    pathex=[str(core), str(desktop / "src")],
    binaries=binaries,
    datas=data,
    hiddenimports=hidden,
    excludes=[
        "PySide6",
        "PyQt5",
        "PyQt6.QtWidgets",
        "PyQt6.QtGui",
        "tkinter",
        "tensorflow",
        "tensorboard",
        "torch.utils.tensorboard",
        "pytest",
        "IPython",
        "audiolab",
        "pyrnnoise",
    ],
)
a.binaries = [
    item
    for item in a.binaries
    if Path(item[0]).name.lower() not in {"icuuc.dll", "icudt78.dll"}
]
runtime = runpy.run_path(str(core / "tools/windows_runtime.py"))
a.binaries = runtime["harmonize"](
    a.binaries, (Path(sys.base_prefix), Path(os.environ["SystemRoot"]) / "System32")
)
# Vosk passes UTF-8 paths to native narrow-character APIs on Windows.
manifest = (
    winmanifest.create_application_manifest()
    .decode("utf-8")
    .replace(
        "</windowsSettings>",
        '<activeCodePage xmlns="http://schemas.microsoft.com/SMI/2019/WindowsSettings">UTF-8</activeCodePage></windowsSettings>',
    )
)
assert "activeCodePage" in manifest
exe = EXE(
    PYZ(a.pure),
    a.scripts,
    [],
    exclude_binaries=True,
    name="Syllamend.Engine",
    manifest=manifest,
    console=True,
    strip=False,
    upx=False,
    icon=str(assets / "syllamend.ico"),
)
coll = COLLECT(exe, a.binaries, a.datas, name="engine", strip=False, upx=False)
