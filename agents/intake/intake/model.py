"""The model behind the node izlusci.
"""
from __future__ import annotations

from typing import Any, Protocol

from intake.documents import Group
from intake.schema import Extraction
from intake.settings import Settings


class ModelUnavailable(Exception):
    """The model cannot be reached or refuses the request; the task ends with an error (flag S1)."""


class Extractor(Protocol):
    async def extract(self, group: Group, problems: list[str]) -> Any:
        """Fills the extraction schema from the documents of one group.

        Returns the model's answer as it came (normally a dict); the node preveri validates it. problems lists what
        was wrong with the previous answer for this group, empty on the first call.
        """
        ...


class EmptyExtractor:
    """Phase 1 stand-in: reads nothing, so every value is null and confidence is 0."""

    async def extract(self, group: Group, problems: list[str]) -> Any:
        return Extraction(missing=[], confidence=0.0).model_dump(mode="json")


def create_extractor(settings: Settings) -> Extractor:
    # phase 2: ChatOpenAI(base_url=settings.llm_base_url, model=settings.llm_model, api_key=settings.llm_api_key)
    return EmptyExtractor()
