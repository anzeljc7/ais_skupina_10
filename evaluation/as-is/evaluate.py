"""Score only closed runs. Optionally compare with first-run TO-BE active seconds."""
import argparse
import csv
import io
import json
from datetime import datetime, timezone
from decimal import Decimal
from pathlib import Path
from statistics import median

from workflow import DATA, STAGES, complete, money, read, require

LABELS = ["Pregled", "Prepis", "Registri", "Tehnik", "Izračun", "Ponudba"]


def iso(stamp):
    return datetime.fromtimestamp(stamp / 1000, timezone.utc).isoformat(timespec="milliseconds")


def normalize(value):
    return "".join(str(value).upper().split())


def score(c, ref):
    f = c["fields"]
    expected = ref["expected"]
    a = ref["steps"]["extraction"]
    person, vehicle, cert = a["customer"], a["vehicle"], a.get("certificate") or {}
    fields = dict(vin=vehicle["vin"], registration=vehicle["registration"], make=vehicle["make"],
                  model=vehicle["model"], first=vehicle["first_registration"], power=vehicle["power_kw"],
                  birth=person["birth_date"], license=person["license_date"], insurance=a["insurance"]["type"],
                  claims=cert.get("claims_5_years"))
    fields["class"] = cert.get("premium_class")
    # Do not score fields for cases never reaching transcription.
    if not any(i["stage"] == "entry" for i in c["intervals"]):
        fields = {}
    fields = {k: v for k, v in fields.items() if v is not None}
    errors = [k for k, v in fields.items() if normalize(f.get(k, "")) != normalize(v)]
    times = {s: sum(i["end"] - i["start"] for i in c["intervals"] if i["stage"] == s) / 1000
             for s in STAGES}
    premium = expected["premium"]
    offered = c["outcome"].startswith("PONUDBA")
    match = offered and premium and all(money(f[k]) == Decimal(premium[part])
                                       for k, part in (("offerAo", "mtpl"), ("offerCasco", "casco"), ("total", "total")))
    return dict(case=c["id"], start=iso(c["opened"]), end=iso(c["ended"]),
                **times, agentSeconds=round(sum(times.values()) - times["technician"], 3),
                activeSeconds=round(sum(times.values()), 3), requests=len(c["requests"]),
                reviewed=bool(c["reviews"]), duplicateIdentified=f.get("duplicate", ""),
                outcome=c["outcome"], expectedOutcome=expected["outcome"],
                correctOutcome=c["outcome"] == expected["outcome"], total=f.get("total", "") if offered else "",
                expectedTotal=premium["total"] if premium else "", correctPremium=bool(match) if premium else None,
                correctFields=len(fields)-len(errors), fields=len(fields), errors=", ".join(errors))


def results(run):
    require(complete(run), "Poročilo je na voljo po vseh obravnavah.")
    refs = {c["id"]: c for c in read(DATA / "test_set.json")}
    return [score(c, refs[c["id"]]) for c in run["cases"]]


def markdown(rows, formal, to_be=None):
    baseline = median(x["activeSeconds"] for x in rows)
    offers = [x for x in rows if x["correctPremium"] is not None]
    lines = ["# AS-IS • " + ("Končna meritev" if formal else "Vaja"), "",
             f"Mediana aktivnega dela človeka je **{baseline / 60:.2f} min** ({baseline:g} s).",
             f"Ujemanje izida {sum(r['correctOutcome'] for r in rows)}/{len(rows)}.",
             (f"Ujemanje AO, kaska in vsote na cent {sum(r['correctPremium'] for r in offers)}/{len(offers)} pričakovanih ponudb."
              if offers else "V vzorcu ni pričakovanih ponudb."),
             f"Pravilno prepisana polja {sum(r['correctFields'] for r in rows)}/{sum(r['fields'] for r in rows)}.",
             f"Zahtev za dopolnitev {sum(r['requests'] for r in rows)}.", "",
             "| Vloga | Zastopnik (s) | Tehnik (s) | Skupaj (s) | Zahteve | Izid | Referenca | EUR | Pričakovano EUR | Razlike v prepisu |",
             "|---|---:|---:|---:|---:|---|---|---:|---:|---|"]
    for r in rows:
        lines.append("| " + " | ".join(str(r[k] or "–") if r[k] != 0 else "0" for k in
            ("case", "agentSeconds", "technician", "activeSeconds", "requests", "outcome",
             "expectedOutcome", "total", "expectedTotal", "errors")) + " |")
    if any(r["case"] == "V32" for r in rows):
        response = next(r["duplicateIdentified"] for r in rows if r["case"] == "V32")
        lines += ["", f"Prepoznana podvojena oddaja V32 – {response or 'brez odgovora'}."]
    lines += ["", "## Aktivni čas po korakih v sekundah", "",
              "| Vloga | " + " | ".join(LABELS) + " |", "|---|" + "---:|" * len(STAGES)]
    for r in rows:
        lines.append("| " + r["case"] + " | " + " | ".join(str(r[s]) for s in STAGES) + " |")
    lines += ["", "Čakanje in premori so izključeni. Izid je primerjan s scenarijem, zato odstopanje "
              "presoje tehnika samo po sebi še ne dokazuje napake. Pri V31 se sistemska napaka ne simulira. "
              "Prepis se ocenjuje samo pri odprtem koraku prepisa in znanih referenčnih vrednostih."]
    if to_be is not None:
        import math
        require(set(to_be) == {x["case"] for x in rows} and
                all(type(t) in (float, int) and math.isfinite(t) and t >= 0 for t in to_be.values())
                and baseline > 0, "Potrebujemo aktivne sekunde za iste vloge in pozitivno mediano AS-IS.")
        after = median(to_be.values())
        saving = 100 * (baseline - after) / baseline
        lines += ["", "## Primerjava s prvim zagonom TO-BE", "",
                  f"Mediana TO-BE {after:g} s. Zmanjšanje {saving:.2f} %. "
                  f"Časovni prag C1 (60 %) {'dosežen' if saving >= 60 else 'ni dosežen'}."]
    return "\n".join(lines) + "\n"


def export(run, directory, to_be=None):
    rows = results(run)
    report = markdown(rows, run["formal"], to_be)
    buf = io.StringIO(newline="")
    writer = csv.DictWriter(buf, rows[0].keys(), delimiter=";")
    writer.writeheader()
    writer.writerows(rows)
    (directory / "metrics.csv").write_bytes(buf.getvalue().encode("utf-8-sig"))
    (directory / "report.md").write_text(report, encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("file", type=Path)
    parser.add_argument("--to-be", type=Path)
    args = parser.parse_args()
    export(read(args.file), args.file.parent, read(args.to_be) if args.to_be else None)
