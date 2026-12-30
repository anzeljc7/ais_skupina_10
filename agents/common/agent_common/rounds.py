"""Asking the model group by group: every answer is checked, an invalid one is asked again with what was wrong.

A graph uses `ask` in its model node and `check` in the code node after it, and loops while `pending` is not empty. The
limits are in code: at most MAX_CALLS calls per job, repetitions included, and MAX_REPETITIONS repetitions per group.
"""
from __future__ import annotations

import logging
from collections.abc import Awaitable, Callable
from dataclasses import dataclass
from typing import Any, TypedDict

from pydantic import ValidationError

from agent_common.model import Answer, ModelUnavailable
from agent_common.values import problem_lines

MAX_CALLS = 6
MAX_REPETITIONS = 2


class RoundState(TypedDict, total=False):
    pending: list[str]  # groups that still need an answer from the model
    answers: dict[str, Any]  # latest raw answer per group, not yet validated
    partials: dict[str, Any]  # valid answer per group
    problems: dict[str, list[str]]  # what was wrong with the last answer per group, shown to the model on a repeat
    repetitions: dict[str, int]  # invalid answers so far per group
    calls: int  # model calls so far in this job, repetitions included
    tokens: dict[str, int]  # input and output tokens of all calls (konkretizacija: poraba modela)
    error: str | None


def start(groups: list[str]) -> RoundState:
    return {"pending": groups, "answers": {}, "partials": {}, "problems": {}, "repetitions": {}, "calls": 0,
            "tokens": {"input": 0, "output": 0}, "error": None}


class InvalidAnswer(Exception):
    """The answer fits the schema but not the documents; problems are lines for the model."""

    def __init__(self, problems: list[str]):
        super().__init__("; ".join(problems))
        self.problems = problems


@dataclass(frozen=True)
class Checked:
    """A valid answer. With a problem it is asked again if calls are left, but it counts even if it is not."""
    value: Any
    problem: str | None = None


@dataclass(frozen=True)
class ErrorCodes:
    """Values of the job variable `error` (any value sets flag S1)."""
    budget: str
    invalid_output: str
    model: str


class Rounds:
    """ask_model(state, group, problems) calls the model; check_answer(state, group, data) returns the valid answer or
    raises ValidationError or InvalidAnswer."""

    def __init__(self, ask_model: Callable[[Any, str, list[str]], Awaitable[Answer]],
                 check_answer: Callable[[Any, str, Any], Checked], errors: ErrorCodes, log: logging.Logger):
        self._ask_model, self._check_answer, self._errors, self._log = ask_model, check_answer, errors, log

    async def ask(self, state: RoundState) -> RoundState:
        calls, answers, error, tokens = state["calls"], {}, None, dict(state["tokens"])
        for name in state["pending"]:
            if calls >= MAX_CALLS:
                error = self._errors.budget
                break
            calls += 1
            try:
                answer = await self._ask_model(state, name, state["problems"].get(name, []))
            except ModelUnavailable:
                error = self._errors.model
                break
            answers[name] = answer.data
            tokens["input"] += answer.input_tokens
            tokens["output"] += answer.output_tokens
        update: RoundState = {"calls": calls, "answers": answers, "tokens": tokens}
        if error:
            update["error"] = error
        return update

    def check(self, state: RoundState) -> RoundState:
        partials, repetitions = dict(state["partials"]), dict(state["repetitions"])
        problems: dict[str, list[str]] = {}
        pending: list[str] = []
        doubtful: list[str] = []  # valid, but worth asking again
        error = state.get("error")

        for name, answer in state["answers"].items():
            try:
                checked = self._check_answer(state, name, answer)
            except (ValidationError, InvalidAnswer) as e:
                problems[name] = problem_lines(e) if isinstance(e, ValidationError) else e.problems
                repetitions[name] = repetitions.get(name, 0) + 1
                self._log.info("%s: invalid answer %d: %s", name, repetitions[name], "; ".join(problems[name]))
                if repetitions[name] <= MAX_REPETITIONS:
                    pending.append(name)
                elif name not in partials:  # an earlier doubtful answer is still usable
                    error = error or self._errors.invalid_output
                continue
            partials[name] = checked.value
            if checked.problem:
                repetitions[name] = repetitions.get(name, 0) + 1
                self._log.info("%s: doubtful answer %d", name, repetitions[name])
                if repetitions[name] <= MAX_REPETITIONS:
                    problems[name] = [checked.problem]
                    doubtful.append(name)

        if state["calls"] + len(pending) + len(doubtful) <= MAX_CALLS:
            pending += doubtful  # only if calls are left: a doubt is no reason to end with an error

        if error:
            pending = []  # no more calls; what is valid so far is kept
        return {"partials": partials, "problems": problems, "repetitions": repetitions, "answers": {},
                "pending": pending, "error": error}
