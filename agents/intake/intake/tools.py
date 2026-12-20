"""The agent's two tools on mcp-applications, called by code (never chosen by the model).

Every call carries a client-credentials token of the Keycloak client agent-intake; its roles on mcp-applications allow
preberi_vlogo and zapisi_izluscene_podatke only. The applicationId always comes from the Camunda job.
"""
from __future__ import annotations

import time
from typing import Any, Protocol

import httpx2
from mcp import Client
from mcp.client.streamable_http import streamable_http_client

# tool errors that pass with time; the job is left to time out and Camunda offers it again
TRANSIENT_CODES = ("APPLICATIONS_UNAVAILABLE",)


class Unreachable(Exception):
    """Keycloak, mcp-applications or Applications cannot be reached; try again later."""


class ToolFailed(Exception):
    """The tool refused the call with an error code (e.g. APPLICATION_NOT_FOUND, INVALID_DATA, FORBIDDEN)."""


class ApplicationTools(Protocol):
    async def read_application(self, application_id: str) -> list[Any]:
        """Content blocks of preberi_vlogo."""
        ...

    async def write_extraction(self, application_id: str, data: dict) -> dict:
        """Structured result of zapisi_izluscene_podatke: {version, changed}."""
        ...


class ClientCredentials:
    """Access token of a confidential Keycloak client, renewed shortly before it expires."""

    def __init__(self, token_url: str, client_id: str, client_secret: str):
        self._token_url, self._client_id, self._secret = token_url, client_id, client_secret
        self._value, self._expires = "", 0.0

    async def token(self) -> str:
        if time.time() > self._expires - 30:
            try:
                async with httpx2.AsyncClient(timeout=10) as http:
                    response = await http.post(self._token_url, data={
                        "grant_type": "client_credentials", "client_id": self._client_id, "client_secret": self._secret})
            except httpx2.TransportError as e:
                raise Unreachable(f"Keycloak: {e}") from e
            response.raise_for_status()
            body = response.json()
            self._value, self._expires = body["access_token"], time.time() + body.get("expires_in", 60)
        return self._value


class McpApplicationTools:
    def __init__(self, url: str, credentials: ClientCredentials, timeout: float = 120):
        self._url, self._credentials, self._timeout = url, credentials, timeout

    async def read_application(self, application_id: str) -> list[Any]:
        return (await self._call("preberi_vlogo", {"applicationId": application_id})).content

    async def write_extraction(self, application_id: str, data: dict) -> dict:
        result = await self._call("zapisi_izluscene_podatke", {"applicationId": application_id, "data": data})
        return result.structured_content or {}

    async def _call(self, tool: str, arguments: dict) -> Any:
        token = await self._credentials.token()
        try:
            async with httpx2.AsyncClient(headers={"Authorization": f"Bearer {token}"}, timeout=self._timeout) as http:
                async with Client(streamable_http_client(self._url, http_client=http)) as client:
                    result = await client.call_tool(tool, arguments)
        except (httpx2.TransportError, OSError) as e:
            raise Unreachable(f"mcp-applications: {e}") from e
        except ExceptionGroup as group:
            # the SDK runs the transport in a task group, so connection errors arrive wrapped
            if group.subgroup((httpx2.TransportError, OSError)) is not None:
                raise Unreachable(f"mcp-applications: {group.exceptions[0]}") from group
            raise
        if result.is_error:
            message = " ".join(getattr(block, "text", "") for block in result.content)
            if message.startswith(TRANSIENT_CODES):
                raise Unreachable(f"{tool}: {message}")
            raise ToolFailed(f"{tool}: {message}")
        return result
