"""The worker's handling of one job: complete, leave for the timeout, or fail."""
from __future__ import annotations

import asyncio

from conftest import APP, FakeTools, ScriptedModel, ao_submission

from intake.graph import build_graph
from intake.model import EmptyExtractor
from intake.worker import handle


class FakeCamunda:
    def __init__(self):
        self.completed: list[tuple[str, dict]] = []
        self.failed: list[tuple[str, int, str]] = []

    async def complete(self, key: str, variables: dict) -> None:
        self.completed.append((key, variables))

    async def fail(self, key: str, retries: int, message: str) -> None:
        self.failed.append((key, retries, message))


class RefusingTools(FakeTools):
    async def write_extraction(self, application_id: str, data: dict) -> dict:
        from intake.tools import ToolFailed
        raise ToolFailed("zapisi_izluscene_podatke: APPLICATION_NOT_FOUND: no application")


def job(application_id=APP, retries=3) -> dict:
    return {"jobKey": "2251799813685249", "retries": retries, "variables": {"applicationId": application_id}}


def handle_with(tools, model=None, **job_args) -> FakeCamunda:
    camunda = FakeCamunda()
    asyncio.run(handle(camunda, build_graph(tools, model or EmptyExtractor()), job(**job_args)))
    return camunda


def test_completes_the_job_with_the_variables_of_the_stub():
    camunda = handle_with(FakeTools(ao_submission()))
    (key, variables), = camunda.completed
    assert key == "2251799813685249" and set(variables) == {"application", "missing", "confidence", "error"}
    assert camunda.failed == []


def test_model_failure_still_completes_the_job():
    from intake.model import ModelUnavailable
    camunda = handle_with(FakeTools(ao_submission()), ScriptedModel({"vloga": [ModelUnavailable("down")]}))
    assert camunda.completed[0][1]["error"] == "model_sprejem"


def test_unreachable_tools_leave_the_job_for_the_timeout():
    camunda = handle_with(FakeTools([], unreachable=True))
    assert camunda.completed == [] and camunda.failed == []


def test_refused_tool_call_fails_the_job_with_one_retry_less():
    camunda = handle_with(RefusingTools(ao_submission()), retries=2)
    (_, retries, message), = camunda.failed
    assert retries == 1 and "APPLICATION_NOT_FOUND" in message
    assert camunda.completed == []


def test_application_id_must_be_a_uuid():
    tools = FakeTools(ao_submission())
    camunda = handle_with(tools, application_id="V01")
    assert camunda.failed[0][1] == 0 and tools.reads == []
