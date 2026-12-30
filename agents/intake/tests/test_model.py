"""The chat extractor without a model: what it sends, how it reads the answer, how it fails."""
from __future__ import annotations

import asyncio
import json
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer

import httpx
import openai
import pytest
from conftest import PROMETNO_TEXT
from langchain_core.messages import AIMessage
from langchain_openai import ChatOpenAI

from intake.documents import Document, Group, Image
from intake.model import ChatExtractor, ModelUnavailable, create_extractor
from intake.prompts import SYSTEM
from intake.settings import Settings


class FakeChat:
    """Stands in for ChatOpenAI: records what is bound and sent, answers with a fixed message or raises."""

    def __init__(self, answer: str | Exception, usage: dict | None = None):
        self.answer, self.usage = answer, usage
        self.bound: dict = {}
        self.sent: list = []

    def bind(self, **kwargs):
        self.bound = kwargs
        return self

    async def ainvoke(self, messages):
        self.sent.append(messages)
        if isinstance(self.answer, Exception):
            raise self.answer
        return AIMessage(content=self.answer, usage_metadata=self.usage)


SCAN = Image(data="aW1hZ2U=", media_type="image/jpeg")
PROMETNO = Group("prometno_dovoljenje", [Document("d1", "prometno_dovoljenje", 0, parts=[PROMETNO_TEXT])])
SCANNED = Group("potrdilo", [Document("d2", "potrdilo_o_skodnem_dogajanju", 1, parts=[SCAN])])


def extract(chat: FakeChat, group: Group = PROMETNO, problems: list[str] | None = None, **options):
    return asyncio.run(ChatExtractor(chat, **options).extract(group, problems or []))


def test_sends_the_schema_the_task_and_the_documents():
    chat = FakeChat('{"missing": [], "confidence": 1}')
    extract(chat)
    assert chat.bound["response_format"]["type"] == "json_schema"
    assert "vehicle" in chat.bound["response_format"]["json_schema"]["schema"]["properties"]
    assert '"premiumClass"' in SYSTEM  # the schema is in the prompt too, for APIs that do not enforce it
    (system, user), = chat.sent
    assert system == {"role": "system", "content": SYSTEM}
    texts = [part["text"] for part in user["content"]]
    assert "field E" in texts[0]  # the task for the registration document
    assert texts[1] == "--- document prometno_dovoljenje, round 0 ---" and texts[2] == PROMETNO_TEXT
    assert texts[-1] == "--- end of documents ---"


def test_images_are_sent_as_images():
    chat = FakeChat('{"missing": [], "confidence": 1}')
    extract(chat, SCANNED)
    parts = chat.sent[0][1]["content"]
    assert {"type": "image_url", "image_url": {"url": "data:image/jpeg;base64,aW1hZ2U="}} in parts
    assert "--- document potrdilo_o_skodnem_dogajanju, round 1 ---" in [p.get("text") for p in parts]


def test_a_repeat_tells_the_model_what_was_wrong():
    chat = FakeChat('{"missing": [], "confidence": 1}')
    extract(chat, problems=["vehicle.powerKw: Input should be greater than 0"])
    last = chat.sent[0][1]["content"][-1]["text"]
    assert "- vehicle.powerKw: Input should be greater than 0" in last


@pytest.mark.parametrize("content", [
    '{"missing": [], "confidence": 0.9}',
    '```json\n{"missing": [], "confidence": 0.9}\n```',
    '<think>VIN je v polju E.</think>\n{"missing": [], "confidence": 0.9}'])
def test_answer_is_read_as_json(content):
    assert extract(FakeChat(content)).data == {"missing": [], "confidence": 0.9}


def test_answer_that_is_not_json_is_passed_on_for_preveri_to_refuse():
    assert extract(FakeChat("Vozilo je Renault Clio.")).data == "Vozilo je Renault Clio."


def test_tokens_are_reported():
    answer = extract(FakeChat("{}", usage={"input_tokens": 812, "output_tokens": 64, "total_tokens": 876}))
    assert (answer.input_tokens, answer.output_tokens) == (812, 64)


def test_without_response_format_nothing_is_bound():
    chat = FakeChat("{}")
    extract(chat, response_format="none")
    assert chat.bound == {}


REQUEST = httpx.Request("POST", "https://openrouter.ai/api/v1/chat/completions")


@pytest.mark.parametrize("error", [
    openai.APIConnectionError(request=REQUEST),
    openai.APITimeoutError(request=REQUEST),
    openai.NotFoundError("model not found", response=httpx.Response(404, request=REQUEST), body=None),
    openai.InternalServerError("overloaded", response=httpx.Response(500, request=REQUEST), body=None)])
def test_api_errors_mean_the_model_is_unavailable(error):
    with pytest.raises(ModelUnavailable):
        extract(FakeChat(error))


def test_settings_reach_the_client(monkeypatch):
    monkeypatch.setenv("LLM_BASE_URL", "http://gateway.test/v1")
    monkeypatch.setenv("LLM_MODEL", "some-model")
    monkeypatch.setenv("LLM_API_KEY", "key-123")
    monkeypatch.setenv("LLM_REASONING_EFFORT", "none")
    extractor = create_extractor(Settings())
    chat = extractor._chat.bound
    assert isinstance(chat, ChatOpenAI)
    assert (chat.openai_api_base, chat.model_name, chat.openai_api_key.get_secret_value()) == (
        "http://gateway.test/v1", "some-model", "key-123")
    assert chat.temperature == 0 and chat.reasoning_effort == "none"


