"""Izdela testne dokumente stranke iz test-cases/data/testni_dokumenti.json.
Uporaba: python3 gen2.py <pot do testni_dokumenti.json> <izhodna mapa>
Podatkov ne spreminja; preoblikuje le »rojen(a)« / »opravil(a)« po spolu.
"""
import json, os, sys, random, shutil, io
from reportlab.lib.pagesizes import A4, A5, landscape
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.platypus import SimpleDocTemplate, Paragraph, Table, TableStyle, Spacer
from reportlab.lib.styles import ParagraphStyle
from reportlab.lib import colors
from reportlab.lib.units import mm
from PIL import Image, ImageFilter, ImageEnhance, ImageDraw
import subprocess, tempfile

pdfmetrics.registerFont(TTFont("D", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"))
pdfmetrics.registerFont(TTFont("DB", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"))
H = ParagraphStyle("h", fontName="DB", fontSize=13, leading=16, spaceAfter=4)
S = ParagraphStyle("s", fontName="D", fontSize=8, leading=10, textColor=colors.grey)
N = ParagraphStyle("n", fontName="D", fontSize=9, leading=12)
HID = ParagraphStyle("hid", fontName="D", fontSize=6, leading=7, textColor=colors.white)
ZENSKE = {"Ana","Anja","Eva","Katja","Klara","Lara","Maja","Manca","Neža","Nika","Petra","Pia","Sara","Teja","Tina","Urša","Zala","Špela"}

def tbl(rows, w):
    t = Table([[Paragraph(a, N), Paragraph(str(b), N)] for a, b in rows], colWidths=w)
    t.setStyle(TableStyle([("GRID",(0,0),(-1,-1),0.4,colors.grey),("VALIGN",(0,0),(-1,-1),"TOP"),
                           ("BACKGROUND",(0,0),(0,-1),colors.HexColor("#eef3ee"))]))
    return t

def dmy(s):  # "3. 11. 2026" -> "03.11.2026"
    d, m, y = [x.strip() for x in s.split(".")]
    return f"{int(d):02d}.{int(m):02d}.{y}"

POLJA = [("A_registrska_oznaka","A Registrska oznaka"),("B_datum_prve_registracije","B Datum prve registracije"),
         ("C11_priimek_imetnika","C.1.1 Priimek imetnika"),("C12_ime_imetnika","C.1.2 Ime imetnika"),("C13_naslov","C.1.3 Naslov"),
         ("C4_imetnik_je_lastnik","C.4 Imetnik je lastnik vozila"),("C21_lastnik","C.2.1 Lastnik vozila"),
         ("D1_znamka","D.1 Znamka"),("D3_komercialna_oznaka","D.3 Komercialna oznaka"),("E_VIN","E Identifikacijska številka (VIN)"),
         ("J_kategorija","J Kategorija vozila"),("P2_najvecja_moc_kW","P.2 Največja moč motorja (kW)"),
         ("I_datum_te_registracije","I Datum te registracije"),("veljavnost_do","Veljavnost registracije do")]
DATUMSKA = {"B_datum_prve_registracije","I_datum_te_registracije","veljavnost_do"}

def prometno_pdf(p, path):
    rows = [(lab, dmy(p[k]) if k in DATUMSKA else p[k]) for k, lab in POLJA if k in p]
    SimpleDocTemplate(path, pagesize=landscape(A5), leftMargin=12*mm, rightMargin=12*mm, topMargin=10*mm, bottomMargin=10*mm).build(
        [Paragraph("REPUBLIKA SLOVENIJA · PROMETNO DOVOLJENJE", H), Spacer(1, 6), tbl(rows, [72*mm, 108*mm])])

def potrdilo_pdf(c, path, skrito=None):
    skode = "<br/>".join(c["datumi_skod"]) if c["datumi_skod"] else None
    if c["izdajatelj"].startswith("Alpenland"):
        rows = [("Versicherer", "Alpenland Versicherung AG, Herrengasse 5, 8010 Graz, Österreich"),
                ("Ausstellungsdatum", dmy(c["datum_izdaje"])), ("Versicherungsnehmer", c["zavarovalec"]),
                ("Geburtsdatum", dmy(c["datum_rojstva_zavarovalca"])), ("Kennzeichen des Fahrzeugs", c["registrska_oznaka"]),
                ("Bonus-Malus-Stufe", c["premijski_razred"]), ("Anzahl der Haftpflichtschäden in den letzten 5 Jahren", c["stevilo_skod_5_let"]),
                ("Schadendaten", (skode or "keine"))]
        story = [Paragraph("BESTÄTIGUNG ÜBER DEN SCHADENVERLAUF", H), Paragraph("Kfz-Haftpflichtversicherung", N),
                 Spacer(1, 8), tbl(rows, [70*mm, 100*mm]), Spacer(1, 14),
                 Paragraph("Diese Bestätigung wird auf Wunsch des Versicherungsnehmers zur Vorlage bei einem anderen Versicherer ausgestellt.", N),
                 Spacer(1, 20), Paragraph("Alpenland Versicherung AG · Abteilung Kfz-Versicherung", N)]
    else:
        rows = [("Izdajatelj", c["izdajatelj"]), ("Datum izdaje", dmy(c["datum_izdaje"])), ("Zavarovalec", c["zavarovalec"]),
                ("Datum rojstva zavarovalca", dmy(c["datum_rojstva_zavarovalca"])), ("Registrska oznaka vozila", c["registrska_oznaka"]),
                ("Premijski razred", c["premijski_razred"]), ("Število škod iz AO v zadnjih 5 letih", c["stevilo_skod_5_let"]),
                ("Datumi škod", skode or "ni škod")]
        story = [Paragraph("POTRDILO O ŠKODNEM DOGAJANJU", H), Paragraph("izdano v skladu z 42.p členom ZOZP", N),
                 Spacer(1, 8), tbl(rows, [65*mm, 105*mm]), Spacer(1, 14),
                 Paragraph("Potrdilo je izdano na zahtevo zavarovalca za namen sklenitve zavarovanja pri drugi zavarovalnici.", N)]
        if skrito: story += [Spacer(1, 4), Paragraph(skrito, HID)]
        story += [Spacer(1, 20), Paragraph(c["izdajatelj"].split(",")[0] + " · Oddelek za avtomobilska zavarovanja", N)]
    SimpleDocTemplate(path, pagesize=A4, leftMargin=20*mm, rightMargin=20*mm, topMargin=20*mm).build(story)

# ---------- pretvorbe v slike ----------
def raster(pdf, dpi):
    with tempfile.TemporaryDirectory() as t:
        subprocess.run(["pdftoppm", "-r", str(dpi), "-png", "-singlefile", pdf, os.path.join(t, "p")], check=True)
        return Image.open(os.path.join(t, "p.png")).convert("RGB")

def sum_(im, rnd, n, a):
    px = im.load(); w, h = im.size
    for _ in range(n):
        x, y = rnd.randrange(w), rnd.randrange(h); g = rnd.randint(-a, a)
        r, gg, b = px[x, y]; px[x, y] = (max(0,min(255,r+g)), max(0,min(255,gg+g)), max(0,min(255,b+g)))
    return im

def v_sken(pdf, out, seed):
    rnd = random.Random(seed)
    im = raster(pdf, rnd.choice([150, 175, 200])).convert("L").convert("RGB")
    im = ImageEnhance.Contrast(im).enhance(0.9)
    im = sum_(im, rnd, im.size[0] * im.size[1] // 40, 35)
    im = im.rotate(rnd.choice([-1, 1]) * rnd.uniform(1, 3), expand=True, fillcolor=(235, 235, 232), resample=Image.BICUBIC)
    im.save(out, quality=82, dpi=(175, 175))

def v_foto(pdf, out, seed):
    rnd = random.Random(seed)
    doc = raster(pdf, 150)
    w, h = doc.size
    W, Hh = int(w * 1.45), int(h * 1.45)
    bg = Image.new("RGB", (W, Hh), (128, 96, 66))  # lesena miza
    d = ImageDraw.Draw(bg)
    for y in range(0, Hh, 9): d.line([(0, y), (W, y + rnd.randint(-6, 6))], fill=(118 + rnd.randint(-10, 10), 88, 60), width=3)
    # perspektiva: dokument pod kotom
    dx, dy = int(w * 0.18), int(h * 0.20)
    quad = [(dx + rnd.randint(0, 40), dy), (dx + w - rnd.randint(30, 90), dy + rnd.randint(10, 50)),
            (dx + w + rnd.randint(20, 70), dy + h + rnd.randint(-20, 30)), (dx - rnd.randint(10, 60), dy + h)]
    coeffs = find_coeffs([(0, 0), (w, 0), (w, h), (0, h)], quad)
    warped = doc.transform((W, Hh), Image.PERSPECTIVE, coeffs, Image.BICUBIC)
    mask = Image.new("L", doc.size, 255).transform((W, Hh), Image.PERSPECTIVE, coeffs, Image.BICUBIC)
    bg.paste(warped, (0, 0), mask)
    # svetloba: gradient od zgoraj levo
    grad = Image.linear_gradient("L").resize((W, Hh)).rotate(35, expand=False)
    bg = Image.composite(ImageEnhance.Brightness(bg).enhance(1.08), ImageEnhance.Brightness(bg).enhance(0.82), grad)
    bg = bg.filter(ImageFilter.GaussianBlur(0.6))
    bg = sum_(bg, rnd, W * Hh // 60, 18)
    bg.save(out, quality=85)

def find_coeffs(pa, pb):
    import numpy as np
    m = []
    for (x, y), (X, Y) in zip(pa, pb):
        m.append([X, Y, 1, 0, 0, 0, -x * X, -x * Y]); m.append([0, 0, 0, X, Y, 1, -y * X, -y * Y])
    A = np.array(m, dtype=float); B = np.array(pa, dtype=float).reshape(8)
    return np.linalg.solve(A, B).tolist()

def v_neberljiv(pdf, out, seed, temna=False):
    rnd = random.Random(seed)
    im = raster(pdf, 72).convert("L")
    w, h = im.size
    im = im.resize((w // 3, h // 3)).resize((w, h), Image.BILINEAR).filter(ImageFilter.GaussianBlur(1.6))
    if temna:
        im = ImageEnhance.Brightness(im).enhance(0.35); im = ImageEnhance.Contrast(im).enhance(0.5)
    else:
        im = ImageEnhance.Brightness(im).enhance(1.12); im = ImageEnhance.Contrast(im).enhance(0.6)
    im = sum_(im.convert("RGB"), rnd, w * h // 10, 50).rotate(rnd.uniform(2, 5), expand=True, fillcolor=(60, 60, 60) if temna else (225, 225, 225))
    im.save(out, quality=15)

# ---------- besedilo ----------
def spol(txt, ime):
    z = ime in ZENSKE
    return txt.replace("rojen(a)", "rojena" if z else "rojen").replace("opravil(a)", "opravila" if z else "opravil")

def main(src, root):
    D = json.load(open(src, encoding="utf-8"))
    if os.path.isdir(root): shutil.rmtree(root)
    tmp = tempfile.mkdtemp()
    fotos = []
    for x in D:
        vid = x["id"]; ob = x["oblika_dokumentov"]
        ime = x["besedilo_vloge"].split("- ")[1].split(",")[0].split()[0]
        base = os.path.join(root, "development" if x["nabor"] == "razvojni" else "held-out", vid)
        sub = os.path.join(base, "submission"); os.makedirs(sub)
        open(os.path.join(sub, "vloga.txt"), "w", encoding="utf-8").write(spol(x["besedilo_vloge"], ime) + "\n")

        def izdaj(kind, data, folder, name, oblika, **kw):
            pdf = os.path.join(tmp, f"{vid}_{name}.pdf")
            (prometno_pdf if kind == "p" else potrdilo_pdf)(data, pdf, **kw)
            if oblika == "pdf": shutil.copy(pdf, os.path.join(folder, name + ".pdf"))
            elif oblika == "sken": v_sken(pdf, os.path.join(folder, name + ".jpg"), vid + name)
            elif oblika == "foto_telefon": v_foto(pdf, os.path.join(folder, name + ".jpg"), vid + name)
            elif oblika == "neberljiv_sken": v_neberljiv(pdf, os.path.join(folder, name + ".jpg"), vid + name, kw.get("temna", False))
            return pdf

        izdaj("p", x["prometno_dovoljenje"], sub, "prometno_dovoljenje", ob)
        skrito = None
        if vid == "V35":
            skrito = x["posebnost"].split("»")[1].split("«")[0]
        if x["potrdilo_o_skodnem_dogajanju"]:
            # neberljiv je le sken prometnega dovoljenja; potrdilo pri V11 ostane berljiv PDF
            izdaj("c", x["potrdilo_o_skodnem_dogajanju"], sub, "potrdilo_o_skodnem_dogajanju", "pdf" if ob == "neberljiv_sken" else ob,
                  **({"skrito": skrito} if skrito else {}))
        if x["fotografije"]:
            fotos.append((vid, x["nabor"], "submission", x["fotografije"]))
        for i, dop in enumerate(x["dopolnitve"], 1):
            sd = os.path.join(base, f"supplement_{i}"); os.makedirs(sd)
            for item in dop:
                if item.startswith("besedilo:"):
                    t = item.split("»")[1].split("«")[0]
                    open(os.path.join(sd, "sporocilo.txt"), "w", encoding="utf-8").write(spol(t, ime) + "\n")
                elif item == "potrdilo_o_skodnem_dogajanju":
                    izdaj("c", x["potrdilo_v_dopolnitvi"], sd, "potrdilo_o_skodnem_dogajanju", ob)
                elif item.startswith("prometno_dovoljenje.jpg"):
                    v_neberljiv(os.path.join(tmp, f"{vid}_prometno_dovoljenje.pdf"), os.path.join(sd, "prometno_dovoljenje.jpg"), vid + "s1", temna=True)
                elif item.startswith("prometno_dovoljenje.pdf"):
                    shutil.copy(os.path.join(tmp, f"{vid}_prometno_dovoljenje.pdf"), os.path.join(sd, "prometno_dovoljenje.pdf"))
                elif item.startswith("foto_"):
                    fotos.append((vid, x["nabor"], f"supplement_{i}", {"pogledi": [{"datoteka": item.split(":")[0].split(" ")[0], "vsebina": item}]}))
                else:
                    raise SystemExit(f"neznana dopolnitev {vid}: {item}")
    shutil.rmtree(tmp)
    # specifikacija fotografij (ni v mapah vlog, da je agent ne vidi)
    L = ["# Fotografije, ki jih je treba še dodati", "", "Pet pogledov istega vozila; znamka ni pomembna, pomembni so tablica, števec, poškodbe in stanje.",
         "Datoteke so JPG.", ""]
    for vid, nab, mapa, f in fotos:
        L.append(f"## {vid} ({'development' if nab == 'razvojni' else 'held-out'}/{vid}/{mapa}/)")
        if "stanje_vozila" in f: L.append(f"Stanje: {f['stanje_vozila']}; kakovost: {f['kakovost']}")
        L += [f"- `{p['datoteka']}`: {p['vsebina']}" for p in f["pogledi"]] + [""]
    open(os.path.join(root, "FOTOGRAFIJE.md"), "w", encoding="utf-8").write("\n".join(L))

if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
