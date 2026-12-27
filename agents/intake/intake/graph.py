"""The intake agent as a LangGraph graph. Code decides the path; the model only fills the schema

    preberi -> izlusci -> preveri -> manjkajoce -> zapisi
                  ^          |  \\______________________^ (error)
                  \\__________/ (invalid answer, at most 2 repetitions per group)

preberi      code   preberi_vlogo; documents sorted into groups (application with messages, registration document,
                    claims certificate)
izlusci      model  one call per group that still needs an answer; at most MAX_CALLS calls per job, repetitions included
preveri      code   validates each answer against the schema; an invalid one is asked again, at most MAX_REPETITIONS
                    times; identifiers and dates not in the text of text documents become null (intake.values);
                    a VIN of the wrong length is asked again and becomes null if it stays wrong;
                    then merges the answers, each section from the documents that may contain it
manjkajoce   code   the list `missing`, only codes of the closed list (intake.schema.MISSING_CODES)
zapisi       code   zapisi_izluscene_podatke; returns the variables that complete the job

A failure of the model (invalid answer after repetitions, too many calls, model unreachable) ends the job normally
with `error` set (flag S1, the technician reviews). Failures of the tools are raised and handled by the worker.
"""
from __future__ import annotations

import logging
from typing import Any, TypedDict

from langgraph.graph import END, START, StateGraph
from pydantic import BaseModel, ValidationError

from intake import documents, values
from intake.documents import Group, Submission
from intake.model import Extractor, ModelUnavailable
from intake.schema import (CERTIFICATE_FIELDS, KASKO, KASKO_FIELDS, KEY_FIELDS, MISSING_CODES, VIEWS,
                           Extraction)
from intake.tools import ApplicationTools

log = logging.getLogger("agent-intake")

MAX_CALLS = 6
MAX_REPETITIONS = 2

# error codes in the job variable `error` (any value sets flag S1)
ERROR_BUDGET = "proracun_sprejem"
ERROR_INVALID_OUTPUT = "neveljaven_izhod_sprejem"
ERROR_MODEL = "model_sprejem"

# which groups a section of the schema is taken from, in order of preference
SOURCES = {
    "applicationDate": ["vloga"],
    "customer": ["vloga", "prometno_dovoljenje"],
    "vehicle": ["prometno_dovoljenje", "vloga"],
    "insurance": ["vloga"],
    "certificate": ["potrdilo"],
}


class State(TypedDict, total=False):
    application_id: str
    submission: Submission  # everything preberi_vlogo returned, unreadable documents included
    groups: dict[str, Group]  # readable documents the model reads, one call per group
    pending: list[str]  # groups that still need an answer from the model
    answers: dict[str, Any]  # latest raw answer per group, not yet validated
    partials: dict[str, Extraction]  # valid answer per group
    problems: dict[str, list[str]]  # validation errors of the last answer per group, shown to the model on a repeat
    repetitions: dict[str, int]  # invalid answers so far per group
    calls: int  # model calls so far in this job, repetitions included
    tokens: dict[str, int]  # input and output tokens of all calls (konkretizacija: poraba modela)
    extraction: Extraction  # the merged answers; `missing` is filled by manjkajoce
    error: str | None
    output: dict  # variables that complete the job


# --- nodes ----------------------------------------------------------------------------------------------------

