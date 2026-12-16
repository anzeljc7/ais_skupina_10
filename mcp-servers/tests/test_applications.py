"""mcp-applications against a fake Applications: permissions per tool, reading documents and photos, writing records."""
from __future__ import annotations

import base64
import io
import json
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import pytest
from conftest import ISSUER, call, make_token, post_mcp, serve, with_client
from PIL import Image

from applications.applications_client import ApplicationsClient
from applications.server import create_app
from common.keycloak_auth import KeycloakTokenVerifier

ROOT = Path(__file__).resolve().parents[2]
APP = "01990000-0000-7000-8000-000000000001"
EMPTY = "01990000-0000-7000-8000-000000000002"  # exists, nothing extracted yet
UNKNOWN = "01990000-0000-7000-8000-000000000404"
DOWN = "01990000-0000-7000-8000-000000000503"

EXTRACTION = {"applicationDate": "2026-11-16", "customer": {"id": "S-1", "name": "Ana", "birthDate": "1988-11-02", "licenseDate": None},
              "vehicle": {"registration": "LJ 11-TST", "vin": None, "make": "Test", "model": "Avto", "firstRegistration": "2023-03-14",
                          "powerKw": 85, "km": 42000},
              "insurance": {"type": "AO+KASKO", "deductible": 1}, "certificate": None, "missing": ["vin"], "confidence": 0.9}
ASSESSMENT = {"readings": {"registration": "LJ 11-TST", "km": 42300}, "damages": [], "condition": "dobro", "missingViews": [],
              "unusableViews": ["zadaj"], "value": 18600, "photoRegistrationMatch": True, "kmDeviation": 0.007, "confidence": 0.9}


def jpeg(size=(60, 40), **options) -> bytes:
    buffer = io.BytesIO()
    Image.new("RGB", size, "red").save(buffer, "JPEG", **options)
    return buffer.getvalue()


def development_pdf() -> bytes:
    return (ROOT / "test-documents/development/V01/submission/prometno_dovoljenje.pdf").read_bytes()


def scanned_pdf() -> bytes:
    buffer = io.BytesIO()
    Image.new("RGB", (600, 800), "white").save(buffer, "PDF")
    return buffer.getvalue()


# id -> (kind, view, round, media type, content)
DOCUMENTS = {
    "text": ("vloga", None, 0, "text/plain", "Prosim za kasko, č š ž.".encode()),
    "pdf": ("prometno_dovoljenje", None, 0, "application/pdf", development_pdf()),
    "scan": ("potrdilo_o_skodnem_dogajanju", None, 0, "application/pdf", scanned_pdf()),
    "broken": ("priloga", None, 1, "application/pdf", b"%PDF-broken"),
    "front": ("fotografija", "spredaj", 0, "image/jpeg", jpeg()),
    "front2": ("fotografija", "spredaj", 1, "image/jpeg", jpeg((80, 40))),
    "meter": ("fotografija", "stevec", 0, "image/jpeg", jpeg()),
}


class FakeApplications(BaseHTTPRequestHandler):
    writes: list[tuple[str, str, dict]] = []

    def do_GET(self):
        application, path = self.parts()
        if application == DOWN:
            return self.answer(503, {})
        if application not in (APP, EMPTY):
            return self.answer(404, {"title": "Application not found", "detail": "No application."})
        if path == "documents":
            return self.answer(200, {"items": [
                {"id": id_, "kind": kind, "view": view, "round": round_, "mediaType": media, "fileName": "SECRET-NAME.pdf"}
                for id_, (kind, view, round_, media, _) in DOCUMENTS.items()]})
        if path == "extraction":
            if application == EMPTY:
                return self.answer(404, {"title": "Record not found", "detail": "Nothing yet."})
            return self.answer(200, {"version": 2, "createdAt": "2026-12-16T10:00:00Z", "actor": "agent-intake", "data": EXTRACTION})
        _, _, _, media, content = DOCUMENTS[path.split("/")[1]]
        return self.answer(200, content, media)

    def do_PUT(self):
        _, path = self.parts()
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        self.writes.append((path, self.headers["X-Actor"], body))
        if body["confidence"] == 0.123:
            return self.answer(400, {"errors": {"vehicle.km": ["must not be negative"]}})
        return self.answer(200, {"version": 1, "changed": True, "createdAt": "2026-12-16T10:00:00Z"})

    def parts(self) -> tuple[str, str]:
        _, _, _, _, application, path = self.path.split("/", 5)
        return application, path

    def answer(self, status: int, body, media="application/json"):
        data = body if isinstance(body, bytes) else json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", media)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *_):
        pass


