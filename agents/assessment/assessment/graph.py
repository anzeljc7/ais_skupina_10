"""The vehicle assessment agent as a LangGraph graph. Code decides the path; the model only fills the schemas

    preberi -> oceni -> preveri -> primerjaj -> vrednost -> zapisi
                 ^        |  \\__________________________^ (error)
                 \\________/ (invalid answer, at most 2 repetitions per group)

preberi      code   preberi_podatke (registration and mileage in the application) and preberi_fotografije; photos
                    sorted into two groups
oceni        model  one call per group that still needs an answer
preveri      code   validates each answer against the schema and the photos (checks.py); an invalid one is asked again,
                    at most twice per group; plates that differ and an implausible mileage are read again
primerjaj    code   views that are missing or cannot be used, plate and mileage compared with the application
                    (comparison.py)
vrednost     code   oceni_vrednost with the mileage and the condition from the photos; the value is never the model's
zapisi       code   zapisi_oceno_vozila; returns the variables that complete the job

A failure of the model or of the value catalog ends the job normally with `error` set (flag S1, the technician reviews).
Without a value the application always has a flag: an unusable view (Z2), an unknown vehicle (N1), missing data or S1.
"""
from __future__ import annotations

import asyncio
import logging
from datetime import date
from typing import Any

from agent_common import rounds
from agent_common.rounds import Checked, ErrorCodes, Rounds, RoundState
from langgraph.graph import END, START, StateGraph

from assessment import photos
from assessment.checks import check_answer
from assessment.comparison import compare
from assessment.model import Answer, Inspector
from assessment.photos import VIEWS, Group, Photos
from assessment.schema import VehicleAssessment
from assessment.tools import AssessmentTools, ToolFailed

log = logging.getLogger("agent-assessment")

# error codes in the job variable `error` (any value sets flag S1)
ERROR_BUDGET = "proracun_ocena"
ERROR_INVALID_OUTPUT = "neveljaven_izhod_ocena"
ERROR_MODEL = "model_ocena"
ERROR_VALUE = "vrednost_ocena"

# the registry is asked this many times, like the REST connector of the verification
VALUE_ATTEMPTS = 3
VALUE_PAUSE_S = 2


class State(RoundState, total=False):
    application_id: str
    as_of: date  # date of the application, from the process
    registration: str | None  # as in the application
    km: int | None  # as in the application
    photos: Photos
    groups: dict[str, Group]  # photos the model reads, one call per group
    assessment: VehicleAssessment | None
    output: dict  # variables that complete the job


# --- nodes ----------------------------------------------------------------------------------------------------

