"""mcp-registries: read-only MCP server over Registries.Api with one tool, oceni_vrednost (vehicle assessment agent).

Verification, claims history and the vehicle owner are deliberately not available to agents.
Run from mcp-servers/: python -m registries.server
"""
from __future__ import annotations

import logging
import os
from datetime import date
from typing import Annotated, Literal

import uvicorn
from mcp.server import MCPServer
from mcp.server.auth.middleware.auth_context import get_access_token
from mcp.server.auth.provider import TokenVerifier
from mcp.server.auth.settings import AuthSettings
from mcp.server.mcpserver.exceptions import ToolError
from mcp.server.transport_security import TransportSecuritySettings
from mcp_types import ToolAnnotations
from pydantic import BaseModel, Field
from starlette.applications import Starlette
from starlette.requests import Request
from starlette.responses import JSONResponse

from common.keycloak_auth import KeycloakTokenVerifier
from registries.registries_client import RegistriesClient, RegistriesError

NAME = "mcp-registries" 
ROLE = "value:read"
ALLOWED_HOSTS = [f"{NAME}:8080", "localhost:*", "127.0.0.1:*"]

log = logging.getLogger(NAME)


class ValueEstimate(BaseModel):
    value: int = Field(description="Market value in EUR, rounded to 100 EUR")
    newPrice: int
    vehicleAge: int
    ageFactor: float
    kmFactor: float
    conditionFactor: float


def create_app(verifier: TokenVerifier, registries: RegistriesClient, issuer: str) -> Starlette:
    server = MCPServer(
        NAME,
        token_verifier=verifier,
        auth=AuthSettings(issuer_url=issuer, resource_server_url=None, required_scopes=[ROLE]),
    )

    @server.tool(annotations=ToolAnnotations(read_only_hint=True, idempotent_hint=True, open_world_hint=False))
    async def oceni_vrednost(
        # the pattern also keeps the value a single path segment of the REST call
        registration: Annotated[str, Field(pattern=r"^\w[\w \-]{1,14}$", description="Registration number, e.g. LJ 11-TAA")],
        km: Annotated[int, Field(ge=0, le=5_000_000, description="Mileage in km")],
        condition: Annotated[Literal["odlicno", "dobro", "slabse"], Field(description="Condition seen on the photos")],
        asOf: Annotated[date, Field(description="Application date, yyyy-MM-dd")],
    ) -> ValueEstimate:
        """Market value of a registered vehicle from the insurer's value catalog.

        Make, model and first registration come from the vehicle register. Errors contain a code:
        VEHICLE_NOT_FOUND, MODEL_NOT_IN_CATALOG or REGISTRY_UNAVAILABLE.
        """
        caller = get_access_token()
        client_id = caller.client_id if caller else None
        try:
            vehicle = await registries.vehicle(registration)
            estimate = await registries.estimate_value({
                "make": vehicle["make"], "model": vehicle["model"], "firstRegistration": vehicle["firstRegistration"],
                "km": km, "condition": condition, "asOf": asOf.isoformat()})
        except RegistriesError as e:
            log.info("oceni_vrednost client=%s registration=%r -> %s", client_id, registration, e.code)
            raise ToolError(str(e)) from e
        log.info("oceni_vrednost client=%s registration=%r -> %s EUR", client_id, registration, estimate["value"])
        return ValueEstimate(**estimate["breakdown"])

    @server.custom_route("/health/live", methods=["GET"])
    async def live(_: Request) -> JSONResponse:
        return JSONResponse({"status": "Healthy"})

    return server.streamable_http_app(
        stateless_http=True, json_response=True,
        transport_security=TransportSecuritySettings(allowed_hosts=ALLOWED_HOSTS))


def main() -> None:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")
    issuer = os.environ.get("KEYCLOAK_ISSUER", "http://localhost:8180/realms/ais10")
    verifier = KeycloakTokenVerifier(
        issuer=issuer, audience=NAME,
        jwks_url=os.environ.get("KEYCLOAK_JWKS_URL", f"{issuer}/protocol/openid-connect/certs"))
    registries = RegistriesClient(os.environ.get("REGISTRIES_URL", "http://localhost:8081"))
    uvicorn.run(create_app(verifier, registries, issuer), host=os.environ.get("HOST", "127.0.0.1"),
                port=int(os.environ.get("PORT", "8084")))


if __name__ == "__main__":
    main()
