"""Use the project-local Python packages when available."""
from pathlib import Path
import importlib.util
import sys

ROOT = Path(__file__).resolve().parents[1]


def activate():
    local = ROOT / ".tools" / "python-libs"
    if (local / "UnityPy").is_dir():
        sys.path.insert(0, str(local))
    elif importlib.util.find_spec("UnityPy") is None:
        raise RuntimeError("Install UnityPy and imagecodecs into .tools/python-libs first.")