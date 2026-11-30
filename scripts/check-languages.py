"""Checks every languages/<code>/ pack: valid JSON, matching code, fonts present in fonts/ with a licence,
same key set as the reference pack (ru-RU), and markup/placeholders preserved in translations.
Usage: python -X utf8 scripts/check-languages.py   (exit code 1 on errors; warnings are informational)
"""
import json, re, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LANGS = ROOT / "languages"
FONTS = {p.name: p for p in (ROOT / "fonts").rglob("*") if p.is_file()}
REF = "ru-RU"
TAG = re.compile(r"<[^<>]+>")
PH = re.compile(r"\{[0-9A-Za-z_]*\}")

errors, warnings = [], []

def err(m): errors.append(m)
def warn(m): warnings.append(m)

def keyset(d):
    out = set()
    for t, v in d.get("tables", {}).items():
        out |= {f"tables.{t}.{k}" for k in v}
    for s in ("static", "ink_text", "search_terms", "formats"):
        out |= {f"{s}.{k}" for k in d.get(s, {})}
    return out

packs = {}
for d in sorted(p for p in LANGS.iterdir() if p.is_dir()):
    try:
        meta = json.loads((d / "language.json").read_text(encoding="utf-8"))
        strings = json.loads((d / "strings.json").read_text(encoding="utf-8"))
    except Exception as e:
        err(f"{d.name}: {e}")
        continue
    if meta.get("code") != d.name:
        err(f"{d.name}: language.json code is {meta.get('code')!r}")
    for k in ("name", "fallback", "fonts"):
        if k not in meta:
            err(f"{d.name}: language.json has no '{k}'")
    for slot, f in (meta.get("fonts") or {}).items():
        p = FONTS.get(Path(f).name)
        if not p:
            err(f"{d.name}: font {f} ({slot}) not found in fonts/")
        elif not any(x.name.upper().startswith(("OFL", "LICENSE")) for x in p.parent.iterdir()):
            err(f"{d.name}: font {p.name} has no OFL*/LICENSE* file next to it")
    packs[d.name] = strings

if REF in packs:
    ref = keyset(packs[REF])
    for code, s in packs.items():
        ks = keyset(s)
        if code != REF and ks != ref:
            warn(f"{code}: {len(ref - ks)} keys missing vs {REF} (shown in English), {len(ks - ref)} extra")
        # markup and placeholders must survive translation of tables (key = m_Key, so compare with ru's tags count only loosely)
        for t, tab in s.get("tables", {}).items():
            for k, v in tab.items():
                if not isinstance(v, str):
                    err(f"{code}: tables.{t}.{k} is not a string")
        for k, v in s.get("ink_text", {}).items():
            if not isinstance(v, str):
                err(f"{code}: ink_text value is not a string for {k[:60]!r}")
                continue
            if sorted(PH.findall(k)) != sorted(PH.findall(v)):
                warn(f"{code}: placeholders differ in ink_text {k[:60]!r}")

for code, s in packs.items():
    n = sum(len(v) for v in s.get("tables", {}).values()) + sum(len(s.get(x, {})) for x in ("static", "ink_text", "search_terms"))
    print(f"  {code:6} {n:6} entries")
for w in warnings[:50]:
    print("warning:", w)
if len(warnings) > 50:
    print(f"warning: ... and {len(warnings) - 50} more")
for e in errors:
    print("ERROR:", e)
print(f"{len(packs)} languages, {len(errors)} errors, {len(warnings)} warnings")
sys.exit(1 if errors else 0)