@pytest.fixture(scope="module")
def url(backends):
    fake = ThreadingHTTPServer(("127.0.0.1", 0), FakeApplications)
    threading.Thread(target=fake.serve_forever, daemon=True).start()
    verifier = KeycloakTokenVerifier(issuer=ISSUER, jwks_url=f"{backends}/certs", audience="mcp-applications")
    yield from serve(create_app(verifier, ApplicationsClient(f"http://127.0.0.1:{fake.server_port}"), ISSUER))
    fake.shutdown()


@pytest.fixture
def writes():
    FakeApplications.writes.clear()
    return FakeApplications.writes


def realm_roles(agent: str) -> list[str]:
    """Roles on mcp-applications as configured in the realm, so the matrix below checks the real configuration."""
    realm = json.loads((ROOT / "infra/keycloak/realm/ais10-realm.json").read_text(encoding="utf-8"))
    user = next(u for u in realm["users"] if u.get("serviceAccountClientId") == agent)
    return user["clientRoles"]["mcp-applications"]


def token(agent: str, roles: list[str] | None = None) -> str:
    return make_token(aud="mcp-applications", azp=agent, resource_access={
        "mcp-applications": {"roles": realm_roles(agent) if roles is None else roles}})


TOOLS = {
    "preberi_vlogo": ({}, {"agent-intake"}),
    "zapisi_izluscene_podatke": ({"data": EXTRACTION}, {"agent-intake"}),
    "preberi_podatke": ({}, {"agent-assessment", "agent-justification"}),
    "preberi_fotografije": ({}, {"agent-assessment"}),
    "zapisi_oceno_vozila": ({"assessment": ASSESSMENT}, {"agent-assessment"}),
}


# --- permissions ---

@pytest.mark.parametrize("tool", TOOLS)
@pytest.mark.parametrize("agent", ["agent-intake", "agent-assessment", "agent-justification"])
def test_each_agent_can_use_only_its_tools(url, writes, agent, tool):
    arguments, allowed = TOOLS[tool]
    result = call(url, token(agent), tool, {"applicationId": APP} | arguments)
    if agent in allowed:
        assert not result.is_error, result.content
    else:
        assert result.is_error and "FORBIDDEN" in result.content[0].text
        assert writes == []


def test_the_matrix_covers_every_tool(url):
    tools = with_client(url, token("agent-intake"), lambda client: client.list_tools()).tools
    assert {t.name for t in tools} == set(TOOLS)


def test_token_without_roles_can_use_no_tool(url):
    for tool, (arguments, _) in TOOLS.items():
        assert "FORBIDDEN" in call(url, token("agent-intake", []), tool, {"applicationId": APP} | arguments).content[0].text


def test_token_for_the_other_server_is_refused(url):
    assert post_mcp(url, make_token(aud="mcp-registries")).status_code == 401
    assert post_mcp(url, None).status_code == 401


# --- reading ---

def blocks(result) -> list:
    """JSON headers as dicts, texts as str, images as PIL images."""
    items = []
    for block in result.content:
        if block.type == "image":
            items.append(Image.open(io.BytesIO(base64.b64decode(block.data))))
        else:
            items.append(json.loads(block.text) if block.text.startswith("{") else block.text)
    return items


