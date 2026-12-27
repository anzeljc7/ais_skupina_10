"""The check that identifiers and dates are in the text, alone and in the graph."""
from __future__ import annotations

import asyncio

import pytest
from conftest import APP, PROMETNO_TEXT, VLOGA_TEXT, FakeTools, ScriptedModel, ao_submission, doc, image, submission

from intake import values
from intake.documents import Document, Group
from intake.graph import build_graph, run
from intake.schema import Extraction


def group(*texts: str) -> Group:
    return Group("vloga", [Document(f"d{i}", "vloga", 0, parts=[t]) for i, t in enumerate(texts)])


def extraction(**sections) -> Extraction:
    return Extraction.model_validate(sections | {"missing": [], "confidence": 0.9})


@pytest.mark.parametrize("text", ["rojena 3. 2. 1981", "rojena 03.02.1981", "rojena 3.2.1981", "rojena 1981-02-03",
                                  "rojena 3/2/1981"])
def test_dates_in_the_ways_they_are_written(text):
    assert values.not_in_text(extraction(customer={"birthDate": "1981-02-03"}), group(text)) == []


def test_a_date_inside_another_date_does_not_count():
    assert values.not_in_text(extraction(customer={"birthDate": "1981-02-03"}), group("rojena 13. 2. 1981")) == [
        "customer.birthDate"]


@pytest.mark.parametrize("written", ["LJ 11-TAA", "LJ11TAA", "lj 11 taa"])
def test_registration_ignores_spaces_dashes_and_case(written):
    assert values.not_in_text(extraction(vehicle={"registration": written}), group(PROMETNO_TEXT)) == []


def test_invented_identifiers_are_found():
    found = extraction(vehicle={"vin": "SIM00000000000002", "registration": "LJ 11-TAB",
                                "firstRegistration": "2019-06-10"})
    assert values.not_in_text(found, group(PROMETNO_TEXT)) == ["vehicle.vin", "vehicle.registration"]


def test_other_fields_are_not_checked():
    assert values.not_in_text(extraction(vehicle={"make": "Tesla", "powerKw": 999}), group(PROMETNO_TEXT)) == []


def test_text_from_several_documents_counts():
    found = extraction(customer={"licenseDate": "1999-05-20"})
    assert values.not_in_text(found, group("Spoštovani,", "izpit opravljen 20. 5. 1999")) == []


def test_scans_cannot_be_checked():
    scanned = Group("potrdilo", [Document("d", "potrdilo_o_skodnem_dogajanju", 0, parts=["stran 1", values.Image("x", "image/png")])])
    assert not values.checkable(scanned) and values.checkable(group("besedilo"))


def test_without_sets_only_the_named_values_to_null():
    found = extraction(vehicle={"vin": "X", "make": "Renault"})
    assert values.without(found, ["vehicle.vin"]).vehicle.model_dump(exclude_none=True) == {"make": "Renault"}


# --- in the graph ---

def execute(blocks: list, answers: dict) -> tuple[dict, ScriptedModel]:
    model = ScriptedModel(answers)
    return asyncio.run(run(build_graph(FakeTools(blocks), model), APP)), model


PROMETNO = {"vehicle": {"registration": "LJ 11-TAA", "vin": "SIM00000000000001", "make": "RENAULT", "model": "CLIO",
                        "firstRegistration": "2019-06-10", "powerKw": 55}, "missing": [], "confidence": 0.95}
VLOGA = {"customer": {"name": "Ana Novak", "birthDate": "1981-02-03", "licenseDate": "1999-05-20"},
         "vehicle": {"registration": "LJ 11-TAA", "make": "Renault", "model": "Clio"}, "insurance": {"type": "AO"},
         "missing": [], "confidence": 0.95}
POTRDILO = {"certificate": {"premiumClass": 8, "claims5Years": 0, "foreign": False}, "missing": [], "confidence": 0.9}


def test_invented_vin_becomes_missing_and_is_not_written():
    invented = PROMETNO | {"vehicle": PROMETNO["vehicle"] | {"vin": "WVWZZZ1KZAW000001"}}
    output, _ = execute(ao_submission(), {"vloga": [VLOGA], "prometno_dovoljenje": [invented], "potrdilo": [POTRDILO]})
    assert output["application"]["vehicle"]["vin"] is None
    assert output["missing"] == ["vehicle.vin"]


