"""Settings from the environment; the defaults fit docker-compose.agents.yml."""
from __future__ import annotations

import json
import os
from dataclasses import dataclass, field

KEYCLOAK = "http://keycloak:8080/realms/ais10/protocol/openid-connect/token"
# OpenRouter: only providers that support every parameter we send and do not collect data
PROVIDER_ROUTING = '{"provider": {"require_parameters": true, "data_collection": "deny"}}'


def _env(name: str, default: str) -> str:
    return os.environ.get(name, default)


def _temperature() -> float | None:
    value = _env("LLM_TEMPERATURE", "0").strip()
    return float(value) if value else None


def _extra_body() -> dict | None:
    value = _env("LLM_EXTRA_BODY", PROVIDER_ROUTING).strip()
    if not value:
        return None
    try:
        body = json.loads(value)
    except json.JSONDecodeError as e:
        raise ValueError(f"LLM_EXTRA_BODY is not valid JSON: {e}") from e
    if not isinstance(body, dict):
        raise ValueError("LLM_EXTRA_BODY must be a JSON object")
    return body


@dataclass(frozen=True)
class Settings:
    camunda_url: str = field(default_factory=lambda: _env("CAMUNDA_URL", "http://camunda:8080").rstrip("/"))
    token_url: str = field(default_factory=lambda: _env("TOKEN_URL", KEYCLOAK))
    # Camunda: activate and complete jobs (agent-intake has audience mcp-applications only)
    camunda_client_id: str = "camunda-automation"
    camunda_client_secret: str = field(
        default_factory=lambda: _env("CAMUNDA_AUTOMATION_CLIENT_SECRET", "automation-dev-secret"))
    # mcp-applications: the agent's own client, whose roles allow preberi_vlogo and zapisi_izluscene_podatke only
    mcp_applications_url: str = field(default_factory=lambda: _env("MCP_APPLICATIONS_URL", "http://mcp-applications:8080/mcp"))
    agent_client_id: str = "agent-intake"
    agent_client_secret: str = field(default_factory=lambda: _env("AGENT_INTAKE_CLIENT_SECRET", "agent-intake-dev-secret"))
    # model: OpenRouter (OpenAI-compatible API)
    llm_base_url: str = field(default_factory=lambda: _env("LLM_BASE_URL", "https://openrouter.ai/api/v1"))
    llm_model: str = field(default_factory=lambda: _env("LLM_MODEL", "qwen/qwen3.5-9b"))
    llm_api_key: str = field(default_factory=lambda: _env("LLM_API_KEY", ""))
    # json_schema, or json_object / none for a model that does not support structured output
    llm_response_format: str = field(default_factory=lambda: _env("LLM_RESPONSE_FORMAT", "json_schema"))
    # e.g. none to switch off thinking of qwen3.5; empty: the model's default
    llm_reasoning_effort: str = field(default_factory=lambda: _env("LLM_REASONING_EFFORT", ""))
    # empty: not sent, for models that refuse it (e.g. newer Claude models)
    llm_temperature: float | None = field(default_factory=_temperature)
    # JSON object added to every request; empty: nothing is added
    llm_extra_body: dict | None = field(default_factory=_extra_body)
    llm_timeout_s: float = field(default_factory=lambda: float(_env("LLM_TIMEOUT_S", "300")))
    # a job not completed in this time is offered again by Camunda
    job_timeout_ms: int = 10 * 60 * 1000
