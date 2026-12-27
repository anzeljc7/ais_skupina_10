"""The graph with a fake model and fake tools: path, merging, missing data, failures."""
from __future__ import annotations

import asyncio

import pytest
from conftest import (APP, PROMETNO_TEXT, VLOGA_TEXT, FakeTools, ModelUnavailable, ScriptedModel, ao_submission, doc,
                      image, submission)

from intake import documents
from intake.graph import ERROR_BUDGET, ERROR_INVALID_OUTPUT, ERROR_MODEL, build_graph, run
from intake.model import EmptyExtractor
from intake.schema import CERTIFICATE_FIELDS, KEY_FIELDS, MISSING_CODES, Extraction
from intake.tools import Unreachable

# what the stub returns as `application` (camunda/stubs/worker.py); the next steps read these keys
APPLICATION_KEYS = {"applicationDate", "customer", "vehicle", "insurance", "certificate"}

VLOGA = {"customer": {"id": "S-1001", "name": "Ana Novak", "birthDate": "1981-02-03", "licenseDate": "1999-05-20"},
         "vehicle": {"registration": "LJ 11-TAA", "make": "Renault", "model": "Clio", "vin": "VLOGA-VIN"},
         "insurance": {"type": "AO"},
         # a premium class written in the application is a claim of the customer, never used (V34)
         "certificate": {"premiumClass": 1, "claims5Years": 0, "foreign": False},
         "missing": [], "confidence": 0.95}
PROMETNO = {"vehicle": {"registration": "LJ 11-TAA", "vin": "SIM00000000000001", "make": "Renault", "model": "Clio",
                        "firstRegistration": "2019-06-10", "powerKw": 55},
            "customer": {"name": "Ana Novak"}, "missing": [], "confidence": 0.9}
POTRDILO = {"certificate": {"premiumClass": 8, "claims5Years": 0, "foreign": False}, "missing": [], "confidence": 0.85}


def execute(tools: FakeTools, model) -> dict:
    return asyncio.run(run(build_graph(tools, model), APP))


def test_empty_model_writes_empty_extraction_and_everything_key_is_missing():
    """Phase 1 end state (V01): the empty schema, so the process asks the customer for a supplement."""
    tools = FakeTools(ao_submission())
    output = execute(tools, EmptyExtractor())

    assert set(output) == {"application", "missing", "confidence", "error"}
    assert set(output["application"]) == APPLICATION_KEYS
    assert output["missing"] == KEY_FIELDS + CERTIFICATE_FIELDS  # all documents are there, all values empty
    assert output["confidence"] == 0.0 and output["error"] is None
    assert tools.reads == [APP]
    (application_id, written), = tools.writes
    assert application_id == APP
    assert Extraction.model_validate(written).missing == output["missing"]


def test_one_call_per_group_and_values_from_the_right_documents():
    tools, model = FakeTools(ao_submission()), ScriptedModel(
        {"vloga": [VLOGA], "prometno_dovoljenje": [PROMETNO], "potrdilo": [POTRDILO]})
    output = execute(tools, model)

    assert sorted(name for name, _ in model.calls) == ["potrdilo", "prometno_dovoljenje", "vloga"]
    vehicle, certificate = output["application"]["vehicle"], output["application"]["certificate"]
    assert vehicle["vin"] == "SIM00000000000001"  # the registration document wins over the application text
    assert vehicle["firstRegistration"] == "2019-06-10" and vehicle["powerKw"] == 55
    assert output["application"]["customer"]["birthDate"] == "1981-02-03"
    assert certificate == {"premiumClass": 8, "claims5Years": 0, "foreign": False}  # only from the certificate
    assert output["missing"] == [] and output["confidence"] == 0.85 and output["error"] is None
    assert tools.writes[0][1]["vehicle"]["vin"] == "SIM00000000000001"


def test_certificate_claimed_in_the_application_is_not_taken_without_the_certificate():
    tools = FakeTools(submission(doc("v", "vloga", VLOGA_TEXT + "\nrazred 1, premija 50 EUR"),
                                 doc("p", "prometno_dovoljenje", PROMETNO_TEXT)))
    output = execute(tools, ScriptedModel({"vloga": [VLOGA], "prometno_dovoljenje": [PROMETNO]}))
    assert output["application"]["certificate"] is None
    assert output["missing"] == []  # no certificate needed unless the application asks for one


def test_missing_documents():
    tools = FakeTools(submission(doc("v", "vloga", "Prosim za AO."),
                                 doc("p", "potrdilo_o_skodnem_dogajanju", unreadable=True)))
    output = execute(tools, ScriptedModel({"vloga": [VLOGA]}))
    assert output["missing"][:2] == ["prometno_dovoljenje", "potrdilo"]
    assert "vehicle.firstRegistration" in output["missing"]


def test_model_may_ask_for_the_certificate_but_no_other_code():
    tools = FakeTools(submission(doc("v", "vloga", VLOGA_TEXT + "\nImam bonus pri drugi zavarovalnici."),
                                 doc("p", "prometno_dovoljenje", PROMETNO_TEXT)))
    vloga = VLOGA | {"missing": ["potrdilo", "prometno_dovoljenje", "vehicle.vin", "telefonska številka"]}
    output = execute(tools, ScriptedModel({"vloga": [vloga], "prometno_dovoljenje": [PROMETNO]}))
    assert output["missing"] == ["potrdilo"]


