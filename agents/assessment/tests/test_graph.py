"""The graph with a fake model and fake tools: comparisons, views, value, failures."""
from __future__ import annotations

import asyncio

import pytest
from conftest import APP, VARIABLES, FakeTools, ScriptedModel, document_id, exterior, odometer, photo, seen, submission

from assessment.graph import ERROR_INVALID_OUTPUT, ERROR_MODEL, ERROR_VALUE, build_graph, run
from assessment.model import ModelUnavailable
from assessment.schema import VehicleAssessment
from assessment.tools import ToolFailed

# what the stub returns as `assessment` (camunda/stubs/worker.py); the rules and the form read these keys
STUB_KEYS = {"photoRegistrationMatch", "kmDeviation", "damages", "missingViews", "condition", "value"}


def execute(tools: FakeTools | None = None, model: ScriptedModel | None = None, variables: dict = VARIABLES) -> dict:
    graph = build_graph(tools or FakeTools(), model or ScriptedModel(), value_pause_s=0)
    return asyncio.run(run(graph, APP, variables))


def failed(code: str) -> ToolFailed:
    return ToolFailed(f"oceni_vrednost: {code}: message", code=code)


def test_sound_vehicle():
    tools, model = FakeTools(), ScriptedModel()
    output = execute(tools, model)
    assessment = output["assessment"]

    assert STUB_KEYS <= set(assessment) and "error" not in output
    assert assessment["photoRegistrationMatch"] is True and assessment["readings"] == {"registration": "LJ 14-TAD", "km": 42300}
    assert assessment["kmDeviation"] == pytest.approx(300 / 42000)
    assert (assessment["damages"], assessment["missingViews"], assessment["condition"]) == ([], [], "dobro")
    assert assessment["value"] == 18600
    assert output["confidence"] == 0.9  # the lowest of both answers and of the intake agent
    assert [name for name, _ in model.calls] == ["zunanjost", "stevec"]
    (application_id, written), = tools.writes
    assert application_id == APP and VehicleAssessment.model_validate(written).value == 18600
    assert "surface" not in str(written)  # the description of a photo only helps the model


def test_value_is_asked_with_the_mileage_of_the_photo_even_if_it_differs_a_lot():
    """Like V21: the customer states 98.000 km, the odometer shows 148.000 km."""
    tools = FakeTools(vehicle={"registration": "LJ 14-TAD", "km": 98000}, value=13500)
    assessment = execute(tools, ScriptedModel(stevec=odometer(148000)))["assessment"]
    assert tools.estimates == [("LJ 14-TAD", 148000, "dobro", "2026-11-16")]
    assert assessment["kmDeviation"] > 0.10 and assessment["value"] == 13500


def test_implausible_mileage_is_read_again():
    """A zero too many would change the value of the vehicle."""
    model = ScriptedModel(stevec=[odometer(1480000), odometer(148000)])
    tools = FakeTools()
    assert execute(tools, model)["assessment"]["readings"]["km"] == 148000 and tools.estimates[0][1] == 148000
    assert [name for name, _ in model.calls] == ["zunanjost", "stevec", "stevec"] and "km" in model.calls[2][1][0]

    # if it stays, the technician gets the application: the reading differs from the stated mileage (N6)
    model = ScriptedModel(stevec=odometer(1480000))
    output = execute(model=model)
    assert output["assessment"]["kmDeviation"] > 0.10 and "error" not in output and len(model.calls) == 4


def test_confidence_of_the_intake_agent_is_kept_if_lower():
    assert execute(variables=VARIABLES | {"confidence": 0.4})["confidence"] == 0.4
    assert execute(variables=VARIABLES | {"confidence": 0.0})["confidence"] == 0.0
    assert execute(variables={k: v for k, v in VARIABLES.items() if k != "confidence"})["confidence"] == 0.9


def test_application_date_is_required():
    with pytest.raises(ValueError, match="applicationDate"):
        execute(variables={"applicationId": APP})


# --- registration ---

@pytest.mark.parametrize("plate", ["LJ 14-TAD", "lj14tad", "LJ-14 TAD"])
def test_spelling_of_the_plate_does_not_count(plate):
    model = ScriptedModel(exterior(seen(1, "spredaj", plate), seen(2, "zadaj", "LJ 14-TAD"), seen(3, "stran"), seen(4, "stran")))
    assert execute(model=model)["assessment"]["photoRegistrationMatch"] is True
    assert len(model.calls) == 2