def test_a_value_from_the_application_text_must_be_in_the_application_text():
    # the application does not state the VIN; the model takes it from nowhere
    vloga = VLOGA | {"vehicle": VLOGA["vehicle"] | {"vin": "SIM00000000000099"}}
    blocks = submission(doc("v", "vloga", VLOGA_TEXT), doc("p", "prometno_dovoljenje", PROMETNO_TEXT.replace(
        "E Identifikacijska številka (VIN) SIM00000000000001", "")))
    output, _ = execute(blocks, {"vloga": [vloga], "prometno_dovoljenje": [PROMETNO | {
        "vehicle": PROMETNO["vehicle"] | {"vin": None}}]})
    assert output["application"]["vehicle"]["vin"] is None and "vehicle.vin" in output["missing"]


def test_values_read_from_scans_are_kept():
    blocks = submission(doc("v", "vloga", VLOGA_TEXT), doc("p", "prometno_dovoljenje", image()))
    output, _ = execute(blocks, {"vloga": [VLOGA], "prometno_dovoljenje": [PROMETNO]})
    assert output["application"]["vehicle"]["vin"] == "SIM00000000000001"
    assert output["missing"] == []


def test_tokens_are_counted_and_logged_per_application(caplog):
    caplog.set_level("INFO", logger="agent-intake")
    execute(ao_submission(), {"vloga": [VLOGA], "prometno_dovoljenje": [PROMETNO], "potrdilo": [POTRDILO]})
    assert f"application {APP}: 3 model calls, 300 input and 30 output tokens" in caplog.text


# --- length of the VIN ---

SHORT_VIN = PROMETNO | {"vehicle": PROMETNO["vehicle"] | {"vin": "SIM0000000000001"}}


def scanned_submission() -> list:
    return submission(doc("v", "vloga", VLOGA_TEXT), doc("p", "prometno_dovoljenje", image()))


@pytest.mark.parametrize(("vin", "wrong"), [("SIM00000000000001", False), ("SIM 0000 0000 0000 01", False), (None, False),
                                            ("SIM0000000000001", True), ("SIM000000000000001", True)])
def test_a_vin_has_17_characters(vin, wrong):
    assert (values.vin_problem(extraction(vehicle={"vin": vin})) is not None) == wrong


def test_short_vin_from_a_scan_is_asked_again():
    output, model = execute(scanned_submission(), {"vloga": [VLOGA], "prometno_dovoljenje": [SHORT_VIN, PROMETNO]})
    assert output["application"]["vehicle"]["vin"] == "SIM00000000000001"
    assert output["missing"] == [] and output["error"] is None
    name, problems = model.calls[-1]
    assert name == "prometno_dovoljenje" and "16 characters" in problems[0]


def test_vin_that_stays_short_is_missing_and_the_rest_is_kept():
    output, model = execute(scanned_submission(), {"vloga": [VLOGA], "prometno_dovoljenje": [SHORT_VIN] * 3})
    assert len(model.calls) == 4  # two groups and two repetitions
    assert output["application"]["vehicle"]["vin"] is None and output["application"]["vehicle"]["powerKw"] == 55
    assert output["missing"] == ["vehicle.vin"] and output["error"] is None


def test_invalid_answer_after_a_short_vin_keeps_the_earlier_one():
    output, _ = execute(scanned_submission(), {"vloga": [VLOGA], "prometno_dovoljenje": [SHORT_VIN, "no", "no"]})
    assert output["application"]["vehicle"]["powerKw"] == 55
    assert output["missing"] == ["vehicle.vin"] and output["error"] is None


def test_short_vin_does_not_use_up_the_budget():
    # the certificate needs all its repetitions; the VIN is asked again only while calls are left
    blocks = submission(doc("v", "vloga", VLOGA_TEXT), doc("p", "prometno_dovoljenje", image()),
                        doc("c", "potrdilo_o_skodnem_dogajanju", image()))
    output, model = execute(blocks, {"vloga": [VLOGA], "prometno_dovoljenje": [SHORT_VIN] * 3,
                                     "potrdilo": ["no", "no", POTRDILO]})
    assert len(model.calls) == 6 and output["error"] is None
    assert output["application"]["certificate"]["premiumClass"] == 8 and output["missing"] == ["vehicle.vin"]
