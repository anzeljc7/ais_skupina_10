"""Camunda job worker for agent-intake (task A_sprejem); how jobs are handled is in agent_common.worker.

Run: python -m intake.worker
"""
from __future__ import annotations

import asyncio

from agent_common import worker
from agent_common.worker import Agent, Camunda

from intake import graph as intake_graph
from intake.model import create_extractor
from intake.settings import Settings
from intake.tools import ClientCredentials, McpApplicationTools


def agent(graph) -> Agent:
    async def run(application_id: str, _: dict) -> dict:
        return await intake_graph.run(graph, application_id)

    return Agent(name="agent-intake", job_type="agent-intake", variables=("applicationId",), run=run,
                 summary=lambda o: f"missing={o['missing']} confidence={o['confidence']} error={o['error']}")


async def handle(camunda: Camunda, graph, job: dict) -> None:
    await worker.handle(camunda, agent(graph), job)


async def main() -> None:
    settings = Settings()
    tools = McpApplicationTools(settings.mcp_applications_url,
                                ClientCredentials(settings.token_url, settings.agent_client_id, settings.agent_client_secret))
    await worker.serve(agent(intake_graph.build_graph(tools, create_extractor(settings))), settings)


if __name__ == "__main__":
    asyncio.run(main())
