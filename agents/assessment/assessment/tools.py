"""The agent's four tools on two MCP servers, called by code (never chosen by the model).

Every call carries a client-credentials token of the Keycloak client agent-assessment, which both servers accept. The
applicationId always comes from the Camunda job.
"""
from __future__ import annotations

from datetime import date
from typing import Any, Protocol

from agent_common.mcp_client import ClientCredentials, McpServer, ToolFailed, Unreachable, mcp_applications

__all__ = ["AssessmentTools", "ClientCredentials", "McpAssessmentTools", "ToolFailed", "Unreachable"]


class AssessmentTools(Protocol):
    async def read_extraction(self, application_id: str) -> dict:
        """Extracted data of the application (preberi_podatke)."""
        ...

    async def read_photos(self, application_id: str) -> list[Any]:
        """Content blocks of preberi_fotografije."""
        ...

    async def estimate_value(self, registration: str, km: int, condition: str, as_of: date) -> int:
        """Value in EUR from the insurer's catalog (oceni_vrednost)."""
        ...

    async def write_assessment(self, application_id: str, assessment: dict) -> dict:
        """Structured result of zapisi_oceno_vozila: {version, changed}."""
        ...


class McpAssessmentTools:
    def __init__(self, applications_url: str, registries_url: str, credentials: ClientCredentials):
        self._applications = mcp_applications(applications_url, credentials)
        # REGISTRY_UNAVAILABLE is not transient here: the graph tries again itself and then ends with an error
        self._registries = McpServer("mcp-registries", registries_url, credentials)

    async def read_extraction(self, application_id: str) -> dict:
        return (await self._applications.call("preberi_podatke", {"applicationId": application_id})).structured_content["data"]

    async def read_photos(self, application_id: str) -> list[Any]:
        return (await self._applications.call("preberi_fotografije", {"applicationId": application_id})).content

    async def estimate_value(self, registration: str, km: int, condition: str, as_of: date) -> int:
        result = await self._registries.call("oceni_vrednost", {
            "registration": registration, "km": km, "condition": condition, "asOf": as_of.isoformat()})
        return result.structured_content["value"]

    async def write_assessment(self, application_id: str, assessment: dict) -> dict:
        result = await self._applications.call("zapisi_oceno_vozila",
                                               {"applicationId": application_id, "assessment": assessment})
        return result.structured_content or {}