class Nodes:
    """The steps of the graph. Only izlusci uses the model; the tools are called by code."""

    def __init__(self, tools: ApplicationTools, extractor: Extractor):
        self.tools, self.extractor = tools, extractor

    async def preberi(self, state: State) -> State:
        submission = documents.parse(await self.tools.read_application(state["application_id"]))
        groups = documents.group(submission)
        return {"submission": submission, "groups": groups, "pending": list(groups), "answers": {}, "partials": {},
                "problems": {}, "repetitions": {}, "calls": 0, "tokens": {"input": 0, "output": 0}, "error": None}

    async def izlusci(self, state: State) -> State:
        calls, answers, error, tokens = state["calls"], {}, None, dict(state["tokens"])
        for name in state["pending"]:
            if calls >= MAX_CALLS:
                error = ERROR_BUDGET
                break
            calls += 1
            try:
                answer = await self.extractor.extract(state["groups"][name], state["problems"].get(name, []))
            except ModelUnavailable:
                error = ERROR_MODEL
                break
            answers[name] = answer.data
            tokens["input"] += answer.input_tokens
            tokens["output"] += answer.output_tokens
        update: State = {"calls": calls, "answers": answers, "tokens": tokens}
        if error:
            update["error"] = error
        return update

    def preveri(self, state: State) -> State:
        partials, repetitions = dict(state["partials"]), dict(state["repetitions"])
        problems: dict[str, list[str]] = {}
        pending: list[str] = []
        wrong_vin: list[str] = []
        error = state.get("error")

        for name, answer in state["answers"].items():
            try:
                partial = _checked(Extraction.model_validate(answer), state["groups"][name])
                if problem := values.vin_problem(partial):
                    # kept without the VIN, so the rest of the answer counts even if it is not asked again
                    partial = values.without(partial, ["vehicle.vin"])
                    repetitions[name] = repetitions.get(name, 0) + 1
                    log.info("%s: VIN of the wrong length (answer %d)", name, repetitions[name])
                    if repetitions[name] <= MAX_REPETITIONS:
                        problems[name] = [problem]
                        wrong_vin.append(name)
                partials[name] = partial
                continue
            except ValidationError as e:
                problems[name] = _problem_lines(e)
            repetitions[name] = repetitions.get(name, 0) + 1
            if repetitions[name] <= MAX_REPETITIONS:
                pending.append(name)
            elif name not in partials:  # an earlier answer with a wrong VIN is still usable
                error = error or ERROR_INVALID_OUTPUT

        if state["calls"] + len(pending) + len(wrong_vin) <= MAX_CALLS:
            pending += wrong_vin  # only if calls are left: a missing VIN is no reason to end with an error

        if error:
            pending = []  # no more calls; what is valid so far is kept
        update: State = {"partials": partials, "problems": problems, "repetitions": repetitions, "answers": {},
                         "pending": pending, "error": error}
        if not pending:
            update["extraction"] = merge(partials)
        return update

    def manjkajoce(self, state: State) -> State:
        extraction = state["extraction"]
        codes = missing(extraction, state["submission"], state["groups"], state["partials"])
        return {"extraction": extraction.model_copy(update={"missing": codes})}

    async def zapisi(self, state: State) -> State:
        extraction, error = state["extraction"], state.get("error")
        if error:
            # the technician decides; asking the customer for a supplement would hide the failure
            extraction = extraction.model_copy(update={"missing": []})
        await self.tools.write_extraction(state["application_id"], extraction.model_dump(mode="json"))
        log.info("application %s: %d model calls, %d input and %d output tokens", state["application_id"],
                 state["calls"], state["tokens"]["input"], state["tokens"]["output"])
        return {"output": _job_output(extraction, error)}


def after_preveri(state: State) -> str:
    if state.get("error"):
        return "zapisi"
    return "izlusci" if state["pending"] else "manjkajoce"


def build_graph(tools: ApplicationTools, extractor: Extractor):
    nodes = Nodes(tools, extractor)
    graph = StateGraph(State)
    for name in ("preberi", "izlusci", "preveri", "manjkajoce", "zapisi"):
        graph.add_node(name, getattr(nodes, name))
    graph.add_edge(START, "preberi")
    graph.add_edge("preberi", "izlusci")
    graph.add_edge("izlusci", "preveri")
    graph.add_conditional_edges("preveri", after_preveri, ["izlusci", "manjkajoce", "zapisi"])
    graph.add_edge("manjkajoce", "zapisi")
    graph.add_edge("zapisi", END)
    return graph.compile()


async def run(graph, application_id: str) -> dict:
    """Variables that complete the job: application, missing, confidence, error."""
    return (await graph.ainvoke({"application_id": application_id}))["output"]


