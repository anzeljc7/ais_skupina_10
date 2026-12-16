"""REST client for Applications.Api: the calls behind the tools of mcp-applications."""
from __future__ import annotations

from uuid import UUID

import httpx2


class ApplicationsError(Exception):
    """Expected failure with a code the agent can act on."""

    def __init__(self, code: str, message: str):
        super().__init__(f"{code}: {message}")
        self.code = code


class ApplicationsClient:
    def __init__(self, base_url: str, timeout: float = 30):
        self._http = httpx2.AsyncClient(base_url=base_url, timeout=timeout)

    async def documents(self, application_id: UUID) -> list[dict]:
        return (await self._call("GET", application_id, "documents")).json()["items"]

    async def content(self, application_id: UUID, document_id: str) -> bytes:
        return (await self._call("GET", application_id, f"documents/{document_id}/content")).content

    async def extraction(self, application_id: UUID) -> dict:
        return (await self._call("GET", application_id, "extraction")).json()

    async def write(self, application_id: UUID, record: str, data: dict, actor: str) -> dict:
        """Record is extraction or vehicle-assessment; the actor ends up in the event log."""
        return (await self._call("PUT", application_id, record, json=data, headers={"X-Actor": actor})).json()

    async def _call(self, method: str, application_id: UUID, path: str, **kwargs) -> httpx2.Response:
        try:
            response = await self._http.request(method, f"/api/v1/applications/{application_id}/{path}", **kwargs)
        except httpx2.TransportError as e:
            raise ApplicationsError("APPLICATIONS_UNAVAILABLE", "the service cannot be reached") from e
        if response.status_code >= 500:
            raise ApplicationsError("APPLICATIONS_UNAVAILABLE", "the service is temporarily unavailable")
        if response.status_code == 404:
            problem = response.json()
            code = {"Record not found": "RECORD_NOT_FOUND", "Document not found": "DOCUMENT_NOT_FOUND"}.get(
                problem.get("title"), "APPLICATION_NOT_FOUND")
            raise ApplicationsError(code, problem.get("detail", "not found"))
        if response.status_code == 400:
            raise ApplicationsError("INVALID_DATA", "; ".join(
                f"{field}: {', '.join(messages)}" for field, messages in response.json().get("errors", {}).items()))
        response.raise_for_status()
        return response
