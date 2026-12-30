"""Frozen command-line worker for the local Avalonia desktop."""

import multiprocessing
import sys


def main():
    # FlexSED and third-party loggers emit Unicode even on legacy Windows consoles.
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="backslashreplace")
    if len(sys.argv) != 3:
        return 2
    if sys.argv[1] == "--inventory":
        from inspect_models import write_inventory

        write_inventory(sys.argv[2])
        return 0
    if sys.argv[1] == "--worker":
        from voxloom.worker import execute

        return execute(sys.argv[2])
    return 2


if __name__ == "__main__":
    multiprocessing.freeze_support()
    sys.exit(main())
