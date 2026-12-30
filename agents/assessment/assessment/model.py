"""The model behind the node oceni; it has to accept images."""
from __future__ import annotations

import logging
from typing import Any, Protocol

from agent_common.model import Answer, ModelUnavailable, SchemaModel, create_chat

from assessment import prompts
from assessment.photos import Group
from assessment.settings import Settings

__all__ = ["Answer", "ChatInspector", "Inspector", "ModelUnavailable", "create_inspector"]

log = logging.getLogger("agent-assessment")


class Inspector(Protocol):
    async def inspect(self, group: Group, problems: list[str]) -> Answer:
        """Fills the schema of the group from its photos; problems lists what was wrong with the previous answer."""
        ...


class ChatInspector:
    def __init__(self, chat: Any, response_format: str = "json_schema"):
        self._models = {name: SchemaModel(chat, schema.__name__.lower(), schema, response_format, log)
                        for name, schema in prompts.SCHEMAS.items()}

    async def inspect(self, group: Group, problems: list[str]) -> Answer:
        return await self._models[group.name].ask(group.name, prompts.messages(group, problems))


def create_inspector(settings: Settings) -> Inspector:
    return ChatInspector(create_chat(settings), settings.llm_response_format)
