"""Prepare verified speech model weights for packaging."""

import argparse
import hashlib
import json
import os
import shutil
import sys
import tempfile
import urllib.request
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def prepare_vosk_models():
    """Install verified Vosk files into the layout used by a full offline build."""
    from voxloom.model_downloads import catalog, download_model

    model_root = ROOT / "models"
    cache = model_root / ".cache"
    cache.mkdir(parents=True, exist_ok=True)
    previous = os.environ.get("SYLLAMEND_MODEL_HOME")
    with tempfile.TemporaryDirectory(dir=cache) as staging:
        os.environ["SYLLAMEND_MODEL_HOME"] = staging
        try:
            for name, spec in catalog().items():
                if spec.get("backend") != "vosk":
                    continue
                target = model_root / spec["bundled_folder"]
                source = Path(download_model(name)["path"])
                if source != target:
                    if not source.is_relative_to(staging):
                        raise ValueError(f"Unexpected build staging path: {source}")
                    if not target.exists():
                        source.replace(target)
                    else:
                        for filename in spec["files"]:
                            path = target / filename
                            path.parent.mkdir(parents=True, exist_ok=True)
                            (source / filename).replace(path)
                print(f"{spec['name']}: verified", flush=True)
        finally:
            if previous is None:
                os.environ.pop("SYLLAMEND_MODEL_HOME", None)
            else:
                os.environ["SYLLAMEND_MODEL_HOME"] = previous


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "--whisper", default="all", choices=["all", "base", "small", "large-v3-turbo"]
    )
    parser.add_argument("--deepfilter-cache", type=Path)
    parser.add_argument(
        "--with-vosk", action="store_true", help="Include both bundled Vosk languages"
    )
    args = parser.parse_args()
    os.environ.setdefault("HF_HUB_DISABLE_XET", "1")
    os.environ.setdefault("HF_HUB_DISABLE_SYMLINKS_WARNING", "1")
    from huggingface_hub import snapshot_download

    sources = json.loads((ROOT / "model-sources.json").read_text(encoding="utf-8"))
    names = sources["whisper"] if args.whisper == "all" else [args.whisper]
    for name in names:
        spec = sources["whisper"][name]
        destination = ROOT / "models" / f"whisper-{name}"
        snapshot_download(
            spec["repository"],
            revision=spec["revision"],
            local_dir=destination,
            allow_patterns=[
                "model.bin",
                "config.json",
                "tokenizer.json",
                "vocabulary.*",
                "preprocessor_config.json",
            ],
        )
        with (destination / "model.bin").open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != spec["sha256"]:
                raise ValueError(f"Checksum mismatch: Whisper {name}")
        print(f"Whisper {name}: verified", flush=True)
    target = ROOT / "models/DeepFilterNet3"
    if args.deepfilter_cache:
        shutil.copytree(
            args.deepfilter_cache,
            target,
            dirs_exist_ok=True,
            ignore=shutil.ignore_patterns("*.log"),
        )
    if not (target / "checkpoints/model_120.ckpt.best").is_file():
        archive = ROOT / "artifacts/downloads/DeepFilterNet3.zip"
        archive.parent.mkdir(parents=True, exist_ok=True)
        temporary = archive.with_suffix(".partial")
        with (
            urllib.request.urlopen(
                sources["deepfilter"]["url"], timeout=90
            ) as response,
            temporary.open("wb") as out,
        ):
            shutil.copyfileobj(response, out)
        os.replace(temporary, archive)
        destination = (ROOT / "models").resolve()
        with zipfile.ZipFile(archive) as zf:
            for member in zf.infolist():
                if (
                    not (destination / member.filename)
                    .resolve()
                    .is_relative_to(destination)
                ):
                    raise ValueError("Unsafe path in model archive")
            zf.extractall(destination)
    if not (target / "config.ini").is_file():
        raise RuntimeError("DeepFilterNet3 configuration missing")
    for name, expected in sources["deepfilter"]["files"].items():
        with (target / name).open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != expected:
                raise ValueError(f"Checksum mismatch: DeepFilterNet3/{name}")
    sys.path.insert(0, str(ROOT))
    from voxloom.model_downloads import catalog, fetch

    for model in ("squim-objective", "wespeaker-resnet34"):
        for filename, record in catalog()[model]["files"].items():
            fetch(
                record["url"],
                ROOT / "models" / model / filename,
                limit=record["bytes"],
                expected=record,
            )
    if args.with_vosk:
        prepare_vosk_models()
    print("Model preparation complete.", flush=True)


if __name__ == "__main__":
    main()
