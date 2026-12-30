"""Fakes for the graph: the MCP tools with photos like preberi_fotografije returns them, and a scripted model."""
from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "agents" / "common"))
sys.path.insert(0, str(ROOT / "agents" / "assessment"))
sys.path.insert(0, str(ROOT / "mcp-servers"))  # applications.records, the schema the tool accepts

from mcp_types import ImageContent, TextContent  # noqa: E402

from assessment.model import Answer  # noqa: E402
from assessment.photos import Group  # noqa: E402

APP = "8a6e0d1c-3f4b-4c1e-9d55-0d6c4c2f7a10"
VIEWS = ["spredaj", "zadaj", "levo", "desno", "stevec"]
VARIABLES = {"applicationId": APP, "application": {"applicationDate": "2026-11-16"}, "confidence": 0.95}


def document_id(view: str, round_: int = 0) -> str:
    return f"01990000-0000-7000-8000-0000000000{VIEWS.index(view)}{round_}"


def text(value: dict) -> TextContent:
    return TextContent(type="text", text=json.dumps(value, ensure_ascii=False))


def photo(view: str, round_: int = 0, unreadable: bool = False) -> list:
    header = {"documentId": document_id(view, round_), "kind": "fotografija", "round": round_, "view": view}
    if unreadable:
        return [text(header | {"unreadable": True})]
    return [text(header), ImageContent(type="image", data="aW1hZ2U=", mime_type="image/jpeg")]


def submission(*photos: list) -> list:
    """Blocks as preberi_fotografije returns them; without arguments one photo of every view."""
    photos = photos or tuple(photo(view) for view in VIEWS)
    submitted = {json.loads(blocks[0].text)["view"] for blocks in photos}
    return [text({"missingPhotoViews": [v for v in VIEWS if v not in submitted]}), *(b for blocks in photos for b in blocks)]


def seen(photo_: int, shows: str, registration: str | None = None, usable: bool = True) -> dict:
    return {"photo": photo_, "surface": "nothing", "shows": shows, "usable": usable, "registration": registration}


def exterior(*photos: dict, **changes) -> dict:
    """The model's answer for the four outside photos of a sound vehicle with the plate LJ 14-TAD."""
    photos = photos or (seen(1, "spredaj", "LJ 14-TAD"), seen(2, "zadaj", "LJ 14-TAD"), seen(3, "stran"), seen(4, "stran"))
    return {"photos": list(photos), "damages": [], "condition": "dobro", "confidence": 0.9} | changes


def odometer(km: int | None = 42300, usable: bool = True, confidence: float = 0.98) -> dict:
    return {"photos": [{"photo": 1, "usable": usable, "km": km}], "confidence": confidence}


class FakeTools:
    """value: the answer of oceni_vrednost, or a list of answers in which exceptions are raised."""

    def __init__(self, blocks: list | None = None, vehicle: dict | None = None, value=18600):
        self.blocks = submission() if blocks is None else blocks
        self.vehicle = {"registration": "LJ 14-TAD", "km": 42000} if vehicle is None else vehicle
        self.values = value if isinstance(value, list) else [value]
        self.estimates: list[tuple] = []
        self.writes: list[tuple[str, dict]] = []

    async def read_extraction(self, application_id: str) -> dict:
        return {"vehicle": self.vehicle, "missing": [], "confidence": 0.95}

    async def read_photos(self, application_id: str) -> list:
        return self.blocks

    async def estimate_value(self, registration, km, condition, as_of) -> int:
        self.estimates.append((registration, km, condition, as_of.isoformat()))
        answer = self.values.pop(0) if len(self.values) > 1 else self.values[0]
        if isinstance(answer, Exception):
            raise answer
        return answer

    async def write_assessment(self, application_id: str, assessment: dict) -> dict:
        self.writes.append((application_id, assessment))
        return {"version": len(self.writes), "changed": True}


class ScriptedModel:
    """Answers per group from a list (one item per call, the last one repeats); an exception in the list is raised."""

    def __init__(self, zunanjost=None, stevec=None):
        self.answers = {"zunanjost": self._list(zunanjost, exterior()), "stevec": self._list(stevec, odometer())}
        self.calls: list[tuple[str, list[str]]] = []
        self.groups: dict[str, Group] = {}

    @staticmethod
    def _list(answers, default) -> list:
        return [default] if answers is None else list(answers) if isinstance(answers, list) else [answers]

    async def inspect(self, group: Group, problems: list[str]) -> Answer:
        self.calls.append((group.name, problems))
        self.groups[group.name] = group
        queue = self.answers[group.name]
        answer = queue.pop(0) if len(queue) > 1 else queue[0]
        if isinstance(answer, Exception):
            raise answer
        return Answer(answer, input_tokens=100, output_tokens=10)
