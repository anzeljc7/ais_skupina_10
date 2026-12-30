"""Settings of the intake agent; the ones all agents share are in agent_common.settings."""
from __future__ import annotations

from dataclasses import dataclass, field

from agent_common.settings import AgentSettings, env


@dataclass(frozen=True)
class Settings(AgentSettings):
    # mcp-applications: the agent's own client, whose roles allow preberi_vlogo and zapisi_izluscene_podatke only
    agent_client_id: str = "agent-intake"
    agent_client_secret: str = field(default_factory=lambda: env("AGENT_INTAKE_CLIENT_SECRET", "agent-intake-dev-secret"))
