"""Camunda job worker for agent-intake (task A_sprejem): one job at a time, through the REST API (/v2).

Jobs are activated and completed with a token of camunda-automation, as in camunda/stubs/worker.py. The job is
locked for 10 minutes; if it is not completed in that time, Camunda offers it again.

- The graph ends normally (also with `error` set when the model fails): the job is completed with its variables.
- Keycloak, mcp-applications or Applications cannot be reached: the job is not completed; Camunda offers it again
  after the timeout.
- Any other failure (a tool refuses the call, an unexpected answer): the job fails with one retry less, so a lasting
  problem becomes an incident in Operate.

Run: python -m intake.worker
"""
from __future__ import annotations

import asyncio
import logging
import uuid

import httpx2

from intake import graph as intake_graph
from intake.model import create_extractor
from intake.settings import Settings
from intake.tools import ClientCredentials, McpApplicationTools, Unreachable

JOB_TYPE = "agent-intake"
WORKER = "agent-intake"
REQUEST_TIMEOUT_MS = 20_000  # long poll: the request waits this long for a job

log = logging.getLogger("agent-intake")


class Camunda:
    def __init__(self, settings: Settings):
        self._url, self._timeout_ms = settings.camunda_url, settings.job_timeout_ms
        self._credentials = ClientCredentials(settings.token_url, settings.camunda_client_id,
                                              settings.camunda_client_secret)

    async def _post(self, path: str, body: dict) -> httpx2.Response:
        token = await self._credentials.token()
        async with httpx2.AsyncClient(timeout=REQUEST_TIMEOUT_MS / 1000 + 30) as http:
            return await http.post(f"{self._url}{path}", json=body, headers={"Authorization": f"Bearer {token}"})

    async def activate(self) -> list[dict]:
        response = await self._post("/v2/jobs/activation", {
            "type": JOB_TYPE, "worker": WORKER, "timeout": self._timeout_ms, "maxJobsToActivate": 1,
            "requestTimeout": REQUEST_TIMEOUT_MS,
            # the agent needs nothing else from the process; testCase and earlier results stay out of reach
            "fetchVariable": ["applicationId"]})
        if response.status_code != 200:
            log.warning("activation failed: HTTP %s %s", response.status_code, response.text)
            return []
        return response.json().get("jobs", [])

    async def complete(self, key: str, variables: dict) -> None:
        response = await self._post(f"/v2/jobs/{key}/completion", {"variables": variables})
        if response.status_code >= 300:
            log.warning("completion of job %s failed: HTTP %s %s", key, response.status_code, response.text)

    async def fail(self, key: str, retries: int, message: str) -> None:
        response = await self._post(f"/v2/jobs/{key}/failure", {
            "retries": retries, "errorMessage": message[:2000], "retryBackOff": 30_000})
        if response.status_code >= 300:
            log.warning("failure report of job %s failed: HTTP %s %s", key, response.status_code, response.text)


async def handle(camunda: Camunda, graph, job: dict) -> None:
    key, retries = job["jobKey"], job.get("retries", 1)
    application_id = job.get("variables", {}).get("applicationId")
    try:
        application_id = str(uuid.UUID(str(application_id)))
    except ValueError:
        await camunda.fail(key, 0, f"applicationId is not a UUID: {application_id!r}")
        log.error("job %s: applicationId is not a UUID: %r", key, application_id)
        return
    try:
        output = await intake_graph.run(graph, application_id)
    except Unreachable as e:
        log.warning("job %s application %s: %s; Camunda offers the job again after the timeout", key, application_id, e)
        return
    except Exception as e:  # noqa: BLE001 - reported to Camunda; at 0 retries it is an incident in Operate
        log.exception("job %s application %s failed", key, application_id)
        await camunda.fail(key, max(retries - 1, 0), f"{type(e).__name__}: {e}")
        return
    await camunda.complete(key, output)
    log.info("job %s application %s -> missing=%s confidence=%s error=%s", key, application_id, output["missing"],
             output["confidence"], output["error"])


async def main() -> None:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")
    logging.getLogger("httpx2").setLevel(logging.WARNING)
    settings = Settings()
    camunda = Camunda(settings)
    tools = McpApplicationTools(settings.mcp_applications_url,
                                ClientCredentials(settings.token_url, settings.agent_client_id, settings.agent_client_secret))
    graph = intake_graph.build_graph(tools, create_extractor(settings))
    log.info("worker for %s at %s; model %s at %s", JOB_TYPE, settings.camunda_url, settings.llm_model, settings.llm_base_url)
    while True:
        try:
            for job in await camunda.activate():
                await handle(camunda, graph, job)
        except (Unreachable, httpx2.TransportError, httpx2.HTTPStatusError) as e:
            # a job not completed because of this is offered again after its timeout
            log.warning("camunda or keycloak not reachable: %s", e)
            await asyncio.sleep(3)


if __name__ == "__main__":
    asyncio.run(main())
