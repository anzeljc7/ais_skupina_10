"""Photos as preberi_fotografije returns them, sorted into the two groups the model reads in one call each.

A view sent again in a later round does not replace the earlier photo: damage visible on the first one must not
disappear because the customer sent another.
"""
from __future__ import annotations

from dataclasses import dataclass
from typing import Any

from agent_common import content
from agent_common.content import Document, Image

EXTERIOR, ODOMETER = "zunanjost", "stevec"
VIEWS_OF_GROUP = {EXTERIOR: ["spredaj", "zadaj", "levo", "desno"], ODOMETER: ["stevec"]}
VIEWS = [view for views in VIEWS_OF_GROUP.values() for view in views]


@dataclass(frozen=True)
class Photo:
    number: int  # how the model names it, from 1 in each group
    document: Document

    @property
    def view(self) -> str:
        return self.document.view


@dataclass(frozen=True)
class Group:
    name: str
    photos: list[Photo]


@dataclass(frozen=True)
class Photos:
    missing_views: list[str]  # never submitted
    groups: dict[str, Group]  # readable photos; a group without one is left out


def parse(blocks: list[Any]) -> Photos:
    """Blocks are the MCP content blocks of preberi_fotografije."""
    _, documents = content.parse(blocks, "preberi_fotografije")
    readable = [d for d in documents if not d.unreadable and any(isinstance(part, Image) for part in d.parts)]
    groups = {}
    for name, views in VIEWS_OF_GROUP.items():
        chosen = sorted((d for d in readable if d.view in views), key=lambda d: (views.index(d.view), d.round))
        if chosen:
            groups[name] = Group(name, [Photo(number, d) for number, d in enumerate(chosen, start=1)])
    submitted = {d.view for d in documents}
    return Photos(missing_views=[view for view in VIEWS if view not in submitted], groups=groups)
