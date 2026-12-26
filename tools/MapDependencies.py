"""Load pinned local UnityPy wheels without unpacking their Python sources."""
from __future__ import annotations

import importlib.abc
import importlib.util
from pathlib import Path
import sys
import zipfile

ROOT = Path(__file__).resolve().parents[1]


def activate():
    wheels = sorted((ROOT / ".cache" / "map-wheels").glob("*.whl"))
    if not wheels:
        sys.path.insert(0, str(ROOT / ".tools" / "python-libs"))
        return
    native_root = ROOT / ".tools" / "map-native"
    native = {}
    for wheel in wheels:
        with zipfile.ZipFile(wheel) as archive:
            for item in archive.infolist():
                if not item.filename.endswith(".pyd"):
                    continue
                path = native_root / item.filename
                if not path.is_file():
                    path.parent.mkdir(parents=True, exist_ok=True)
                    path.write_bytes(archive.read(item))
                parts = item.filename.split("/")
                parts[-1] = parts[-1].split(".")[0]
                native[".".join(parts)] = path

    class NativeFinder(importlib.abc.MetaPathFinder):
        def find_spec(self, fullname, path=None, target=None):
            if fullname in native:
                return importlib.util.spec_from_file_location(fullname, native[fullname])
            return None

    sys.meta_path.insert(0, NativeFinder())
    sys.path[:0] = [str(wheel) for wheel in wheels]