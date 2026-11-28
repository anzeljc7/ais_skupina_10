"""Požene vseh 36 vlog skozi pravila in tarifo ter zapiše dokazilo (dokazi/porocilo.md, .json)."""
import json
from collections import Counter
from pathlib import Path

from sklepanje.cevovod import obdelaj
from sklepanje.registri import Registri

KOREN = Path(__file__).parent
zbirka = json.loads((KOREN.parent / "data" / "testna_zbirka.json").read_text(encoding="utf-8"))
registri, vrstice, ujemanj = Registri(), [], 0
for p in zbirka:
    o, e = obdelaj(p, registri), p["pricakovano"]
    premija = o["premija"] and {k: o["premija"][k] for k in ("ao", "kasko", "skupaj")}
    ok = (o["zastavice"], o["pot"], o["izid"], premija) == (e["zastavice"], e["pot"], e["izid"], e["premija"])
    ujemanj += ok
    vrstice.append({"id": p["id"], "skupina": p["skupina"], "nabor": p["nabor"], "opis": p["opis"],
                    "zastavice": o["zastavice"], "pot": o["pot"], "izid": o["izid"],
                    "premija": premija and premija["skupaj"], "ujemanje": ok})
(KOREN.parent / "evidence").mkdir(exist_ok=True)
(KOREN.parent / "evidence" / "porocilo.json").write_text(json.dumps(vrstice, ensure_ascii=False, indent=1), encoding="utf-8")
md = [f"# Potek testne zbirke skozi pravila in tarifo\n\nUjemanje s pričakovanji: **{ujemanj}/{len(zbirka)}**\n",
      "| Vloga | Skupina | Nabor | Zastavice | Pot | Izid | Premija (EUR) | Ujemanje |", "|---|---|---|---|---|---|---|---|"]
md += [f"| {v['id']} | {v['skupina']} | {v['nabor']} | {', '.join(v['zastavice']) or '–'} | {v['pot']} | {v['izid']} | "
       f"{v['premija'] or '–'} | {'da' if v['ujemanje'] else 'NE'} |" for v in vrstice]
(KOREN.parent / "evidence" / "porocilo.md").write_text("\n".join(md) + "\n", encoding="utf-8")
print(f"ujemanje {ujemanj}/{len(zbirka)};", dict(Counter(v["pot"] for v in vrstice)), dict(Counter(v["izid"] for v in vrstice)))
