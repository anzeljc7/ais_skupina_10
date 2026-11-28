"""Dejstva, zastavice in pot obravnave. Referenčna implementacija tabel DMN (orakelj za teste)."""
from __future__ import annotations

from datetime import date

from .registri import Registri
from .tarifa import ZACETNI_RAZRED, je_mlad_voznik, polna_leta

RAZLICICA_PRAVIL = "pravila-v1"
PRAG_SKOD_3_LETA = 3
PRAG_VREDNOSTI = 40_000
PRAG_STAROSTI_KASKO = 10
PRAG_KM_ODSTOPANJE = 0.10
PRAG_ZANESLJIVOSTI = 0.80
NAJVEC_KROGOV = 3

ZASTAVICE = {
    "N1": "vozila ni v registru ali se VIN ne ujema",
    "N2": "vlagatelj ni lastnik niti vpisani uporabnik vozila",
    "N3": "potrdilo o škodnem dogajanju se ne ujema z evidenco",
    "N4": "moč motorja ali datum prve registracije se ne ujemata z registrom",
    "N5": "registrska oznaka na fotografiji ni enaka oznaki v vlogi",
    "N6": "odčitani kilometri odstopajo od navedenih za več kot 10 %",
    "T1": "tri ali več škod v zadnjih treh letih",
    "T2": "vrednost vozila nad 40.000 EUR",
    "T3": "na fotografijah je zaznana poškodba",
    "T4": "vozilo je starejše od 10 let",
    "T5": "tuje potrdilo ali potrdilo brez zapisa v evidenci",
    "Z1": "zanesljivost agenta pod 0,80 ali neveljavna oblika ključnega polja",
    "Z2": "fotografije so nezadostne",
    "S1": "agent ali orodje ni uspelo",
    "D1": "vloga po treh krogih dopolnitev ni popolna",
}


def doloci_dejstva(primer: dict, registri: Registri) -> dict:
    """Deterministične primerjave nad izhodi agentov in registri. Brez presoje."""
    k = primer["koraki"]
    vloga, foto, meta = k["ekstrakcija"], k.get("fotografije"), k.get("meta", {})
    na_dan = date.fromisoformat(primer["datum_vloge"])
    kasko = vloga["zavarovanje"]["vrsta"] == "AO+KASKO"
    napaka = meta.get("napaka")
    d: dict = {"kasko": kasko, "napaka": napaka,
               "krogi_dopolnitve": meta.get("krogi_dopolnitve", 0), "manjka": vloga.get("manjka", []),
               "zanesljivost": min(meta.get("zanesljivost", {"vsi": 1.0}).values())}
    d["mlad_voznik"] = je_mlad_voznik(date.fromisoformat(vloga["stranka"]["datum_rojstva"]),
                                      date.fromisoformat(vloga["stranka"]["datum_izpita"]), na_dan)
    d["registri_dosegljivi"] = napaka != "registri"
    if d["registri_dosegljivi"]:
        v = registri.poisci_vozilo(vloga["vozilo"]["registrska"])
        d["vozilo_v_registru"] = v is not None
        if v:
            d["vin_ujemanje"] = v["vin"] == vloga["vozilo"]["vin"]
            d["vlagatelj_upravicen"] = vloga["stranka"]["id"] in (v["lastnik"], v.get("uporabnik"))
            d["tehnicni_ujemanje"] = (v["moc_kw"] == vloga["vozilo"]["moc_kw"]
                                      and v["prva_registracija"] == vloga["vozilo"]["prva_registracija"])
            d["vozilo"] = v
            d["starost_vozila"] = polna_leta(date.fromisoformat(v["prva_registracija"]), na_dan)
        sd = registri.skodno_dogajanje(vloga["stranka"]["id"], na_dan)
        d["skodno_dogajanje"] = sd
        d["razred"] = sd["razred"] if sd["obstaja"] else ZACETNI_RAZRED
        potrdilo = vloga.get("potrdilo")
        d["potrdilo_predlozeno"] = potrdilo is not None
        d["potrdilo_tuje_ali_brez_zapisa"] = bool(potrdilo) and (potrdilo.get("tuje", False) or not sd["obstaja"])
        d["potrdilo_ujemanje"] = (not potrdilo or potrdilo.get("tuje", False) or not sd["obstaja"]
                                  or (potrdilo["razred"] == sd["razred"] and potrdilo["skode_5_let"] == sd["skode_5"]))
    d["ocena_na_voljo"] = kasko and foto is not None and napaka != "ocena"
    if d["ocena_na_voljo"]:
        d["foto_registrska_ujemanje"] = foto["registrska"] == vloga["vozilo"]["registrska"]
        km_vloga = vloga["vozilo"]["km"]
        d["km_odstopanje"] = abs(foto["km"] - km_vloga) / km_vloga
        d["poskodbe"] = foto["poskodbe"]
        d["pogledi_manjkajo"] = foto.get("pogledi_manjkajo", [])
        if d.get("vozilo"):
            v = d["vozilo"]
            d["vrednost"] = registri.oceni_vrednost(v["znamka"], v["model"], date.fromisoformat(v["prva_registracija"]),
                                                    foto["km"], foto["stanje"], na_dan)
    return d


def doloci_zastavice(d: dict) -> list[str]:
    """Tabela DMN »Zastavice« (hit policy COLLECT): vsaka vrstica doda eno zastavico."""
    z: list[str] = []
    if d["registri_dosegljivi"]:
        v_registru = d["vozilo_v_registru"]
        if not v_registru or not d["vin_ujemanje"]:
            z.append("N1")
        if v_registru and not d["vlagatelj_upravicen"]:
            z.append("N2")
        if not d["potrdilo_ujemanje"]:
            z.append("N3")
        if v_registru and not d["tehnicni_ujemanje"]:
            z.append("N4")
    if d["ocena_na_voljo"]:
        if not d["foto_registrska_ujemanje"]:
            z.append("N5")
        if d["km_odstopanje"] > PRAG_KM_ODSTOPANJE:
            z.append("N6")
    if d["registri_dosegljivi"] and d["skodno_dogajanje"]["skode_3"] >= PRAG_SKOD_3_LETA:
        z.append("T1")
    if d["ocena_na_voljo"]:
        if d.get("vrednost") is not None and d["vrednost"] > PRAG_VREDNOSTI:
            z.append("T2")
        if d["poskodbe"]:
            z.append("T3")
    if d["kasko"] and d.get("starost_vozila", 0) > PRAG_STAROSTI_KASKO:
        z.append("T4")
    if d["registri_dosegljivi"] and d["potrdilo_tuje_ali_brez_zapisa"]:
        z.append("T5")
    if d["zanesljivost"] < PRAG_ZANESLJIVOSTI:
        z.append("Z1")
    if d["ocena_na_voljo"] and d["pogledi_manjkajo"]:
        z.append("Z2")
    if d["napaka"]:
        z.append("S1")
    if d["krogi_dopolnitve"] >= NAJVEC_KROGOV and d["manjka"]:
        z.append("D1")
    return z


def doloci_pot(zastavice: list[str]) -> str:
    """Tabela DMN »Pot« (hit policy FIRST): katerakoli zastavica pomeni pregled tehnika."""
    return "PREGLED" if zastavice else "SAMODEJNO"
