"""Content blocks of the reading tools (documents, photos) and the parts of a message for the model.

The tools of mcp-applications answer with a JSON summary, then for each document a JSON header (documentId, kind, round,
for photos also view, unreadable) followed by its text or images.
"""
from __future__ import annotations

import json
from dataclasses import dataclass, field
from typing import Any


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
    view: str | None = None  # photos only

    @property
    def text(self) -> str:
        return "\n".join(part for part in self.parts if isinstance(part, str))


class UnexpectedContent(ValueError):
    """The tool answered in a form this agent does not know."""


def parse(blocks: list[Any], tool: str) -> tuple[dict, list[Document]]:
    """(summary, documents) from the MCP content blocks (TextContent and ImageContent) of a reading tool."""
    if not blocks or blocks[0].type != "text":
        raise UnexpectedContent(f"{tool} did not start with its summary")
    documents: list[Document] = []
    for block in blocks[1:]:
        if block.type == "text" and (header := _header(block.text)) is not None:
            documents.append(Document(id=str(header["documentId"]), kind=header["kind"], round=int(header["round"]),
                                      unreadable=bool(header.get("unreadable", False)), view=header.get("view")))
        elif not documents:
            raise UnexpectedContent("document content before the first document header")
        elif block.type == "text":
            documents[-1].parts.append(block.text)
        elif block.type == "image":
            documents[-1].parts.append(Image(data=block.data, media_type=block.mime_type))
    return json.loads(blocks[0].text), documents


def _header(text: str) -> dict | None:
    if not text.startswith("{"):
        return None
    try:
        value = json.loads(text)
    except json.JSONDecodeError:
        return None
    return value if isinstance(value, dict) and {"documentId", "kind", "round"} <= value.keys() else None


# --- message for the model ------------------------------------------------------------------------------------

def text_part(text: str) -> dict:
    return {"type": "text", "text": text}


def image_part(image: Image) -> dict:
    return {"type": "image_url", "image_url": {"url": f"data:{image.media_type};base64,{image.data}"}}


def parts_of(document: Document) -> list[dict]:
    return [image_part(part) if isinstance(part, Image) else text_part(part) for part in document.parts]


def messages(system: str, content: list[dict], problems: list[str]) -> list[dict]:
    """System message and one user message; problems of the previous answer are added at its end."""
    if problems:
        content = content + [text_part("Your previous answer was invalid:\n" + "\n".join(f"- {p}" for p in problems)
                                       + "\nAnswer again with the whole schema.")]
    return [{"role": "system", "content": system}, {"role": "user", "content": content}]