def test_only_the_key_is_needed_and_the_defaults_are_openrouter(monkeypatch):
    for name in ("LLM_BASE_URL", "LLM_MODEL", "LLM_EXTRA_BODY"):
        monkeypatch.delenv(name, raising=False)
    monkeypatch.setenv("LLM_API_KEY", "key-123")
    chat = create_extractor(Settings())._chat.bound
    assert (chat.openai_api_base, chat.model_name) == ("https://openrouter.ai/api/v1", "qwen/qwen3.5-9b")
    assert chat.extra_body == {"provider": {"require_parameters": True, "data_collection": "deny"}}


def test_missing_key_is_refused_at_start(monkeypatch):
    monkeypatch.setenv("LLM_API_KEY", "")
    with pytest.raises(ValueError, match="LLM_API_KEY"):
        create_extractor(Settings())


def test_empty_extra_body_adds_nothing(monkeypatch):
    monkeypatch.setenv("LLM_EXTRA_BODY", "")
    assert Settings().llm_extra_body is None


def test_strict_schema_requires_every_property_and_has_no_limits():
    chat = FakeChat("{}")
    extract(chat)
    sent = chat.bound["response_format"]["json_schema"]
    assert sent["strict"] is True
    for part in [sent["schema"], *sent["schema"]["$defs"].values()]:
        assert part["required"] == list(part["properties"]) and part["additionalProperties"] is False
    assert not any(f'"{key}"' in json.dumps(sent) for key in ("minimum", "maximum", "exclusiveMinimum", "minLength", "default"))


@pytest.mark.parametrize(("value", "message"), [("{provider", "not valid JSON"), ("[1]", "must be a JSON object")])
def test_wrong_extra_body_is_refused_at_start(monkeypatch, value, message):
    monkeypatch.setenv("LLM_EXTRA_BODY", value)
    with pytest.raises(ValueError, match=message):
        Settings()


# --- the real client against a local server that answers like OpenRouter ---

@pytest.fixture
def api(monkeypatch):
    """(requests, reply): received requests as (path, authorization, body); reply["body"] is what the server answers."""
    requests, reply = [], {}

    class Handler(BaseHTTPRequestHandler):
        def do_POST(self):
            body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
            requests.append((self.path, self.headers["Authorization"], body))
            data = json.dumps(reply["body"]).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)

        def log_message(self, *_):
            pass

    server = HTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    monkeypatch.setenv("LLM_BASE_URL", f"http://127.0.0.1:{server.server_port}/api/v1")
    monkeypatch.setenv("LLM_MODEL", "qwen/qwen3.5-9b")
    monkeypatch.setenv("LLM_API_KEY", "key-123")
    yield requests, reply
    server.shutdown()
    server.server_close()


def completion(content: str, finish_reason: str = "stop") -> dict:
    return {"id": "gen-1", "object": "chat.completion", "created": 1, "model": "qwen/qwen3.5-9b-served", "provider": "Test",
            "choices": [{"index": 0, "finish_reason": finish_reason, "message": {"role": "assistant", "content": content}}],
            "usage": {"prompt_tokens": 900, "completion_tokens": 50, "total_tokens": 950}}


def call_api():
    return asyncio.run(create_extractor(Settings()).extract(PROMETNO, []))


def test_request_and_answer_through_the_real_client(api, monkeypatch, caplog):
    requests, reply = api
    caplog.set_level("INFO", logger="agent-intake")
    routing = {"provider": {"require_parameters": True, "data_collection": "deny"}}
    monkeypatch.setenv("LLM_EXTRA_BODY", json.dumps(routing))
    reply["body"] = completion('{"missing": [], "confidence": 0.9}')
    answer = call_api()
    (path, authorization, body), = requests
    assert (path, authorization) == ("/api/v1/chat/completions", "Bearer key-123")
    assert body["model"] == "qwen/qwen3.5-9b" and body["temperature"] == 0
    assert body["provider"] == routing["provider"]
    assert body["response_format"]["json_schema"]["strict"] is True
    assert (answer.data, answer.input_tokens, answer.output_tokens) == ({"missing": [], "confidence": 0.9}, 900, 50)
    assert "qwen/qwen3.5-9b-served (Test)" in caplog.text  # with the provider OpenRouter chose


def test_empty_temperature_is_not_sent(api, monkeypatch):
    requests, reply = api
    monkeypatch.setenv("LLM_TEMPERATURE", "")
    reply["body"] = completion("{}")
    call_api()
    assert "temperature" not in requests[0][2]


@pytest.mark.parametrize("body", [
    {"error": {"code": 502, "message": "Provider returned error"}},
    {"id": "gen-1", "object": "chat.completion", "created": 1, "model": "m", "choices": None},
    completion('{"missing": [', finish_reason="length")])
def test_a_200_response_without_a_usable_answer_means_the_model_is_unavailable(api, body):
    api[1]["body"] = body
    with pytest.raises(ModelUnavailable):
        call_api()


def test_unknown_response_format_is_refused():
    with pytest.raises(ValueError):
        ChatExtractor(FakeChat("{}"), response_format="xml")
