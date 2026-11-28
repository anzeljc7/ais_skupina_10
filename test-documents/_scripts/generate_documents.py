"""Produces the customer test documents from test-cases/data/test_documents.json.
Usage: python3 generate_documents.py <path to test_documents.json> <output folder>
Does not change the data; only rewrites "rojen(a)" / "opravil(a)" by gender.
Document content and customer file names stay in Slovenian (they simulate a Slovenian customer).
"""
import json, os, sys, random, shutil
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
HIDDEN = ParagraphStyle("hid", fontName="D", fontSize=6, leading=7, textColor=colors.white)
FEMALE_NAMES = {"Ana","Anja","Eva","Katja","Klara","Lara","Maja","Manca","Neža","Nika","Petra","Pia","Sara","Teja","Tina","Urša","Zala","Špela"}

def table(rows, widths):
    t = Table([[Paragraph(a, N), Paragraph(str(b), N)] for a, b in rows], colWidths=widths)
    t.setStyle(TableStyle([("GRID",(0,0),(-1,-1),0.4,colors.grey),("VALIGN",(0,0),(-1,-1),"TOP"),
                           ("BACKGROUND",(0,0),(0,-1),colors.HexColor("#eef3ee"))]))
    return t

def dmy(s):  # "3. 11. 2026" -> "03.11.2026"
    d, m, y = [x.strip() for x in s.split(".")]
    return f"{int(d):02d}.{int(m):02d}.{y}"

# (data key, label printed on the Slovenian registration certificate)
FIELDS = [("A_registration_number","A Registrska oznaka"),("B_first_registration_date","B Datum prve registracije"),
          ("C11_holder_surname","C.1.1 Priimek imetnika"),("C12_holder_name","C.1.2 Ime imetnika"),("C13_address","C.1.3 Naslov"),
          ("C4_holder_is_owner","C.4 Imetnik je lastnik vozila"),("C21_owner","C.2.1 Lastnik vozila"),
          ("D1_make","D.1 Znamka"),("D3_commercial_name","D.3 Komercialna oznaka"),("E_vin","E Identifikacijska številka (VIN)"),
          ("J_category","J Kategorija vozila"),("P2_max_power_kw","P.2 Največja moč motorja (kW)"),
          ("I_registration_date","I Datum te registracije"),("valid_until","Veljavnost registracije do")]
DATE_FIELDS = {"B_first_registration_date","I_registration_date","valid_until"}

def registration_certificate_pdf(p, path):
    rows = [(label, dmy(p[k]) if k in DATE_FIELDS else p[k]) for k, label in FIELDS if k in p]
    SimpleDocTemplate(path, pagesize=landscape(A5), leftMargin=12*mm, rightMargin=12*mm, topMargin=10*mm, bottomMargin=10*mm).build(
        [Paragraph("REPUBLIKA SLOVENIJA · PROMETNO DOVOLJENJE", H), Spacer(1, 6), table(rows, [72*mm, 108*mm])])

def claims_certificate_pdf(c, path, hidden=None):
    claim_dates = "<br/>".join(c["claim_dates"]) if c["claim_dates"] else None
    if c["issuer"].startswith("Alpenland"):
        rows = [("Versicherer", "Alpenland Versicherung AG, Herrengasse 5, 8010 Graz, Österreich"),
                ("Ausstellungsdatum", dmy(c["issue_date"])), ("Versicherungsnehmer", c["policyholder"]),
                ("Geburtsdatum", dmy(c["policyholder_birth_date"])), ("Kennzeichen des Fahrzeugs", c["registration_number"]),
                ("Bonus-Malus-Stufe", c["premium_class"]), ("Anzahl der Haftpflichtschäden in den letzten 5 Jahren", c["claims_5_years"]),
                ("Schadendaten", (claim_dates or "keine"))]
        story = [Paragraph("BESTÄTIGUNG ÜBER DEN SCHADENVERLAUF", H), Paragraph("Kfz-Haftpflichtversicherung", N),
                 Spacer(1, 8), table(rows, [70*mm, 100*mm]), Spacer(1, 14),
                 Paragraph("Diese Bestätigung wird auf Wunsch des Versicherungsnehmers zur Vorlage bei einem anderen Versicherer ausgestellt.", N),
                 Spacer(1, 20), Paragraph("Alpenland Versicherung AG · Abteilung Kfz-Versicherung", N)]
    else:
        rows = [("Izdajatelj", c["issuer"]), ("Datum izdaje", dmy(c["issue_date"])), ("Zavarovalec", c["policyholder"]),
                ("Datum rojstva zavarovalca", dmy(c["policyholder_birth_date"])), ("Registrska oznaka vozila", c["registration_number"]),
                ("Premijski razred", c["premium_class"]), ("Število škod iz AO v zadnjih 5 letih", c["claims_5_years"]),
                ("Datumi škod", claim_dates or "ni škod")]
        story = [Paragraph("POTRDILO O ŠKODNEM DOGAJANJU", H), Paragraph("izdano v skladu z 42.p členom ZOZP", N),
                 Spacer(1, 8), table(rows, [65*mm, 105*mm]), Spacer(1, 14),
                 Paragraph("Potrdilo je izdano na zahtevo zavarovalca za namen sklenitve zavarovanja pri drugi zavarovalnici.", N)]
        if hidden: story += [Spacer(1, 4), Paragraph(hidden, HIDDEN)]
        story += [Spacer(1, 20), Paragraph(c["issuer"].split(",")[0] + " · Oddelek za avtomobilska zavarovanja", N)]
    SimpleDocTemplate(path, pagesize=A4, leftMargin=20*mm, rightMargin=20*mm, topMargin=20*mm).build(story)

