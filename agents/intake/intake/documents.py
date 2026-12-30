"""Documents as preberi_vlogo returns them, sorted into the groups the model reads one call each.

preberi_vlogo answers with content blocks: first a JSON summary of the photo views, then for each document a JSON header
(documentId, kind, round, unreadable) followed by its text or page images. Photos themselves are not included.
"""
from __future__ import annotations

from dataclasses import dataclass
from typing import Any

from agent_common import content
from agent_common.content import Document, Image, UnexpectedContent

__all__ = ["Document", "GROUPS", "Group", "Image", "Submission", "UnexpectedContent", "group", "parse", "submitted"]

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


def parse(blocks: list[Any]) -> Submission:
    """Blocks are the MCP content blocks (TextContent and ImageContent) of preberi_vlogo."""
    summary, documents = content.parse(blocks, "preberi_vlogo")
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