class Nodes:
    """The steps of the graph, in their order. Only oceni uses the model; the tools are called by code."""

    def __init__(self, tools: AssessmentTools, inspector: Inspector, value_pause_s: float = VALUE_PAUSE_S):
        self.tools, self.inspector, self.value_pause_s = tools, inspector, value_pause_s
        errors = ErrorCodes(budget=ERROR_BUDGET, invalid_output=ERROR_INVALID_OUTPUT, model=ERROR_MODEL)
        self.rounds = Rounds(self._ask_model, self._check_answer, errors, log)

    async def preberi(self, state: State) -> State:
        extraction = await self.tools.read_extraction(state["application_id"])
        vehicle = extraction.get("vehicle") or {}
        submitted = photos.parse(await self.tools.read_photos(state["application_id"]))
        return {"registration": vehicle.get("registration"),
                "km": vehicle.get("km"),
                "photos": submitted,
                "groups": submitted.groups,
                "assessment": None,
                **rounds.start(list(submitted.groups))}

    async def oceni(self, state: State) -> State:
        return await self.rounds.ask(state)  # calls _ask_model for every group in `pending`

    def preveri(self, state: State) -> State:
        return self.rounds.check(state)  # calls _check_answer for every new answer

    def primerjaj(self, state: State) -> State:
        return {"assessment": compare(state["photos"], state["partials"], state["registration"], state["km"])}

    async def vrednost(self, state: State) -> State:
        assessment = state["assessment"]
        registration, km, condition = state["registration"], assessment.readings.km, assessment.condition
        if registration is None or km is None or condition is None:
            return {}
        try:
            value = await self._estimate_value(registration, km, condition, state["as_of"])
        except ToolFailed as e:
            log.warning("application %s: no value: %s", state["application_id"], e)
            if e.code == "VEHICLE_NOT_FOUND":
                return {}  # a vehicle that is not in the register is flagged by the verification (N1)
            return {"error": ERROR_VALUE}
        return {"assessment": assessment.model_copy(update={"value": value})}

    async def zapisi(self, state: State) -> State:
        assessment = state["assessment"]
        if assessment is not None:  # without a complete reading there is nothing to store
            await self.tools.write_assessment(state["application_id"], assessment.model_dump(mode="json"))
        log.info("application %s: %d model calls, %d input and %d output tokens", state["application_id"],
                 state["calls"], state["tokens"]["input"], state["tokens"]["output"])
        return {"output": _job_output(assessment, state.get("error"))}

    # --- helpers of the nodes ---

    async def _ask_model(self, state: State, group: str, problems: list[str]) -> Answer:
        return await self.inspector.inspect(state["groups"][group], problems)

    def _check_answer(self, state: State, group: str, answer: Any) -> Checked:
        return check_answer(state["groups"][group], answer)

    async def _estimate_value(self, registration: str, km: int, condition: str, as_of: date) -> int:
        """Asks again only if the registry is unavailable."""
        for attempt in range(1, VALUE_ATTEMPTS + 1):
            try:
                return await self.tools.estimate_value(registration, km, condition, as_of)
            except ToolFailed as e:
                if e.code != "REGISTRY_UNAVAILABLE" or attempt == VALUE_ATTEMPTS:
                    raise
                await asyncio.sleep(self.value_pause_s)


# --- the graph ------------------------------------------------------------------------------------------------

def build_graph(tools: AssessmentTools, inspector: Inspector, value_pause_s: float = VALUE_PAUSE_S):
    nodes = Nodes(tools, inspector, value_pause_s)
    graph = StateGraph(State)
    for name in ("preberi", "oceni", "preveri", "primerjaj", "vrednost", "zapisi"):
        graph.add_node(name, getattr(nodes, name))
    graph.add_edge(START, "preberi")
    graph.add_edge("preberi", "oceni")
    graph.add_edge("oceni", "preveri")
    graph.add_conditional_edges("preveri", after_preveri, ["oceni", "primerjaj", "zapisi"])
    graph.add_edge("primerjaj", "vrednost")
    graph.add_edge("vrednost", "zapisi")
    graph.add_edge("zapisi", END)
    return graph.compile()


def after_preveri(state: State) -> str:
    if state.get("error"):
        return "zapisi"
    if state["pending"]:
        return "oceni"
    return "primerjaj"


async def run(graph, application_id: str, variables: dict) -> dict:
    """Variables that complete the job. Of the process variables only the date of the application is used (it is not in
    the documents, so preberi_podatke does not have it) and the confidence of the intake agent."""
    as_of = (variables.get("application") or {}).get("applicationDate")
    if as_of is None:
        raise ValueError("the process has no application.applicationDate")

    state = await graph.ainvoke({"application_id": application_id, "as_of": date.fromisoformat(as_of)})
    output = state["output"]

    intake_confidence = variables.get("confidence")
    if output["assessment"] is not None and intake_confidence is not None:
        # the process keeps the lowest confidence of both agents (flag Z1)
        output["confidence"] = min(output["confidence"], intake_confidence)
    return output


def _job_output(assessment: VehicleAssessment | None, error: str | None) -> dict:
    """The same variables the stub returns (camunda/stubs/worker.py)."""
    output: dict = {"assessment": None}
    if assessment is not None:
        record = assessment.model_dump(mode="json", exclude={"confidence"})
        # the rules (Z2) and the technician's form know one list of views that are missing or cannot be used
        not_usable = assessment.missingViews + assessment.unusableViews
        record["missingViews"] = [view for view in VIEWS if view in not_usable]
        output = {"assessment": record, "confidence": assessment.confidence}
    if error:  # only when there is one: null would erase the error of an earlier step
        output["error"] = error
    return output
