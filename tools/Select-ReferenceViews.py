"""Create the selected reference camera poses from the search candidates."""
import json
from pathlib import Path

CANDIDATES = [10,12,20,13,15,24,1,22,7,20,5,0,8,8,11,4,21,19,12,12,
              9,0,11,12,11,4,7,0,14,5,15,22,15,22,0,5,4,14,5]


def main():
    directory = Path(".cache/reference-review")
    source = json.loads((directory / "search-poses.json").read_text(encoding="utf8"))
    lookup = {(v["id"], v["candidate"]): v for v in source["views"]}
    views = [lookup[(i, candidate)] for i, candidate in enumerate(CANDIDATES, 1)]
    (directory / "selected-views.json").write_text(json.dumps(dict(views=views), indent=2), encoding="utf8")


if __name__ == "__main__":
    main()