def test_another_plate_is_a_mismatch():
    model = ScriptedModel(exterior(seen(1, "spredaj", "KP 99-ABC"), seen(2, "zadaj", "KP 99-ABC"), seen(3, "stran"), seen(4, "stran")))
    assessment = execute(model=model)["assessment"]
    assert assessment["photoRegistrationMatch"] is False and assessment["readings"]["registration"] == "KP 99-ABC"
    assert assessment["value"] == 18600  # of the vehicle in the application


def test_different_plates_are_read_again_without_telling_the_expected_one():
    different = exterior(seen(1, "spredaj", "LJ 14-TAD"), seen(2, "zadaj", "LJ 14-TAO"), seen(3, "stran"), seen(4, "stran"))
    model = ScriptedModel([different, exterior()])
    assert execute(model=model)["assessment"]["photoRegistrationMatch"] is True
    (problem,) = model.calls[2][1]
    assert model.calls[2][0] == "zunanjost" and "different registrations" in problem and "TAD" not in problem

    model = ScriptedModel(different)
    output = execute(model=model)
    assert output["assessment"]["photoRegistrationMatch"] is False and "error" not in output
    assert output["assessment"]["readings"]["registration"] == "LJ 14-TAO"
    assert len(model.calls) == 4


def test_no_legible_plate_makes_front_and_rear_unusable():
    """Otherwise an unconfirmed vehicle would have no flag."""
    model = ScriptedModel(exterior(seen(1, "spredaj"), seen(2, "zadaj", " "), seen(3, "stran"), seen(4, "stran")))
    tools = FakeTools()
    assessment = execute(tools, model)["assessment"]
    assert assessment["photoRegistrationMatch"] is None
    assert assessment["missingViews"] == ["spredaj", "zadaj"]


# --- views ---

def test_missing_and_unusable_views_are_stored_apart_and_joined_for_the_rules():
    blocks = submission(photo("spredaj"), photo("levo"), photo("desno"), photo("stevec"))
    model = ScriptedModel(exterior(seen(1, "spredaj", "LJ 14-TAD"), seen(2, "stran", usable=False), seen(3, "stran")))
    tools = FakeTools(blocks)
    output = execute(tools, model)
    assert output["assessment"]["missingViews"] == ["zadaj", "levo"]
    assert (tools.writes[0][1]["missingViews"], tools.writes[0][1]["unusableViews"]) == (["zadaj"], ["levo"])


def test_photo_that_shows_another_view_does_not_count():
    model = ScriptedModel(exterior(seen(1, "spredaj", "LJ 14-TAD"), seen(2, "spredaj", "LJ 14-TAD"), seen(3, "stran"), seen(4, "stran")))
    assert execute(model=model)["assessment"]["missingViews"] == ["zadaj"]


def test_view_sent_again_is_usable_if_any_photo_is_and_damage_on_the_first_one_stays():
    blocks = submission(photo("spredaj"), photo("zadaj"), photo("levo"), photo("levo", 2), photo("desno"), photo("stevec"))
    damage = {"photo": 3, "part": "pokrov motorja", "type": "udrtina", "severity": "srednja"}
    model = ScriptedModel(exterior(seen(1, "spredaj", "LJ 14-TAD"), seen(2, "zadaj"), seen(3, "stran"),
                                   seen(4, "stran", usable=False), seen(5, "stran"), damages=[damage]))
    assessment = execute(FakeTools(blocks), model)["assessment"]
    assert assessment["missingViews"] == []
    assert assessment["damages"] == [{"part": "pokrov motorja", "type": "udrtina", "severity": "srednja",
                                      "documentId": document_id("levo")}]


def test_unreadable_file_is_an_unusable_view_and_is_not_sent_to_the_model():
    blocks = submission(photo("spredaj"), photo("zadaj"), photo("levo"), photo("desno"), photo("stevec", unreadable=True))
    tools, model = FakeTools(blocks), ScriptedModel()
    assessment = execute(tools, model)["assessment"]
    assert [name for name, _ in model.calls] == ["zunanjost"]
    assert assessment["missingViews"] == ["stevec"] and assessment["value"] is None and tools.estimates == []


def test_no_usable_photo_outside_means_no_condition_and_no_value():
    unusable = [seen(n, "drugo", usable=False) for n in (1, 2, 3, 4)]
    tools = FakeTools()
    assessment = execute(tools, ScriptedModel(exterior(*unusable, condition="dobro")))["assessment"]
    assert assessment["condition"] is None and assessment["value"] is None
    assert assessment["missingViews"] == ["spredaj", "zadaj", "levo", "desno"] and tools.estimates == []


def test_without_any_photo_the_model_is_not_called():
    tools, model = FakeTools([submission()[0]]), ScriptedModel()
    tools.blocks[0].text = '{"missingPhotoViews": ["spredaj", "zadaj", "levo", "desno", "stevec"]}'
    output = execute(tools, model)
    assert model.calls == [] and len(output["assessment"]["missingViews"]) == 5 and output["confidence"] == 0.0


