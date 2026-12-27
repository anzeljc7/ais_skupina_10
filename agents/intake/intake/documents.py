"""Documents as preberi_vlogo returns them, sorted into the groups the model reads one call each.

preberi_vlogo answers with content blocks: first a JSON summary of the photo views, then for each document a JSON header
(documentId, kind, round, unreadable) followed by its text or page images. Photos themselves are not included.
"""
from __future__ import annotations

import json
from dataclasses import dataclass, field
from typing import Any

# document kind in Applications -> group the model reads in one call
GROUP_OF_KIND = {
    "vloga": "vloga",
    "sporocilo": "vloga",
    "priloga": "vloga",
    "prometno_dovoljenje": "prometno_dovoljenje",
    "potrdilo_o_skodnem_dogajanju": "potrdilo",
}
GROUPS = ["vloga", "prometno_dovoljenje", "potrdilo"]
# groups in which a later round replaces an earlier one (a document sent again); messages add up instead
REPLACED_BY_LATER_ROUND = {"prometno_dovoljenje", "potrdilo"}


@dataclass(frozen=True)
class Image:
    data: str  # base64, as the tool returns it
    media_type: str


@dataclass
class Document:
    id: str
    kind: str
    round: int
    unreadable: bool = False
    parts: list[str | Image] = field(default_factory=list)

    @property
    def text(self) -> str:
        return "\n".join(part for part in self.parts if isinstance(part, str))


@dataclass
class Submission:
    photo_views: list[str]
    missing_photo_views: list[str]
    documents: list[Document]


@dataclass
class Group:
    """Documents the model reads in one call: the application with messages, the registration document or the
    claims certificate."""
    name: str
    documents: list[Document]


class UnexpectedContent(ValueError):
    """preberi_vlogo answered in a form this agent does not know."""


def _header(text: str) -> dict | None:
    if not text.startswith("{"):
        return None
    try:
        value = json.loads(text)
    except json.JSONDecodeError:
        return None
    return value if isinstance(value, dict) and {"documentId", "kind", "round"} <= value.keys() else None


def parse(blocks: list[Any]) -> Submission:
    """Blocks are the MCP content blocks (TextContent and ImageContent) of preberi_vlogo."""
    if not blocks or blocks[0].type != "text":
        raise UnexpectedContent("preberi_vlogo did not start with the summary of photo views")
    summary = json.loads(blocks[0].text)
    documents: list[Document] = []
    for block in blocks[1:]:
        if block.type == "text" and (header := _header(block.text)) is not None:
            documents.append(Document(id=str(header["documentId"]), kind=header["kind"], round=int(header["round"]),
                                      unreadable=bool(header.get("unreadable", False))))
        elif not documents:
            raise UnexpectedContent("document content before the first document header")
        elif block.type == "text":
            documents[-1].parts.append(block.text)
        elif block.type == "image":
            documents[-1].parts.append(Image(data=block.data, media_type=block.mime_type))
    return Submission(photo_views=list(summary.get("photoViews", [])),
                      missing_photo_views=list(summary.get("missingPhotoViews", [])), documents=documents)


def group(submission: Submission) -> dict[str, Group]:
    """Readable documents by group; a group without a readable document is left out."""
    groups: dict[str, Group] = {}
    for name in GROUPS:
        documents = [d for d in submission.documents
                     if GROUP_OF_KIND.get(d.kind) == name and not d.unreadable and d.parts]
        if documents and name in REPLACED_BY_LATER_ROUND:
            latest = max(d.round for d in documents)
            documents = [d for d in documents if d.round == latest]
        if documents:
            groups[name] = Group(name=name, documents=sorted(documents, key=lambda d: d.round))
    return groups


def submitted(submission: Submission, group_name: str) -> bool:
    """The customer submitted a document of the group, readable or not."""
    return any(GROUP_OF_KIND.get(d.kind) == group_name for d in submission.documents)