def test_application_documents(url):
    result = call(url, token("agent-intake"), "preberi_vlogo", {"applicationId": APP})
    summary, *rest = blocks(result)
    assert summary == {"photoViews": ["spredaj", "stevec"], "missingPhotoViews": ["zadaj", "levo", "desno"]}
    assert rest[0] == {"documentId": "text", "kind": "vloga", "round": 0}
    assert rest[1] == "Prosim za kasko, č š ž."
    assert rest[2]["documentId"] == "pdf" and "SIM00000000000001" in rest[3]  # PDF with text: the text
    assert rest[4]["documentId"] == "scan" and isinstance(rest[5], Image.Image)  # PDF without text: an image of the page
    assert rest[6] == {"documentId": "broken", "kind": "priloga", "round": 1, "unreadable": True}
    assert len(rest) == 7  # no photos: intake only sees which views exist
    assert "SECRET" not in result.model_dump_json()


def test_photos(url):
    summary, *rest = blocks(call(url, token("agent-assessment"), "preberi_fotografije", {"applicationId": APP}))
    assert summary == {"missingPhotoViews": ["zadaj", "levo", "desno"]}
    assert [(h["documentId"], h["view"], h["round"]) for h in rest[::2]] == [
        ("front", "spredaj", 0), ("front2", "spredaj", 1), ("meter", "stevec", 0)]
    assert [image.size for image in rest[1::2]] == [(60, 40), (80, 40), (60, 40)]


def test_extracted_data(url):
    result = call(url, token("agent-assessment"), "preberi_podatke", {"applicationId": APP})
    assert result.structured_content == {"version": 2, "data": EXTRACTION}


# --- writing ---

@pytest.mark.parametrize(("agent", "tool", "argument", "data", "path"), [
    ("agent-intake", "zapisi_izluscene_podatke", "data", EXTRACTION, "extraction"),
    ("agent-assessment", "zapisi_oceno_vozila", "assessment", ASSESSMENT, "vehicle-assessment")])
def test_write_keeps_the_data_and_names_the_agent(url, writes, agent, tool, argument, data, path):
    result = call(url, token(agent), tool, {"applicationId": APP, argument: data})
    assert result.structured_content == {"version": 1, "changed": True}
    (written_path, actor, body), = writes
    assert (written_path, actor) == (path, agent)
    assert body == data


@pytest.mark.parametrize("change", [
    {"confidence": 2}, {"missing": None}, {"insurance": {"type": "KASKO"}}, {"premium": 50}, {"vehicle": {"powerKW": 85}}])
def test_invalid_or_unknown_fields_are_refused(url, writes, change):
    assert call(url, token("agent-intake"), "zapisi_izluscene_podatke", {"applicationId": APP, "data": EXTRACTION | change}).is_error
    assert writes == []


# --- errors ---

@pytest.mark.parametrize(("application", "code"), [
    (UNKNOWN, "APPLICATION_NOT_FOUND"), (EMPTY, "RECORD_NOT_FOUND"), (DOWN, "APPLICATIONS_UNAVAILABLE")])
def test_errors_have_distinct_codes(url, application, code):
    result = call(url, token("agent-assessment"), "preberi_podatke", {"applicationId": application})
    assert result.is_error and code in result.content[0].text


def test_data_refused_by_applications(url):
    result = call(url, token("agent-intake"), "zapisi_izluscene_podatke",
                  {"applicationId": APP, "data": EXTRACTION | {"confidence": 0.123}})
    assert result.is_error and "INVALID_DATA: vehicle.km: must not be negative" in result.content[0].text


@pytest.mark.parametrize("application", ["", "V04", "../../applications", f"{APP}/../x"])
def test_application_id_must_be_a_uuid(url, application):
    assert call(url, token("agent-assessment"), "preberi_podatke", {"applicationId": application}).is_error
