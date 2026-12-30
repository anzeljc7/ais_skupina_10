"""What the model gets and how its answers are requested. The client itself is tested with the intake agent."""
from __future__ import annotations

import asyncio
import json

import pytest
from conftest import photo, submission
from langchain_core.messages import AIMessage

from assessment import photos
from assessment.model import ChatInspector, ModelUnavailable, create_inspector
from assessment.settings import Settings


class FakeChat:
    """Stands in for ChatOpenAI; every bind gives a new client, as the real one does."""

    def __init__(self, sent: list, bound: dict | None = None):
        self.sent, self.bound = sent, bound

    def bind(self, **kwargs):
        return FakeChat(self.sent, kwargs)

    async def ainvoke(self, messages):
        self.sent.append((self.bound, messages))
        return AIMessage(content='{"photos": [], "confidence": 1}')


def inspect(name: str, problems: list[str] | None = None, response_format: str = "json_schema") -> tuple[dict | None, str, list]:
    """(what was bound, system message, parts of the user message)"""
    sent: list = []
    group = photos.parse(submission(photo("zadaj"), photo("spredaj"), photo("spredaj", 1), photo("stevec"))).groups[name]
    asyncio.run(ChatInspector(FakeChat(sent), response_format).inspect(group, problems or []))
    ((bound, (system, user)),) = sent
    return bound, system["content"], user["content"]


@pytest.mark.parametrize(("name", "schema", "field"), [("zunanjost", "exterior", "condition"), ("stevec", "odometer", "photos")])
def test_every_group_has_its_own_schema(name, schema, field):
    bound, system, _ = inspect(name)
    sent = bound["response_format"]["json_schema"]
    assert sent["name"] == schema and sent["strict"] is True and field in sent["schema"]["properties"]
    assert f'"{field}"' in system  # the schema is in the prompt too, for APIs that do not enforce it
    for part in [sent["schema"], *sent["schema"]["$defs"].values()]:
        if "properties" in part:
            assert part["required"] == list(part["properties"]) and part["additionalProperties"] is False
    assert not any(f'"{limit}"' in json.dumps(sent) for limit in ("minimum", "maximum", "minLength", "maxLength", "default"))


def test_every_photo_is_described_before_the_model_decides():
    """Without the description the model overlooks clearly more damage."""
    bound, _, parts = inspect("zunanjost")
    fields = list(bound["response_format"]["json_schema"]["schema"]["$defs"]["ExteriorPhoto"]["properties"])
    assert fields.index("surface") < fields.index("usable") and "photos.surface" in parts[0]["text"]


def test_photos_are_numbered_in_a_fixed_order_and_sent_as_images():
    _, _, parts = inspect("zunanjost")
    assert [p["text"] for p in parts[1:] if p["type"] == "text"] == [
        "--- photo 1, submitted as spredaj ---", "--- photo 2, submitted as spredaj ---", "--- photo 3, submitted as zadaj ---",
        "--- end of photos ---"]
    images = [p for p in parts if p["type"] == "image_url"]
    assert len(images) == 3 and images[0]["image_url"]["url"] == "data:image/jpeg;base64,aW1hZ2U="


def test_a_repeat_tells_the_model_what_was_wrong():
    _, _, parts = inspect("stevec", ["photos.0.km: Input should be less than or equal to 5000000"])
    assert "- photos.0.km: Input should be less" in parts[-1]["text"]


def test_settings_have_the_agents_own_client(monkeypatch):
    monkeypatch.setenv("LLM_API_KEY", "key-123")
    settings = Settings()
    assert (settings.agent_client_id, settings.mcp_registries_url) == ("agent-assessment", "http://mcp-registries:8080/mcp")
    create_inspector(settings)


def test_missing_key_is_refused_at_start(monkeypatch):
    monkeypatch.setenv("LLM_API_KEY", "")
    with pytest.raises(ValueError, match="LLM_API_KEY"):
        create_inspector(Settings())


def test_failure_of_the_api_means_the_model_is_unavailable():
    class Broken(FakeChat):
        def bind(self, **_):
            return self

        async def ainvoke(self, _):
            raise ValueError("Provider returned error")

    group = photos.parse(submission()).groups["stevec"]
    with pytest.raises(ModelUnavailable):
        asyncio.run(ChatInspector(Broken([])).inspect(group, []))
