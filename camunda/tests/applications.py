"""Submits a test application's documents to Applications, the way the customer portal does; Applications starts the
process (its dispatcher publishes application-received). The case id is the external reference, from which the agent
stubs take the test case.

Used by the process test; also runnable by hand (the whole stack must run):

    python camunda/tests/applications.py V04

Documents are read (never written) from test-documents/development/<case>/submission and supplement_<n>. The file name
gives the document slot: foto_spredaj_2.jpg -> foto_spredaj. Held-out applications are refused unless --held-out is
given: they are for the final evaluation only. The customer's number and the date of the application are not in the
documents; they are taken from the test case (test-cases/data/test_set.json), so the results do not depend on the day of
the test (ages and periods are counted from that date). Test applications have no owner (no customer account), so their offer
is accepted through Offers' internal route. Standard library only.
"""
from __future__ import annotations

import json
import mimetypes
import os
import re
import sys
import urllib.error
import urllib.request
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TEST_SET = ROOT / "test-cases" / "data" / "test_set.json"
APPLICATIONS_URL = os.environ.get("APPLICATIONS_URL", "http://localhost:8083").rstrip("/")
OFFERS_URL = os.environ.get("OFFERS_URL", "http://localhost:8086").rstrip("/")
POLICIES_URL = os.environ.get("POLICIES_URL", "http://localhost:8087").rstrip("/")
MEDIA_TYPES = {".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".png": "image/png", ".pdf": "application/pdf", ".txt": "text/plain"}


def case_folder(case_id: str, held_out: bool = False) -> Path:
    for split in ("development", "held-out") if held_out else ("development",):
        folder = ROOT / "test-documents" / split / case_id
        if folder.is_dir():
            return folder
    raise FileNotFoundError(f"{case_id}: no folder in test-documents/development"
                            + ("" if held_out else " (held-out applications need --held-out)"))


def files_of(folder: Path) -> list[tuple[str, str, str, bytes]]:
    """(slot, file name, media type, content) for every file in the folder."""
    files = []
    for path in sorted(folder.iterdir()):
        if path.is_file():
            slot = re.sub(r"_\d+$", "", path.stem)
            media_type = MEDIA_TYPES.get(path.suffix.lower()) or mimetypes.guess_type(path.name)[0] or "application/octet-stream"
            files.append((slot, path.name, media_type, path.read_bytes()))
    return files


def multipart(files: list[tuple[str, str, str, bytes]], fields: dict[str, str]) -> tuple[bytes, str]:
    boundary = f"----ais10{uuid.uuid4().hex}"
    parts = []
    for name, value in fields.items():
        parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"\r\n\r\n{value}\r\n'.encode())
    for slot, file_name, media_type, content in files:
        parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="{slot}"; filename="{file_name}"\r\n'
                     f"Content-Type: {media_type}\r\n\r\n".encode() + content + b"\r\n")
    parts.append(f"--{boundary}--\r\n".encode())
    return b"".join(parts), f"multipart/form-data; boundary={boundary}"


def post(path: str, files, fields: dict[str, str], idempotency_key: str) -> tuple[int, dict]:
    body, content_type = multipart(files, fields)
    request = urllib.request.Request(f"{APPLICATIONS_URL}{path}", data=body, method="POST", headers={
        "Content-Type": content_type, "Idempotency-Key": idempotency_key, "X-Actor": "stranka"})
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            return response.status, json.loads(response.read())
    except urllib.error.HTTPError as e:
        return e.code, json.loads(e.read() or b"{}")


def get(path: str, base: str = APPLICATIONS_URL) -> dict:
    with urllib.request.urlopen(f"{base}{path}", timeout=30) as response:
        return json.loads(response.read())


def accept_offer(number: str) -> int:
    """Accepts the offer the way the customer does (Offers tells the process and Applications); returns the HTTP status."""
    request = urllib.request.Request(f"{OFFERS_URL}/api/v1/offers/{number}/acceptance", data=b"", method="POST",
                                     headers={"X-Actor": "stranka"})
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            return response.status
    except urllib.error.HTTPError as e:
        return e.code


def submission_fields(case_id: str) -> dict[str, str]:
    """What is not in the documents: the case id, the customer's number and the date of the application."""
    case = next(c for c in json.loads(TEST_SET.read_text(encoding="utf-8")) if c["id"] == case_id)
    return {"externalReference": case_id, "customerNumber": case["steps"]["extraction"]["customer"]["id"],
            "applicationDate": case["application_date"]}


def submit(case_id: str, idempotency_key: str | None = None, held_out: bool = False,
           new_customer: bool = False) -> tuple[int, dict]:
    """Submits the case's submission folder; returns (HTTP status, application). A new customer has no number yet."""
    files = files_of(case_folder(case_id, held_out) / "submission")
    fields = submission_fields(case_id)
    if new_customer:
        del fields["customerNumber"]
    return post("/api/v1/applications", files, fields, idempotency_key or f"{case_id}-{uuid.uuid4().hex}")


def supplement(application_id: str, case_id: str, round_: int, held_out: bool = False) -> int:
    """Uploads supplement_<round> of the case if it exists (the application must wait for it); returns the number of files
    sent (0: no such folder). Applications passes the supplement on to the process."""
    folder = case_folder(case_id, held_out) / f"supplement_{round_}"
    if not folder.is_dir():
        return 0
    files = files_of(folder)
    status, body = post(f"/api/v1/applications/{application_id}/supplements", files, {},
                        f"{application_id}-supplement-{round_}")
    if status not in (200, 201):
        raise RuntimeError(f"supplement {round_} of {case_id}: HTTP {status} {body}")
    return len(files)


def main() -> int:
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    if len(args) != 1:
        print(__doc__)
        return 2
    case_id, held_out = args[0], "--held-out" in sys.argv
    status, application = submit(case_id, held_out=held_out)
    if status not in (200, 201):
        print(f"submission failed: HTTP {status} {application}")
        return 1
    print(f"{case_id}: application {application['id']} ({application['reference']}) with {len(application['documents'])} "
          "documents; Applications starts the process")
    return 0


if __name__ == "__main__":
    sys.exit(main())
