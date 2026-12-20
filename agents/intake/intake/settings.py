"""Settings from the environment; the defaults fit docker-compose.agents.yml."""
from __future__ import annotations

import os
from dataclasses import dataclass, field

KEYCLOAK = "http://keycloak:8080/realms/ais10/protocol/openid-connect/token"


def _env(name: str, default: str) -> str:
    return os.environ.get(name, default)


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
    # model (OpenAI-compatible API); used from phase 2 on
    llm_base_url: str = field(default_factory=lambda: _env("LLM_BASE_URL", "http://host.docker.internal:11434/v1"))
    llm_model: str = field(default_factory=lambda: _env("LLM_MODEL", "qwen3.5:9b"))
    llm_api_key: str = field(default_factory=lambda: _env("LLM_API_KEY", ""))
    # a job not completed in this time is offered again by Camunda
    job_timeout_ms: int = 10 * 60 * 1000
