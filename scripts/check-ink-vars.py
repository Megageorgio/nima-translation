"""Coverage of Ink string variables the game shows as on-screen text (nimaThinkingText, scrambledText).

These strings are assigned in the Ink story (`~ nimaThinkingText = "..."`), have no #id, are not in the
Ink string table and are put on screen by BasicInkExample through TMP .text. The mod translates them
through strings.json "static"; the key is the English text without tags, trimmed (TextFixer.TranslateDisplayText).

Usage:
  python -X utf8 scripts/check-ink-vars.py                 check every pack against scripts/ink-string-vars.json
  python -X utf8 scripts/check-ink-vars.py --ink story.json also compare the list with an extracted Ink story
                                                           (AmINimaAlvin TextAsset as JSON); exit 1 on drift
Exit code 1 if a pack misses a text, keeps it in English, or contains markup in the value.
"""
import json, re, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LIST = Path(__file__).resolve().parent / "ink-string-vars.json"
VARS = ("nimaThinkingText", "scrambledText")
TAGS = re.compile(r"<[^>]*>")

def key_of(raw):
    return TAGS.sub("", raw).strip()

def from_ink(path):
    """Every non-empty string literal assigned to one of VARS: [..., "^text", "/str", "/ev", {"VAR=": var}]."""
    found = []
    def walk(o, path):
        if isinstance(o, list):
            for i, x in enumerate(o):
                if (isinstance(x, dict) and x.get("VAR=") in VARS and i >= 3 and o[i - 1] == "/ev" and o[i - 2] == "/str"
                        and isinstance(o[i - 3], str) and o[i - 3].startswith("^") and len(o[i - 3]) > 1):
                    found.append({"var": x["VAR="], "knot": "/".join(path), "raw": o[i - 3][1:]})
                walk(x, path)
        elif isinstance(o, dict):
            for k, v in o.items():
                if k not in ("#f", "#n"):
                    walk(v, path + [k])
    walk(json.loads(Path(path).read_text(encoding="utf-8"))["root"], [])
    return found

errors = []
items = json.loads(LIST.read_text(encoding="utf-8"))
for it in items:
    if key_of(it["raw"]) != it["text"]:
        errors.append(f"list: text of {it['raw']!r} should be {key_of(it['raw'])!r}")
    if it["text"] not in it["raw"]:
        errors.append(f"list: {it['text']!r} is not contiguous in {it['raw']!r} (the mod could not re-wrap it)")

if "--ink" in sys.argv:
    ink = from_ink(sys.argv[sys.argv.index("--ink") + 1])
    have = {(i["var"], i["raw"]) for i in items}
    seen = {(i["var"], i["raw"]) for i in ink}
    for v, r in sorted(seen - have):
        errors.append(f"ink: {v} {r!r} is not in {LIST.name}")
    for v, r in sorted(have - seen):
        errors.append(f"ink: {v} {r!r} from {LIST.name} is no longer in the story")
    print(f"  ink story: {len(ink)} assignments, {len(seen)} distinct texts")

keys = list(dict.fromkeys(i["text"] for i in items))
for d in sorted(p for p in (ROOT / "languages").iterdir() if (p / "strings.json").is_file()):
    s = json.loads((d / "strings.json").read_text(encoding="utf-8"))
    st = s.get("static", {})
    lat = d.name.split("-")[0] in ("de", "es", "fr", "pt")
    ok = 0
    for k in keys:
        v = st.get(k)
        if not isinstance(v, str) or not v.strip():
            errors.append(f"{d.name}: no static translation for {k!r}")
        elif v.strip() == k and not (lat and len(k) < 4):
            errors.append(f"{d.name}: {k!r} is still English")
        elif TAGS.search(v):
            errors.append(f"{d.name}: markup in the value of {k!r} (tags stay in the game text, the value replaces the plain part)")
        else:
            ok += 1
    print(f"  {d.name:6} {ok}/{len(keys)}")

for e in errors:
    print("ERROR:", e)
print(f"{len(items)} assignments ({len(keys)} texts) of {', '.join(VARS)}, {len(errors)} errors")
sys.exit(1 if errors else 0)
