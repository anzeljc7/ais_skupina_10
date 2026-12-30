"""The model behind the node izlusci.
"""
from __future__ import annotations

import logging
from typing import Any, Protocol

from agent_common.model import Answer, ModelUnavailable, SchemaModel, create_chat

from intake import prompts
from intake.documents import Group
from intake.schema import Extraction
from intake.settings import Settings

__all__ = ["Answer", "ChatExtractor", "EmptyExtractor", "Extractor", "ModelUnavailable", "create_extractor"]

log = logging.getLogger("agent-intake")


class Extractor(Protocol):
    async def extract(self, group: Group, problems: list[str]) -> Answer:
        """Fills the extraction schema from the documents of one group.

        problems lists what was wrong with the previous answer for this group, empty on the first call.
        """
        ...


class EmptyExtractor:
    """Reads nothing, so every value is null and confidence is 0 (phase 1; tests)."""

    async def extract(self, group: Group, problems: list[str]) -> Answer:
        return Answer(Extraction(missing=[], confidence=0.0).model_dump(mode="json"))


class ChatExtractor(SchemaModel):
    def __init__(self, chat: Any, response_format: str = "json_schema"):
        super().__init__(chat, "extraction", Extraction, response_format, log)

    async def extract(self, group: Group, problems: list[str]) -> Answer:
        return await self.ask(group.name, prompts.messages(group, problems))


def create_extractor(settings: Settings) -> Extractor:
    return ChatExtractor(create_chat(settings), settings.llm_response_format)
