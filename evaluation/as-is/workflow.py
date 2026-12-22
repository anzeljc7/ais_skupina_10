"""Single-workstation manual study. Only completed intervals contribute to active time."""
import json
import time

from select_cases import DATA, DOCS, available, select_cases


def read(path):
    return json.loads(path.read_text(encoding="utf-8"))


# Only the envelope metadata is used during a session. No answer key goes to the UI.
ENVELOPES = {c["id"]: (c["application_date"], c["steps"]["extraction"]["customer"]["id"])
             for c in read(DATA / "test_set.json")}
VEHICLES = read(DATA / "vehicle_register.json")
CLAIMS = read(DATA / "claims_history.json")
CATALOG = read(DATA / "value_catalog.json")
STAGES = ("review", "entry", "registry", "technician", "premium", "offer")
FIELDS = {
    "review": ("notes", "duplicate"),
    "entry": ("name", "birth", "license", "registration", "vin", "make", "model", "first",
              "power", "km", "insurance", "deductible", "class", "claims"),
    "registry": ("checks", "risk", "issues"),
    "technician": ("photoPlate", "photoKm", "condition", "damage", "value", "decision", "opinion"),
    "premium": ("work", "ao", "casco"),
    "offer": ("recipient", "car", "coverage", "offerAo", "offerCasco", "total", "message")
}
NEXT = {"review": "entry", "entry": "registry", "registry": "premium",
        "technician": "premium", "premium": "offer"}
BACK = {"entry": "review", "registry": "entry", "premium": "registry", "offer": "premium"}


def now():
    return time.time_ns() // 1_000_000


def require(condition, message="Ta korak ni na voljo. Osveži stran."):
    if not condition:
        raise ValueError(message)


def clean(value, size=3000):
    require(isinstance(value, str) and len(value) <= size, "Neveljavna vrednost ali predolg vnos.")
    return value.strip()


def money(value):
    from decimal import Decimal
    import re
    value = value.strip().replace(",", ".")
    require(re.fullmatch(r"[0-9]{1,8}(?:[.][0-9]{1,2})?", value), "Vnesi znesek v EUR, npr. 123,45.")
    return Decimal(value)


def lookup(kind, key):
    key = clean(key, 100).upper()
    require(key, "Vpiši iskalni niz.")
    if kind == "vehicle":
        return {k: v for k, v in VEHICLES.items() if k == key or v["vin"] == key}
    if kind == "claims":
        return {key: CLAIMS[key]} if key in CLAIMS else {}
    require(kind == "catalog")
    return {k: v for k, v in CATALOG.items() if key in k.upper()}


def new_run(formal, practice, agent, technician):
    agent, technician = clean(agent, 60), clean(technician, 60)
    require(agent and technician and agent.casefold() != technician.casefold(),
            "Vnesi dve različni oznaki izvajalcev.")
    require(formal or practice in available("development"))
    return {"formal": formal, "order": select_cases() if formal else [practice],
            "agent": agent, "technician": technician, "created": now(), "revision": 0, "cases": []}


def complete(run):
    return len(run["cases"]) == len(run["order"]) and run["cases"][-1]["status"] == "done"


def current(run):
    if run["cases"] and run["cases"][-1]["status"] != "done":
        return run["cases"][-1]


def folder(run, c):
    return DOCS / ("held-out" if run["formal"] else "development") / c["id"]


def documents(run, c):
    result = []
    base = folder(run, c)
    batches = [("Oddaja", "submission")]
    if c["id"] == "V32":
        batches.append(("Drugo sporočilo", "submission"))
    for i, req in enumerate(c["requests"], 1):
        if req["received"]:
            batches.append((f"Dopolnitev {i}", f"supplement_{i}"))
    for label, name in batches:
        paths = sorted((base / name).iterdir(), key=lambda p: (p.suffix != ".txt", p.name.startswith("foto"), p.name))
        for p in paths:
            if p.is_file() and p.suffix.lower() in (".pdf", ".jpg", ".jpeg", ".png", ".txt"):
                result.append((label, p))
    return result


def view(run):
    result = {k: run[k] for k in ("formal", "agent", "technician", "revision")}
    result.update(count=len(run["order"]), finished=complete(run), serverTime=now(),
                  done=sum(x["status"] == "done" for x in run["cases"]))
    if not run["formal"]:
        result["practice"] = run["order"][0]
    c = current(run)
    if c:
        result["stage"] = c["stage"]
        result["status"] = c["status"]
        result["elapsed"] = sum(i["end"] - i["start"] for i in c["intervals"])
        if c["status"] == "active":
            date, customer = ENVELOPES[c["id"]]
            result.update(start=c["start"], date=date, customer=customer, fields=c["fields"],
                          requests=c["requests"], history=c["reviews"],
                          docs=[{"batch": label, "name": p.name} for label, p in documents(run, c)])
    return result