# --- mileage ---

@pytest.mark.parametrize(("stated", "read", "deviation"), [(100_000, 110_000, 0.1), (0, 0, 0.0), (0, 5, 1.0), (None, 5, None)])
def test_deviation_of_the_mileage(stated, read, deviation):
    tools = FakeTools(vehicle={"registration": "LJ 14-TAD", "km": stated})
    assert execute(tools, ScriptedModel(stevec=odometer(read)))["assessment"]["kmDeviation"] == deviation


@pytest.mark.parametrize("answer", [odometer(None), odometer(42300, usable=False)])
def test_illegible_odometer_is_an_unusable_view(answer):
    assessment = execute(model=ScriptedModel(stevec=answer))["assessment"]
    assert assessment["missingViews"] == ["stevec"]
    assert (assessment["readings"]["km"], assessment["kmDeviation"], assessment["value"]) == (None, None, None)


def test_the_latest_odometer_photo_counts():
    blocks = submission(*(photo(v) for v in ("spredaj", "zadaj", "levo", "desno")), photo("stevec"), photo("stevec", 1))
    answer = {"photos": [{"photo": 1, "usable": True, "km": 42000}, {"photo": 2, "usable": True, "km": 42300}], "confidence": 1}
    assert execute(FakeTools(blocks), ScriptedModel(stevec=answer))["assessment"]["readings"]["km"] == 42300


# --- value ---

def test_registry_that_answers_on_the_third_attempt():
    tools = FakeTools(value=[failed("REGISTRY_UNAVAILABLE"), failed("REGISTRY_UNAVAILABLE"), 18600])
    output = execute(tools)
    assert output["assessment"]["value"] == 18600 and "error" not in output and len(tools.estimates) == 3


@pytest.mark.parametrize(("code", "attempts"), [("REGISTRY_UNAVAILABLE", 3), ("MODEL_NOT_IN_CATALOG", 1)])
def test_no_value_from_the_catalog_is_an_error_for_the_technician(code, attempts):
    tools = FakeTools(value=failed(code))
    output = execute(tools)
    assert output["error"] == ERROR_VALUE and len(tools.estimates) == attempts
    assert output["assessment"]["value"] is None and output["assessment"]["condition"] == "dobro"  # the rest is kept
    assert len(tools.writes) == 1


def test_vehicle_not_in_the_register_is_no_error_of_the_agent():
    output = execute(FakeTools(value=failed("VEHICLE_NOT_FOUND")))
    assert output["assessment"]["value"] is None and "error" not in output


def test_without_the_registration_in_the_application_there_is_no_value():
    tools = FakeTools(vehicle={"registration": None, "km": 42000})
    assessment = execute(tools)["assessment"]
    assert assessment["value"] is None and assessment["photoRegistrationMatch"] is None and tools.estimates == []


# --- answers of the model ---

@pytest.mark.parametrize(("invalid", "problem"), [
    ({"confidence": 7}, "photos"),
    ("Vozilo je v dobrem stanju.", "Input should be"),
    (exterior(condition="odlično"), "condition"),
    (exterior(condition=None), "condition: required"),
    (exterior(seen(1, "spredaj", "LJ 14-TAD")), "one entry is needed for each"),
    (exterior(damages=[{"photo": 9, "part": "vrata", "type": "praska", "severity": "lažja"}]), "no photo 9"),
    (exterior(value=60000), "value")])
def test_invalid_answer_is_asked_again_with_the_problems(invalid, problem):
    model = ScriptedModel([invalid, exterior()])
    output = execute(model=model)
    assert output["assessment"]["value"] == 18600
    assert [name for name, _ in model.calls] == ["zunanjost", "stevec", "zunanjost"]
    assert problem in " ".join(model.calls[2][1])


def test_invalid_answer_after_two_repetitions_is_an_error_without_an_assessment():
    tools, model = FakeTools(), ScriptedModel({"confidence": 7})
    assert execute(tools, model) == {"assessment": None, "error": ERROR_INVALID_OUTPUT}
    assert len(model.calls) == 4 and tools.writes == [] and tools.estimates == []


def test_never_more_than_six_calls():
    model = ScriptedModel("x", "x")
    assert execute(model=model) == {"assessment": None, "error": ERROR_INVALID_OUTPUT}
    assert len(model.calls) == 6


def test_unreachable_model_is_an_error_for_the_technician():
    assert execute(model=ScriptedModel(stevec=ModelUnavailable("down"))) == {"assessment": None, "error": ERROR_MODEL}
