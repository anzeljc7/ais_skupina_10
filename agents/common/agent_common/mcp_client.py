"""Calls of MCP tools with the agent's own token. Tools are called by code, never chosen by the model."""
from __future__ import annotations

import time
from typing import Any

import httpx2
from mcp import Client
from mcp.client.streamable_http import streamable_http_client


class Unreachable(Exception):
    """Keycloak, an MCP server or the service behind it cannot be reached; try again later."""


class ToolFailed(Exception):
    """The tool refused the call with an error code (e.g. APPLICATION_NOT_FOUND, INVALID_DATA, FORBIDDEN)."""

    def __init__(self, message: str, code: str = ""):
        super().__init__(message)
        self.code = code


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


class McpServer:
    """One MCP server (Streamable HTTP). transient: codes of tool errors that pass with time."""

    def __init__(self, name: str, url: str, credentials: ClientCredentials, transient: tuple[str, ...] = (),
                 timeout: float = 120):
        self._name, self._url, self._credentials = name, url, credentials
        self._transient, self._timeout = transient, timeout

    async def call(self, tool: str, arguments: dict) -> Any:
        token = await self._credentials.token()
        try:
            async with httpx2.AsyncClient(headers={"Authorization": f"Bearer {token}"}, timeout=self._timeout) as http:
                async with Client(streamable_http_client(self._url, http_client=http)) as client:
                    result = await client.call_tool(tool, arguments)
        except (httpx2.TransportError, OSError) as e:
            raise Unreachable(f"{self._name}: {e}") from e
        except ExceptionGroup as group:
            # the SDK runs the transport in a task group, so connection errors arrive wrapped
            if group.subgroup((httpx2.TransportError, OSError)) is not None:
                raise Unreachable(f"{self._name}: {group.exceptions[0]}") from group
            raise
        if result.is_error:
            message = " ".join(getattr(block, "text", "") for block in result.content)
            if self._transient and message.startswith(self._transient):
                raise Unreachable(f"{tool}: {message}")
            raise ToolFailed(f"{tool}: {message}", code=message.split(":", 1)[0].strip())
        return result


def mcp_applications(url: str, credentials: ClientCredentials) -> McpServer:
    # the service behind the server is down: the job is left to time out and Camunda offers it again
    return McpServer("mcp-applications", url, credentials, transient=("APPLICATIONS_UNAVAILABLE",))
