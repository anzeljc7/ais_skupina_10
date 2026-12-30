"""Fakes for the graph: mcp-applications answering like preberi_vlogo and zapisi_izluscene_podatke, and a scripted model."""
from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "agents" / "common"))
sys.path.insert(0, str(ROOT / "agents" / "intake"))
sys.path.insert(0, str(ROOT / "mcp-servers"))  # applications.records, the schema the tool accepts

from mcp_types import ImageContent, TextContent  # noqa: E402

from intake.documents import Group  # noqa: E402
from intake.model import Answer, ModelUnavailable  # noqa: E402
from intake.tools import Unreachable  # noqa: E402

APP = "8a6e0d1c-3f4b-4c1e-9d55-0d6c4c2f7a10"
VIEWS = ["spredaj", "zadaj", "levo", "desno", "stevec"]


def text(value: str | dict) -> TextContent:
    return TextContent(type="text", text=value if isinstance(value, str) else json.dumps(value, ensure_ascii=False))


def doc(document_id: str, kind: str, *parts, round_: int = 0, unreadable: bool = False) -> list:
    header = {"documentId": document_id, "kind": kind, "round": round_} | ({"unreadable": True} if unreadable else {})
    return [text(header), *(p if isinstance(p, ImageContent) else text(p) for p in parts)]


def image() -> ImageContent:
    return ImageContent(type="image", data="aW1hZ2U=", mime_type="image/png")


def submission(*documents: list, photos: tuple[str, ...] = ()) -> list:
    """Blocks as preberi_vlogo returns them: the summary of photo views, then the documents."""
    summary = {"photoViews": [v for v in VIEWS if v in photos], "missingPhotoViews": [v for v in VIEWS if v not in photos]}
    return [text(summary)] + [block for document in documents for block in document]


# texts like those of development case V01
VLOGA_TEXT = ("prosim za ponudbo za obvezno avtomobilsko zavarovanje (AO) za vozilo Renault Clio, reg. oznaka LJ 11-TAA.\n"
              "- Ana Novak, rojena 3. 2. 1981\n- vozniški izpit B opravljen 20. 5. 1999")
PROMETNO_TEXT = ("A Registrska oznaka LJ 11-TAA\nB Datum prve registracije 10.06.2019\nD.1 Znamka RENAULT\n"
                 "D.3 Komercialna oznaka CLIO\nE Identifikacijska številka (VIN) SIM00000000000001\n"
                 "P.2 Največja moč motorja (kW) 55")
POTRDILO_TEXT = "POTRDILO O ŠKODNEM DOGAJANJU\nPremijski razred 8\nŠtevilo škod iz AO v zadnjih 5 letih 0"


def ao_submission() -> list:
    """Like development case V01: application text, registration document and certificate as text PDFs."""
    return submission(
        doc("d-vloga", "vloga", VLOGA_TEXT),
        doc("d-pd", "prometno_dovoljenje", PROMETNO_TEXT),
        doc("d-pot", "potrdilo_o_skodnem_dogajanju", POTRDILO_TEXT))


class FakeTools:
    def __init__(self, blocks: list, unreachable: bool = False):
        self.blocks, self.unreachable = blocks, unreachable
        self.reads: list[str] = []
        self.writes: list[tuple[str, dict]] = []

    async def read_application(self, application_id: str) -> list:
        if self.unreachable:
            raise Unreachable("mcp-applications: connection refused")
        self.reads.append(application_id)
        return self.blocks

    async def write_extraction(self, application_id: str, data: dict) -> dict:
        self.writes.append((application_id, data))
        return {"version": len(self.writes), "changed": True}


class ScriptedModel:
    """Answers per group from a list (one item per call); an exception in the list is raised. Each call reports 100
    input and 10 output tokens."""

    def __init__(self, answers: dict[str, list] | None = None, default=None):
        self.answers = {name: list(items) for name, items in (answers or {}).items()}
        self.default = default if default is not None else {"missing": [], "confidence": 0.9}
        self.calls: list[tuple[str, list[str]]] = []
        self.groups: dict[str, Group] = {}

    async def extract(self, group: Group, problems: list[str]):
        self.calls.append((group.name, problems))
        self.groups[group.name] = group
        queue = self.answers.get(group.name)
        answer = queue.pop(0) if queue else self.default
        if isinstance(answer, Exception):
            raise answer
        return Answer(answer, input_tokens=100, output_tokens=10)


__all__ = ["APP", "FakeTools", "ModelUnavailable", "POTRDILO_TEXT", "PROMETNO_TEXT", "ScriptedModel", "VLOGA_TEXT",
           "ao_submission", "doc", "image", "submission"]
