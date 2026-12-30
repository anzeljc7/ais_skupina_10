"""The agent's two tools on mcp-applications, called by code (never chosen by the model).

Every call carries a client-credentials token of the Keycloak client agent-intake; its roles on mcp-applications allow
preberi_vlogo and zapisi_izluscene_podatke only. The applicationId always comes from the Camunda job.
"""
from __future__ import annotations

from typing import Any, Protocol

from agent_common.mcp_client import ClientCredentials, ToolFailed, Unreachable, mcp_applications

__all__ = ["ApplicationTools", "ClientCredentials", "McpApplicationTools", "ToolFailed", "Unreachable"]


class ApplicationTools(Protocol):
    async def read_application(self, application_id: str) -> list[Any]:
        """Content blocks of preberi_vlogo."""
        ...

    async def write_extraction(self, application_id: str, data: dict) -> dict:
        """Structured result of zapisi_izluscene_podatke: {version, changed}."""
        ...


class McpApplicationTools:
    def __init__(self, url: str, credentials: ClientCredentials):
        self._server = mcp_applications(url, credentials)

    async def read_application(self, application_id: str) -> list[Any]:
        return (await self._server.call("preberi_vlogo", {"applicationId": application_id})).content

    async def write_extraction(self, application_id: str, data: dict) -> dict:
        result = await self._server.call("zapisi_izluscene_podatke", {"applicationId": application_id, "data": data})
        return result.structured_content or {}
