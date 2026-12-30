"""Camunda job worker for agent-vehicle-assessment (task A_ocena); how jobs are handled is in agent_common.worker.

Run: python -m assessment.worker
"""
from __future__ import annotations

import asyncio

from agent_common import worker
from agent_common.worker import Agent, Camunda

from assessment import graph as assessment_graph
from assessment.model import create_inspector
from assessment.settings import Settings
from assessment.tools import ClientCredentials, McpAssessmentTools


def agent(graph) -> Agent:
    async def run(application_id: str, variables: dict) -> dict:
        return await assessment_graph.run(graph, application_id, variables)

    return Agent(name="agent-assessment", job_type="agent-vehicle-assessment",
                 variables=("applicationId", "application", "confidence"), run=run, summary=_summary)


def _summary(output: dict) -> str:
    if (a := output["assessment"]) is None:
        return f"no assessment, error={output.get('error')}"
    return (f"value={a['value']} condition={a['condition']} registrationMatch={a['photoRegistrationMatch']} "
            f"kmDeviation={a['kmDeviation']} damages={len(a['damages'])} missingViews={a['missingViews']} "
            f"confidence={output['confidence']} error={output.get('error')}")


async def handle(camunda: Camunda, graph, job: dict) -> None:
    await worker.handle(camunda, agent(graph), job)


async def main() -> None:
    settings = Settings()
    tools = McpAssessmentTools(
        settings.mcp_applications_url, settings.mcp_registries_url,
        ClientCredentials(settings.token_url, settings.agent_client_id, settings.agent_client_secret))
    await worker.serve(agent(assessment_graph.build_graph(tools, create_inspector(settings))), settings)


if __name__ == "__main__":
    asyncio.run(main())