def _checked(extraction: Extraction, group: Group) -> Extraction:
    """Identifiers and dates that are not in the text of the group become null (only for text documents)."""
    if not values.checkable(group):
        return extraction
    absent = values.not_in_text(extraction, group)
    if absent:
        log.info("%s: not in the text, set to null: %s", group.name, ", ".join(absent))
    return values.without(extraction, absent) if absent else extraction


def _problem_lines(error: ValidationError) -> list[str]:
    """Validation errors as short lines for the model, e.g. 'vehicle.powerKw: Input should be greater than 0'."""
    return [f"{'.'.join(map(str, e['loc']))}: {e['msg']}" for e in error.errors()]


def _job_output(extraction: Extraction, error: str | None) -> dict:
    """The same variables the stub returns (camunda/stubs/worker.py)."""
    return {"application": extraction.model_dump(mode="json", exclude={"missing", "confidence"}),
            "missing": extraction.missing, "confidence": extraction.confidence, "error": error}


# --- merging the answers --------------------------------------------------------------------------------------

def merge(partials: dict[str, Extraction]) -> Extraction:
    """One extraction from the answers per group: each value from the first group in SOURCES that has it."""
    sections = {section: _merge_section([getattr(partials[name], section) for name in sources if name in partials])
                for section, sources in SOURCES.items()}
    confidence = min((p.confidence for p in partials.values()), default=0.0)
    return Extraction.model_validate(sections | {"missing": [], "confidence": confidence})


def _merge_section(values: list[Any]) -> Any:
    """Values of one section in order of preference: per field the first that is not null."""
    values = [v for v in values if v is not None]
    if not values:
        return None
    if not isinstance(values[0], BaseModel):  # a plain value such as applicationDate
        return values[0]
    fields = [v.model_dump() for v in values]
    return {key: next((f[key] for f in fields if f[key] is not None), None) for key in fields[0]}


# --- missing data ---------------------------------------------------------------------------------------------

def missing(extraction: Extraction, submission: Submission, groups: dict[str, Group],
            partials: dict[str, Extraction]) -> list[str]:
    """Codes of the closed list only, in its order: documents, photo views (casco), then empty key fields."""
    kasko = extraction.insurance is not None and extraction.insurance.type == KASKO
    codes = (_missing_documents(submission, groups, partials)
             | (_missing_views(submission) if kasko else set())
             | _empty_fields(extraction, certificate="potrdilo" in groups, kasko=kasko))
    return [code for code in MISSING_CODES if code in codes]


def _missing_documents(submission: Submission, groups: dict[str, Group], partials: dict[str, Extraction]) -> set[str]:
    """The registration document is always needed. Whether a certificate is needed is in the application text (none
    for new insurance), so it is missing when one was submitted but cannot be read, or when the model reading the
    application asks for one. Any other code the model names is ignored."""
    codes = set()
    if "prometno_dovoljenje" not in groups:
        codes.add("prometno_dovoljenje")
    asked_for = "vloga" in partials and "potrdilo" in partials["vloga"].missing
    if "potrdilo" not in groups and (documents.submitted(submission, "potrdilo") or asked_for):
        codes.add("potrdilo")
    return codes


def _missing_views(submission: Submission) -> set[str]:
    """Casco needs all five views of the vehicle (presence only, not quality)."""
    return {f"fotografija_{view}" for view in submission.missing_photo_views if view in VIEWS}


def _empty_fields(extraction: Extraction, *, certificate: bool, kasko: bool) -> set[str]:
    """Key fields that are empty; the certificate's only when one was read, the mileage only for casco."""
    fields = KEY_FIELDS + (CERTIFICATE_FIELDS if certificate else []) + (KASKO_FIELDS if kasko else [])
    return {path for path in fields if _value(extraction, path) in (None, "")}


def _value(extraction: Extraction, path: str) -> Any:
    """The value at a path such as 'vehicle.vin'; None if any part on the way is None."""
    value: Any = extraction
    for part in path.split("."):
        value = getattr(value, part, None) if value is not None else None
    return value
