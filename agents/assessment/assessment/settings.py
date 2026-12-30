"""Settings of the assessment agent; the ones all agents share are in agent_common.settings."""
from __future__ import annotations

from dataclasses import dataclass, field

from agent_common.settings import AgentSettings, env


@dataclass(frozen=True)
class Settings(AgentSettings):
    mcp_registries_url: str = field(default_factory=lambda: env("MCP_REGISTRIES_URL", "http://mcp-registries:8080/mcp"))
    # the agent's own client; its roles allow preberi_podatke, preberi_fotografije and zapisi_oceno_vozila on
    # mcp-applications and oceni_vrednost on mcp-registries
    agent_client_id: str = "agent-assessment"
    agent_client_secret: str = field(
        default_factory=lambda: env("AGENT_ASSESSMENT_CLIENT_SECRET", "agent-assessment-dev-secret"))
