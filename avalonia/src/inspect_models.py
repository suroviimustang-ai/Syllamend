"""Use the sibling engine's own discovery rules for managed and bundled models."""

import json
import sys
from pathlib import Path

if not getattr(sys, "frozen", False):
    sys.path.insert(0, str(Path.cwd()))


def inspect():
    from voxloom.model_downloads import catalog, model_path, ready
    from voxloom.processing import writable_models

    models = []
    for key, spec in catalog().items():
        models.append(
            {
                "id": key,
                "name": spec["name"],
                "bytes": sum(f["bytes"] for f in spec["files"].values()),
                "source": spec["source"],
                "path": str(model_path(key, spec)),
                "installed": ready(key, spec),
            }
        )
    return {"ok": True, "models": models, "directory": str(writable_models())}


def write_inventory(request):
    try:
        result = inspect()
    except (
        ImportError,
        OSError,
        RuntimeError,
        ValueError,
        KeyError,
        TypeError,
    ) as error:
        result = {"ok": False, "error": str(error)}
    Path(request).with_name("result.json").write_text(
        json.dumps(result), encoding="utf-8"
    )


if __name__ == "__main__":
    write_inventory(sys.argv[1])