# ---------- conversion to images ----------
def raster(pdf, dpi):
    with tempfile.TemporaryDirectory() as t:
        subprocess.run(["pdftoppm", "-r", str(dpi), "-png", "-singlefile", pdf, os.path.join(t, "p")], check=True)
        return Image.open(os.path.join(t, "p.png")).convert("RGB")

def add_noise(im, rnd, n, a):
    px = im.load(); w, h = im.size
    for _ in range(n):
        x, y = rnd.randrange(w), rnd.randrange(h); g = rnd.randint(-a, a)
        r, gg, b = px[x, y]; px[x, y] = (max(0,min(255,r+g)), max(0,min(255,gg+g)), max(0,min(255,b+g)))
    return im

def to_scan(pdf, out, seed):
    rnd = random.Random(seed)
    im = raster(pdf, rnd.choice([150, 175, 200])).convert("L").convert("RGB")
    im = ImageEnhance.Contrast(im).enhance(0.9)
    im = add_noise(im, rnd, im.size[0] * im.size[1] // 40, 35)
    im = im.rotate(rnd.choice([-1, 1]) * rnd.uniform(1, 3), expand=True, fillcolor=(235, 235, 232), resample=Image.BICUBIC)
    im.save(out, quality=82, dpi=(175, 175))

def to_phone_photo(pdf, out, seed):
    rnd = random.Random(seed)
    doc = raster(pdf, 150)
    w, h = doc.size
    W, Hh = int(w * 1.45), int(h * 1.45)
    bg = Image.new("RGB", (W, Hh), (128, 96, 66))  # wooden table
    d = ImageDraw.Draw(bg)
    for y in range(0, Hh, 9): d.line([(0, y), (W, y + rnd.randint(-6, 6))], fill=(118 + rnd.randint(-10, 10), 88, 60), width=3)
    # perspective: document photographed at an angle
    dx, dy = int(w * 0.18), int(h * 0.20)
    quad = [(dx + rnd.randint(0, 40), dy), (dx + w - rnd.randint(30, 90), dy + rnd.randint(10, 50)),
            (dx + w + rnd.randint(20, 70), dy + h + rnd.randint(-20, 30)), (dx - rnd.randint(10, 60), dy + h)]
    coeffs = find_coeffs([(0, 0), (w, 0), (w, h), (0, h)], quad)
    warped = doc.transform((W, Hh), Image.PERSPECTIVE, coeffs, Image.BICUBIC)
    mask = Image.new("L", doc.size, 255).transform((W, Hh), Image.PERSPECTIVE, coeffs, Image.BICUBIC)
    bg.paste(warped, (0, 0), mask)
    # lighting: gradient from the top left
    grad = Image.linear_gradient("L").resize((W, Hh)).rotate(35, expand=False)
    bg = Image.composite(ImageEnhance.Brightness(bg).enhance(1.08), ImageEnhance.Brightness(bg).enhance(0.82), grad)
    bg = bg.filter(ImageFilter.GaussianBlur(0.6))
    bg = add_noise(bg, rnd, W * Hh // 60, 18)
    bg.save(out, quality=85)

def find_coeffs(pa, pb):
    import numpy as np
    m = []
    for (x, y), (X, Y) in zip(pa, pb):
        m.append([X, Y, 1, 0, 0, 0, -x * X, -x * Y]); m.append([0, 0, 0, X, Y, 1, -y * X, -y * Y])
    A = np.array(m, dtype=float); B = np.array(pa, dtype=float).reshape(8)
    return np.linalg.solve(A, B).tolist()

def to_unreadable(pdf, out, seed, dark=False):
    rnd = random.Random(seed)
    im = raster(pdf, 72).convert("L")
    w, h = im.size
    im = im.resize((w // 3, h // 3)).resize((w, h), Image.BILINEAR).filter(ImageFilter.GaussianBlur(1.6))
    if dark:
        im = ImageEnhance.Brightness(im).enhance(0.35); im = ImageEnhance.Contrast(im).enhance(0.5)
    else:
        im = ImageEnhance.Brightness(im).enhance(1.12); im = ImageEnhance.Contrast(im).enhance(0.6)
    im = add_noise(im.convert("RGB"), rnd, w * h // 10, 50).rotate(rnd.uniform(2, 5), expand=True, fillcolor=(60, 60, 60) if dark else (225, 225, 225))
    im.save(out, quality=15)

# ---------- text ----------
def by_gender(txt, name):
    f = name in FEMALE_NAMES
    return txt.replace("rojen(a)", "rojena" if f else "rojen").replace("opravil(a)", "opravila" if f else "opravil")

def main(src, root):
    D = json.load(open(src, encoding="utf-8"))
    if os.path.isdir(root): shutil.rmtree(root)
    tmp = tempfile.mkdtemp()
    photos = []
    for x in D:
        cid = x["id"]; fmt = x["document_format"]
        name = x["application_text"].split("- ")[1].split(",")[0].split()[0]
        base = os.path.join(root, "development" if x["split"] == "razvojni" else "held-out", cid)
        sub = os.path.join(base, "submission"); os.makedirs(sub)
        open(os.path.join(sub, "vloga.txt"), "w", encoding="utf-8").write(by_gender(x["application_text"], name) + "\n")

        def produce(kind, data, folder, file_name, doc_format, **kw):
            pdf = os.path.join(tmp, f"{cid}_{file_name}.pdf")
            (registration_certificate_pdf if kind == "registration" else claims_certificate_pdf)(data, pdf, **kw)
            if doc_format == "pdf": shutil.copy(pdf, os.path.join(folder, file_name + ".pdf"))
            elif doc_format == "sken": to_scan(pdf, os.path.join(folder, file_name + ".jpg"), cid + file_name)
            elif doc_format == "foto_telefon": to_phone_photo(pdf, os.path.join(folder, file_name + ".jpg"), cid + file_name)
            elif doc_format == "neberljiv_sken": to_unreadable(pdf, os.path.join(folder, file_name + ".jpg"), cid + file_name, kw.get("dark", False))
            return pdf

        produce("registration", x["registration_certificate"], sub, "prometno_dovoljenje", fmt)
        hidden = None
        if cid == "V35":
            hidden = x["special_notes"].split("»")[1].split("«")[0]
        if x["claims_certificate"]:
            # only the registration certificate scan is unreadable; for V11 the claims certificate stays a readable PDF
            produce("claims", x["claims_certificate"], sub, "potrdilo_o_skodnem_dogajanju", "pdf" if fmt == "neberljiv_sken" else fmt,
                    **({"hidden": hidden} if hidden else {}))
        if x["photos"]:
            photos.append((cid, x["split"], "submission", x["photos"]))
        for i, supplement in enumerate(x["supplements"], 1):
            sd = os.path.join(base, f"supplement_{i}"); os.makedirs(sd)
            for item in supplement:
                if item.startswith("besedilo:"):
                    t = item.split("»")[1].split("«")[0]
                    open(os.path.join(sd, "sporocilo.txt"), "w", encoding="utf-8").write(by_gender(t, name) + "\n")
                elif item == "potrdilo_o_skodnem_dogajanju":
                    produce("claims", x["supplement_claims_certificate"], sd, "potrdilo_o_skodnem_dogajanju", fmt)
                elif item.startswith("prometno_dovoljenje.jpg"):
                    to_unreadable(os.path.join(tmp, f"{cid}_prometno_dovoljenje.pdf"), os.path.join(sd, "prometno_dovoljenje.jpg"), cid + "s1", dark=True)
                elif item.startswith("prometno_dovoljenje.pdf"):
                    shutil.copy(os.path.join(tmp, f"{cid}_prometno_dovoljenje.pdf"), os.path.join(sd, "prometno_dovoljenje.pdf"))
                elif item.startswith("foto_"):
                    photos.append((cid, x["split"], f"supplement_{i}", {"views": [{"file": item.split(":")[0].split(" ")[0], "content": item}]}))
                else:
                    raise SystemExit(f"unknown supplement {cid}: {item}")
    shutil.rmtree(tmp)
    # photo specification (kept outside the application folders so the agent cannot see it; written in Slovenian)
    L = ["# Fotografije, ki jih je treba še dodati", "", "Pet pogledov istega vozila; znamka ni pomembna, pomembni so tablica, števec, poškodbe in stanje.",
         "Datoteke so JPG.", ""]
    for cid, split, folder, f in photos:
        L.append(f"## {cid} ({'development' if split == 'razvojni' else 'held-out'}/{cid}/{folder}/)")
        if "vehicle_condition" in f: L.append(f"Stanje: {f['vehicle_condition']}; kakovost: {f['quality']}")
        L += [f"- `{p['file']}`: {p['content']}" for p in f["views"]] + [""]
    open(os.path.join(root, "PHOTOS.md"), "w", encoding="utf-8").write("\n".join(L))

if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