def close_interval(c, stamp):
    require(stamp >= c["start"], "Preveri sistemsko uro.")
    role = "technician" if c["stage"] == "technician" else "agent"
    c["intervals"].append(dict(start=c["start"], end=stamp, stage=c["stage"], role=role))
    c["start"] = None


def move(c, target, stamp):
    old = c["stage"]
    close_interval(c, stamp)
    c["stage"] = target
    if (old == "technician") != (target == "technician"):
        c["status"] = "handoff"
    else:
        c["start"] = stamp


def finish(c, outcome, stamp):
    close_interval(c, stamp)
    c.update(status="done", outcome=outcome, ended=stamp)


def update(run, payload, stamp=None):
    stamp = now() if stamp is None else stamp
    require(not complete(run), "Meritev je že zaključena.")
    action = payload.get("action")
    c = current(run)
    if not c:
        require(action == "start")
        run["cases"].append(dict(id=run["order"][len(run["cases"])], status="active", stage="review",
                                 start=stamp, opened=stamp, fields={}, requests=[], reviews=[], intervals=[]))
        return
    if c["status"] != "active":
        require(action == "resume")
        c.update(start=stamp, status="active")
        return
    s, f = c["stage"], c["fields"]
    changes = payload.get("fields", {})
    require(isinstance(changes, dict) and changes.keys() <= set(FIELDS[s]))
    for k, v in changes.items():
        f[k] = clean(v)
    if action == "save":
        return
    if action == "pause":
        close_interval(c, stamp)
        c["status"] = "paused"
        return
    if action == "request":
        require(s in ("review", "entry", "registry", "technician") and len(c["requests"]) < 3)
        reason = clean(payload.get("reason", ""))
        require(reason, "Opiši, kaj manjka.")
        received = (folder(run, c) / f"supplement_{len(c['requests']) + 1}").is_dir()
        c["requests"].append(dict(at=stamp, reason=reason, received=received, stage=s))
        if s == "technician":
            c["reviews"].append(dict(at=stamp, decision="zahtevaj_dopolnitev", opinion=reason))
        if received:
            move(c, "review", stamp)
        else:
            finish(c, "ZAPRTA_NEPOPOLNA" if c["id"] == "V13" else "CAKA_DOPOLNITEV", stamp)
        return
    if action == "back":
        require(s in BACK)
        # Reopening an approved file requires a new review before another offer.
        if s == "premium":
            f.pop("decision", None)
        move(c, BACK[s], stamp)
        return
    if s == "registry":
        require(f.get("checks") and f.get("risk") in ("da", "ne"), "Zapiši primerjavo in oceno tveganja.")
        if action == "handoff":
            move(c, "technician", stamp)
            return
        require(f.get("insurance") == "AO" and f["risk"] == "ne", "Primer predaj tehniku.")
    if s == "review" and c["id"] == "V32":
        require(f.get("duplicate") in ("da", "ne"), "Zabeleži presojo obeh sporočil.")
    if s == "entry":
        require(f.get("insurance") in ("AO", "AO+KASKO"), "Izberi vrsto zavarovanja.")
    if s == "technician":
        require(action == "decide" and f.get("opinion") and f.get("decision") in
                ("potrdi", "brez_kaska", "zavrni_neveljavno"), "Izberi in utemelji odločitev.")
        c["reviews"].append({"at": stamp, **{k: f.get(k, "") for k in FIELDS[s]}})
        if f["decision"] == "zavrni_neveljavno":
            finish(c, "ZAVRNJENA_NEVELJAVNA", stamp)
        else:
            move(c, "premium", stamp)
        return
    if s == "premium":
        money(f.get("ao", ""))
        money(f.get("casco", ""))
    if s == "offer":
        require(action == "finish" and all(f.get(k) for k in FIELDS[s]), "Izpolni predlogo ponudbe.")
        for k in ("offerAo", "offerCasco", "total"):
            money(f[k])
        require(f["coverage"] in ("AO", "AO+KASKO"))
        reduced = f["insurance"] == "AO+KASKO" and f["coverage"] == "AO"
        finish(c, "PONUDBA_BREZ_KASKA" if reduced else "PONUDBA", stamp)
        return
    require(action == "next" and s in NEXT)
    move(c, NEXT[s], stamp)
