"""Runs all 36 applications through the rules and the tariff and writes the evidence (evidence/report.md, .json).

The Markdown report is in Slovenian because it is attached to the project documentation.
"""
import json
from collections import Counter
from pathlib import Path

from underwriting.pipeline import process
from underwriting.registries import Registries

ROOT = Path(__file__).parent
test_set = json.loads((ROOT.parent / "data" / "test_set.json").read_text(encoding="utf-8"))
registries, rows, matches = Registries(), [], 0
for c in test_set:
    r, e = process(c, registries), c["expected"]
    premium = r["premium"] and {k: r["premium"][k] for k in ("mtpl", "casco", "total")}
    ok = (r["flags"], r["route"], r["outcome"], premium) == (e["flags"], e["route"], e["outcome"], e["premium"])
    matches += ok
    rows.append({"id": c["id"], "group": c["group"], "split": c["split"], "description": c["description"],
                 "flags": r["flags"], "route": r["route"], "outcome": r["outcome"],
                 "premium": premium and premium["total"], "match": ok})
(ROOT.parent / "evidence").mkdir(exist_ok=True)
(ROOT.parent / "evidence" / "report.json").write_text(json.dumps(rows, ensure_ascii=False, indent=1), encoding="utf-8")
md = [f"# Potek testne zbirke skozi pravila in tarifo\n\nUjemanje s pričakovanji: **{matches}/{len(test_set)}**\n",
      "| Vloga | Skupina | Nabor | Zastavice | Pot | Izid | Premija (EUR) | Ujemanje |", "|---|---|---|---|---|---|---|---|"]
md += [f"| {v['id']} | {v['group']} | {v['split']} | {', '.join(v['flags']) or '–'} | {v['route'] or '–'} | {v['outcome']} | "
       f"{v['premium'] or '–'} | {'da' if v['match'] else 'NE'} |" for v in rows]
(ROOT.parent / "evidence" / "report.md").write_text("\n".join(md) + "\n", encoding="utf-8")
print(f"match {matches}/{len(test_set)};", dict(Counter(v["route"] for v in rows)), dict(Counter(v["outcome"] for v in rows)))
