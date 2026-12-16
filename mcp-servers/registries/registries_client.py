"""REST client for Registries.Api: only the two calls that oceni_vrednost needs."""
from __future__ import annotations

from urllib.parse import quote

import httpx2


class RegistriesError(Exception):
    """Expected failure; the code lets the agent tell an outage from a wrong registration."""

    def __init__(self, code: str, message: str):
        super().__init__(f"{code}: {message}")
        self.code = code


class RegistriesClient:
    def __init__(self, base_url: str, timeout: float = 10):
        self._http = httpx2.AsyncClient(base_url=base_url, timeout=timeout)

    async def vehicle(self, registration: str) -> dict:
        return await self._call("GET", f"/api/v1/vehicles/{quote(registration, safe='')}", not_found="VEHICLE_NOT_FOUND")

    async def estimate_value(self, request: dict) -> dict:
        return await self._call("POST", "/api/v1/value-estimates", json=request, not_found="MODEL_NOT_IN_CATALOG")

    async def _call(self, method: str, path: str, *, not_found: str, json: dict | None = None) -> dict:
        try:
            response = await self._http.request(method, path, json=json)
        except httpx2.TransportError as e:
            raise RegistriesError("REGISTRY_UNAVAILABLE", "the registries cannot be reached") from e
        if response.status_code == 404:
            raise RegistriesError(not_found, response.json().get("detail", "not found"))
        if response.status_code >= 500:
            raise RegistriesError("REGISTRY_UNAVAILABLE", "the registry is temporarily unavailable")
        response.raise_for_status()  # any other 4xx is a bug in this server, not something the agent can fix
        return response.json()
