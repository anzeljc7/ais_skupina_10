"""Camunda job worker of an agent: one job at a time, through the REST API (/v2).

Jobs are activated and completed with a token of camunda-automation, as in camunda/stubs/worker.py. The job is
locked for 10 minutes; if it is not completed in that time, Camunda offers it again.

- The agent ends normally (also with `error` set when the model fails): the job is completed with its variables.
- Keycloak, an MCP server or Applications cannot be reached: the job is not completed; Camunda offers it again
  after the timeout.
- Any other failure (a tool refuses the call, an unexpected answer): the job fails with one retry less, so a lasting
  problem becomes an incident in Operate.
"""
from __future__ import annotations

import asyncio
import logging
import uuid
from collections.abc import Awaitable, Callable
from dataclasses import dataclass

import httpx2

from agent_common.mcp_client import ClientCredentials, Unreachable
from agent_common.settings import AgentSettings

REQUEST_TIMEOUT_MS = 20_000  # long poll: the request waits this long for a job


@dataclass(frozen=True)
class Agent:
    name: str  # of the worker and its log, e.g. agent-intake
    job_type: str
    # the only process variables the job gets; testCase and results the agent does not need stay out of reach
    variables: tuple[str, ...]
    run: Callable[[str, dict], Awaitable[dict]]  # (applicationId, variables of the job) -> variables that complete it
    summary: Callable[[dict], str]  # the result as one line for the log


class Camunda:
    def __init__(self, settings: AgentSettings):
        self._url, self._timeout_ms = settings.camunda_url, settings.job_timeout_ms
        self._credentials = ClientCredentials(settings.token_url, settings.camunda_client_id,
                                              settings.camunda_client_secret)

    async def _post(self, path: str, body: dict) -> httpx2.Response:
        token = await self._credentials.token()
        async with httpx2.AsyncClient(timeout=REQUEST_TIMEOUT_MS / 1000 + 30) as http:
            return await http.post(f"{self._url}{path}", json=body, headers={"Authorization": f"Bearer {token}"})

    async def activate(self, agent: Agent) -> list[dict]:
        response = await self._post("/v2/jobs/activation", {
            "type": agent.job_type, "worker": agent.name, "timeout": self._timeout_ms, "maxJobsToActivate": 1,
            "requestTimeout": REQUEST_TIMEOUT_MS, "fetchVariable": list(agent.variables)})
        if response.status_code != 200:
            logging.getLogger(agent.name).warning("activation failed: HTTP %s %s", response.status_code, response.text)
            return []
        return response.json().get("jobs", [])

    async def complete(self, key: str, variables: dict) -> None:
        await self._report(key, "completion", {"variables": variables})

    async def fail(self, key: str, retries: int, message: str) -> None:
        await self._report(key, "failure", {"retries": retries, "errorMessage": message[:2000], "retryBackOff": 30_000})

    async def _report(self, key: str, what: str, body: dict) -> None:
        response = await self._post(f"/v2/jobs/{key}/{what}", body)
        if response.status_code >= 300:
            logging.getLogger("camunda").warning("%s of job %s failed: HTTP %s %s", what, key, response.status_code,
                                                 response.text)


async def handle(camunda: Camunda, agent: Agent, job: dict) -> None:
    log = logging.getLogger(agent.name)
    key, retries, variables = job["jobKey"], job.get("retries", 1), job.get("variables", {})
    application_id = variables.get("applicationId")
    try:
        application_id = str(uuid.UUID(str(application_id)))
    except ValueError:
        await camunda.fail(key, 0, f"applicationId is not a UUID: {application_id!r}")
        log.error("job %s: applicationId is not a UUID: %r", key, application_id)
        return
    try:
        output = await agent.run(application_id, variables)
    except Unreachable as e:
        log.warning("job %s application %s: %s; Camunda offers the job again after the timeout", key, application_id, e)
        return
    except Exception as e:  # noqa: BLE001 - reported to Camunda; at 0 retries it is an incident in Operate
        log.exception("job %s application %s failed", key, application_id)
        await camunda.fail(key, max(retries - 1, 0), f"{type(e).__name__}: {e}")
        return
    await camunda.complete(key, output)
    log.info("job %s application %s -> %s", key, application_id, agent.summary(output))


async def serve(agent: Agent, settings: AgentSettings) -> None:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")
    logging.getLogger("httpx2").setLevel(logging.WARNING)
    log = logging.getLogger(agent.name)
    camunda = Camunda(settings)
    log.info("worker for %s at %s; model %s at %s", agent.job_type, settings.camunda_url, settings.llm_model,
             settings.llm_base_url)
    while True:
        try:
            for job in await camunda.activate(agent):
                await handle(camunda, agent, job)
        except (Unreachable, httpx2.TransportError, httpx2.HTTPStatusError) as e:
            # a job not completed because of this is offered again after its timeout
            log.warning("camunda or keycloak not reachable: %s", e)
            await asyncio.sleep(3)
