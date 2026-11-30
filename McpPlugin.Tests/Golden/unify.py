"""After `UPDATE_GOLDEN=1 dotnet test`: name.net8.0.new becomes name.txt, the other frameworks' files patches of it (stdlib only)."""
import difflib
import pathlib
import sys

BASE = "net8.0"
OTHERS = ("net9.0", "net10.0")


def patch(base: list[str], other: list[str]) -> str:
    out = []
    for tag, i1, i2, j1, j2 in difflib.SequenceMatcher(None, base, other, autojunk=False).get_opcodes():
        if tag != "equal":
            out.append(f"@{i1},{i2 - i1}")
            out.extend("+" + line for line in other[j1:j2])
    return "".join(line + "\n" for line in out)


for directory in sys.argv[1:]:
    files = pathlib.Path(directory)
    for new in sorted(files.glob(f"*.{BASE}.new")):
        name = new.name[: -len(f".{BASE}.new")]
        base = new.read_text(encoding="utf-8").split("\n")
        for tfm in OTHERS:
            other = files / f"{name}.{tfm}.new"
            if not other.exists():
                sys.exit(f"{other.name} is missing: run the tests on every target framework")
            text = patch(base, other.read_text(encoding="utf-8").split("\n"))
            target = files / f"{name}.{tfm}.patch"
            if text:
                target.write_text(text, encoding="utf-8", newline="\n")
            elif target.exists():
                target.unlink()
            other.unlink()
        new.replace(files / f"{name}.txt")