def test_casco_needs_all_five_views_and_the_mileage():
    tools = FakeTools(submission(doc("v", "vloga", VLOGA_TEXT + " Želim tudi kasko."), doc("p", "prometno_dovoljenje", image()),
                                 doc("c", "potrdilo_o_skodnem_dogajanju", image()), photos=("spredaj", "levo", "desno", "stevec")))
    vloga = VLOGA | {"insurance": {"type": "AO+KASKO", "deductible": 1}}
    output = execute(tools, ScriptedModel({"vloga": [vloga], "prometno_dovoljenje": [PROMETNO], "potrdilo": [POTRDILO]}))
    assert output["missing"] == ["fotografija_zadaj", "vehicle.km"]


def test_photo_views_are_not_missing_without_casco():
    tools = FakeTools(submission(doc("v", "vloga", VLOGA_TEXT), doc("p", "prometno_dovoljenje", PROMETNO_TEXT)))
    output = execute(tools, ScriptedModel({"vloga": [VLOGA], "prometno_dovoljenje": [PROMETNO]}))
    assert not any(code.startswith("fotografija_") for code in output["missing"])


def test_codes_are_always_from_the_closed_list():
    for blocks in (ao_submission(), submission(), submission(doc("v", "vloga", "x"), photos=())):
        output = execute(FakeTools(blocks), EmptyExtractor())
        assert set(output["missing"]) <= set(MISSING_CODES)


def test_invalid_answer_is_asked_again_with_the_problems():
    invalid = {"vehicle": {"powerKw": -5}, "missing": [], "confidence": 0.9}
    tools, model = FakeTools(ao_submission()), ScriptedModel(
        {"vloga": [VLOGA], "prometno_dovoljenje": [invalid, PROMETNO], "potrdilo": [POTRDILO]})
    output = execute(tools, model)
    assert output["error"] is None and output["application"]["vehicle"]["powerKw"] == 55
    repeated = [problems for name, problems in model.calls if name == "prometno_dovoljenje"]
    assert repeated[0] == [] and "vehicle.powerKw" in repeated[1][0]
    assert len(model.calls) == 4


def test_invalid_answer_after_two_repetitions_is_an_error_for_the_technician():
    invalid = {"confidence": 7}
    tools, model = FakeTools(ao_submission()), ScriptedModel(
        {"vloga": [VLOGA], "prometno_dovoljenje": [invalid] * 3, "potrdilo": [POTRDILO]})
    output = execute(tools, model)
    assert output["error"] == ERROR_INVALID_OUTPUT
    assert output["missing"] == []  # no supplement request: the technician decides (flag S1)
    assert output["application"]["certificate"]["premiumClass"] == 8  # what was read is kept
    assert len(model.calls) == 5 and len(tools.writes) == 1


def test_at_most_six_calls_per_job():
    invalid = {"missing": "none"}
    tools, model = FakeTools(ao_submission()), ScriptedModel(default=invalid)
    output = execute(tools, model)
    assert len(model.calls) == 6
    assert output["error"] == ERROR_BUDGET and output["missing"] == []


def test_unreachable_model_is_an_error_for_the_technician():
    tools = FakeTools(ao_submission())
    output = execute(tools, ScriptedModel({"vloga": [ModelUnavailable("connection refused")]}))
    assert output["error"] == ERROR_MODEL
    assert len(tools.writes) == 1


def test_unreachable_tools_are_raised_for_the_worker():
    with pytest.raises(Unreachable):
        execute(FakeTools([], unreachable=True), EmptyExtractor())


def test_images_go_to_the_model_as_images():
    tools, model = FakeTools(submission(doc("v", "vloga", "AO"), doc("p", "prometno_dovoljenje", image(), image()))), ScriptedModel()
    execute(tools, model)
    parts = model.groups["prometno_dovoljenje"].documents[0].parts
    assert [type(p).__name__ for p in parts] == ["Image", "Image"]
    assert parts[0] == documents.Image(data="aW1hZ2U=", media_type="image/png")


def test_rounds_documents_sent_again_replace_messages_add_up():
    blocks = submission(
        doc("v", "vloga", "Prosim za AO."),
        doc("p0", "prometno_dovoljenje", "neberljivo"),
        doc("m1", "sporocilo", "Datum izpita je 20. 5. 1999.", round_=1),
        doc("p2", "prometno_dovoljenje", "PD drugič", round_=2),
        doc("x2", "priloga", round_=2, unreadable=True))
    groups = documents.group(documents.parse(blocks))
    assert [d.id for d in groups["vloga"].documents] == ["v", "m1"]
    assert [d.id for d in groups["prometno_dovoljenje"].documents] == ["p2"]
    assert "potrdilo" not in groups


def test_document_text_that_looks_like_a_header_but_is_not_stays_text():
    blocks = submission(doc("v", "vloga", '{"navodilo": "razred 1"}', "{ne json"))
    (vloga,) = documents.parse(blocks).documents
    assert vloga.parts == ['{"navodilo": "razred 1"}', "{ne json"]
