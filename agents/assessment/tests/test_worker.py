"""One job of the worker, and what it asks Camunda for. The handling of failures is tested with the intake agent."""
from __future__ import annotations

import asyncio

from conftest import VARIABLES, FakeTools, ScriptedModel

from assessment.graph import build_graph
from assessment.worker import agent, handle


class FakeCamunda:
    def __init__(self):
        self.completed: list[tuple[str, dict]] = []
        self.failed: list[tuple[str, int, str]] = []

    async def complete(self, key: str, variables: dict) -> None:
        self.completed.append((key, variables))

    async def fail(self, key: str, retries: int, message: str) -> None:
        self.failed.append((key, retries, message))


def handle_with(variables: dict = VARIABLES, model: ScriptedModel | None = None) -> FakeCamunda:
    camunda = FakeCamunda()
    graph = build_graph(FakeTools(), model or ScriptedModel(), value_pause_s=0)
    asyncio.run(handle(camunda, graph, {"jobKey": "1", "retries": 3, "variables": variables}))
    return camunda


def test_completes_the_job():
    (key, variables), = handle_with().completed
    assert key == "1" and set(variables) == {"assessment", "confidence"}


def test_model_failure_still_completes_the_job():
    assert handle_with(model=ScriptedModel("x")).completed == [("1", {"assessment": None, "error": "neveljaven_izhod_ocena"})]


def test_job_without_the_application_date_fails():
    (_, retries, message), = handle_with({"applicationId": VARIABLES["applicationId"]}).failed
    assert retries == 2 and "applicationDate" in message


def test_the_job_type_of_the_process_and_only_the_needed_variables():
    worker = agent(None)
    assert worker.job_type == "agent-vehicle-assessment"
    assert worker.variables == ("applicationId", "application", "confidence")
