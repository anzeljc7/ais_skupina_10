"""The model behind the node izlusci.
"""
from __future__ import annotations

import json
import logging
import re
import time
from dataclasses import dataclass
from typing import Any, Protocol

import openai
from langchain_openai import ChatOpenAI

from intake import prompts
from intake.documents import Group
from intake.schema import Extraction
from intake.settings import Settings

log = logging.getLogger("agent-intake")


class ModelUnavailable(Exception):
    """The model cannot be reached or refuses the request; the task ends with an error (flag S1)."""


@dataclass(frozen=True)
class Answer:
    """The model's answer as it came (normally a dict, a str if it was not JSON); preveri validates it."""
    data: Any
    input_tokens: int = 0
    output_tokens: int = 0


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


class ChatExtractor:
    """A chat model behind OpenRouter's OpenAI-compatible API.

    The JSON schema is in the prompt and, when the API supports it, also sent as response_format. The answer is
    validated by preveri anyway, because not every API enforces the schema.
    """

    def __init__(self, chat: Any, response_format: str = "json_schema"):
        self._chat = chat.bind(response_format=_response_format(response_format)) if response_format != "none" else chat

    async def extract(self, group: Group, problems: list[str]) -> Answer:
        started = time.monotonic()
        try:
            message = await self._chat.ainvoke(prompts.messages(group, problems))
        except (openai.OpenAIError, ValueError, KeyError, TypeError) as e:
            # not only HTTP errors: OpenRouter can report a provider's error in a 200 response without an answer,
            # which the client raises as one of the built-in exceptions
            log.warning("model call for %s failed: %s", group.name, e)
            raise ModelUnavailable(str(e)) from e
        usage = message.usage_metadata or {}
        answer = Answer(_parse(message.content), usage.get("input_tokens", 0), usage.get("output_tokens", 0))
        # the model that answered, as the API reports it; needed to reproduce the evaluation (C2)
        log.info("model call %s: %s, %.1f s, %d input and %d output tokens", group.name,
                 message.response_metadata.get("model_name", "unknown model"), time.monotonic() - started,
                 answer.input_tokens, answer.output_tokens)
        return answer


def create_extractor(settings: Settings) -> Extractor:
    if not settings.llm_api_key:
        raise ValueError("LLM_API_KEY is not set: put the OpenRouter key in .env")
    chat = ChatOpenAI(base_url=settings.llm_base_url, model=settings.llm_model,
                      api_key=settings.llm_api_key,
                      temperature=settings.llm_temperature, timeout=settings.llm_timeout_s,
                      max_retries=1,  # repetitions of invalid answers are the graph's, not the client's
                      reasoning_effort=settings.llm_reasoning_effort or None,
                      extra_body=settings.llm_extra_body)
    return ChatExtractor(chat, settings.llm_response_format)


def _response_format(kind: str) -> dict:
    if kind == "json_object":
        return {"type": "json_object"}
    if kind == "json_schema":
        return {"type": "json_schema", "json_schema": {"name": "extraction", "strict": True,
                                                       "schema": _strict(Extraction.model_json_schema())}}
    raise ValueError(f"LLM_RESPONSE_FORMAT must be json_schema, json_object or none, not {kind!r}")


# limits that strict mode does not accept everywhere; they stay in the prompt and preveri checks them
_LIMITS = {"default", "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "minLength"}


def _strict(schema: Any) -> Any:
    """The schema in the form strict mode needs: every property is required (it may still be null)."""
    if isinstance(schema, list):
        return [_strict(item) for item in schema]
    if not isinstance(schema, dict):
        return schema
    result = {key: _strict(value) for key, value in schema.items() if key not in _LIMITS}
    if "properties" in result:
        result["required"] = list(result["properties"])
        result["additionalProperties"] = False
    return result


_THINKING = re.compile(r"<think>.*?</think>", re.DOTALL)
_FENCE = re.compile(r"^```(?:json)?\s*(.*?)\s*```$", re.DOTALL)


def _parse(content: Any) -> Any:
    """JSON from the answer text; reasoning and a code fence around it are removed. Not JSON: the text itself, which
    preveri refuses and asks again."""
    if isinstance(content, list):  # content blocks
        content = "".join(block.get("text", "") if isinstance(block, dict) else str(block) for block in content)
    text = _THINKING.sub("", str(content)).strip()
    if fenced := _FENCE.match(text):
        text = fenced.group(1)
    try:
        return json.loads(text)
    except json.JSONDecodeError:
        return text
