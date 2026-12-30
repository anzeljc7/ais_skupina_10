"""A chat model behind OpenRouter's OpenAI-compatible API that fills a schema.

The JSON schema is in the prompt and, when the API supports it, also sent as response_format. The agent validates the
answer anyway, because not every API enforces the schema.
"""
from __future__ import annotations

import json
import logging
import re
import time
from dataclasses import dataclass
from typing import Any

import openai
from langchain_core.outputs import ChatResult
from langchain_openai import ChatOpenAI
from pydantic import BaseModel

from agent_common.settings import AgentSettings


class ModelUnavailable(Exception):
    """The model cannot be reached or refuses the request; the task ends with an error (flag S1)."""


@dataclass(frozen=True)
class Answer:
    """The model's answer as it came (normally a dict, a str if it was not JSON); the agent validates it."""
    data: Any
    input_tokens: int = 0
    output_tokens: int = 0


class SchemaModel:
    """Asks the model for one JSON object of the given schema."""

    def __init__(self, chat: Any, name: str, schema: type[BaseModel], response_format: str, log: logging.Logger):
        self._chat = chat
        if response_format != "none":
            self._chat = chat.bind(response_format=_response_format(response_format, name, schema))
        self._log = log

    async def ask(self, label: str, messages: list[dict]) -> Answer:
        """label names the call in the log."""
        started = time.monotonic()
        try:
            message = await self._chat.ainvoke(messages)
        except (openai.OpenAIError, ValueError, KeyError, TypeError) as e:
            # not only HTTP errors: OpenRouter can report a provider's error in a 200 response without an answer,
            # which the client raises as one of the built-in exceptions
            self._log.warning("model call for %s failed: %s", label, e)
            raise ModelUnavailable(str(e)) from e
        usage = message.usage_metadata or {}
        answer = Answer(_parse(message.content), usage.get("input_tokens", 0), usage.get("output_tokens", 0))
        # the model and the provider that answered, as the API reports them; needed to reproduce the evaluation (C2) and
        # to find a provider that serves the model badly
        self._log.info("model call %s: %s (%s), %.1f s, %d input and %d output tokens", label,
                       message.response_metadata.get("model_name", "unknown model"),
                       message.response_metadata.get("provider", "unknown provider"), time.monotonic() - started,
                       answer.input_tokens, answer.output_tokens)
        return answer


class OpenRouterChat(ChatOpenAI):
    """Keeps the name of the provider, which OpenRouter adds to the answer and ChatOpenAI drops."""

    def _create_chat_result(self, response: Any, generation_info: dict | None = None) -> ChatResult:
        result = super()._create_chat_result(response, generation_info)
        body = response if isinstance(response, dict) else response.model_extra or {}
        if provider := body.get("provider"):
            for generation in result.generations:
                generation.message.response_metadata["provider"] = provider
        return result


def create_chat(settings: AgentSettings) -> ChatOpenAI:
    if not settings.llm_api_key:
        raise ValueError("LLM_API_KEY is not set: put the OpenRouter key in .env")
    return OpenRouterChat(base_url=settings.llm_base_url, model=settings.llm_model,
                          api_key=settings.llm_api_key,
                          temperature=settings.llm_temperature, timeout=settings.llm_timeout_s,
                          max_retries=1,  # repetitions of invalid answers are the graph's, not the client's
                          reasoning_effort=settings.llm_reasoning_effort or None,
                          extra_body=settings.llm_extra_body)


def _response_format(kind: str, name: str, schema: type[BaseModel]) -> dict:
    if kind == "json_object":
        return {"type": "json_object"}
    if kind == "json_schema":
        return {"type": "json_schema", "json_schema": {"name": name, "strict": True,
                                                       "schema": _strict(schema.model_json_schema())}}
    raise ValueError(f"LLM_RESPONSE_FORMAT must be json_schema, json_object or none, not {kind!r}")


# limits that strict mode does not accept everywhere; they stay in the prompt and the agent checks them
_LIMITS = {"default", "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "minLength", "maxLength"}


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
    the agent refuses and asks again."""
    if isinstance(content, list):  # content blocks
        content = "".join(block.get("text", "") if isinstance(block, dict) else str(block) for block in content)
    text = _THINKING.sub("", str(content)).strip()
    if fenced := _FENCE.match(text):
        text = fenced.group(1)
    try:
        return json.loads(text)
    except json.JSONDecodeError:
        return text
