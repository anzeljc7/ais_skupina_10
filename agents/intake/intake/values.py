"""Checks that identifiers and dates the model extracted are really in the documents it read.

Only possible for groups whose documents are all text (vloga.txt, sporocilo.txt, PDFs with a text layer). For scans the
check cannot be done; the agent relies on the confidence the model reports. A value that is not in the text becomes
null, so it ends up in `missing` instead of in the case file (konkretizacija, 4.3: no VIN or registration that is not in
the documents).

The length of the VIN is checked for scans too: a model easily drops a character from a long number.
"""
from __future__ import annotations

import re
from datetime import date
from typing import Any

from intake.documents import Group, Image
from intake.schema import Extraction

CHECKED = ["vehicle.vin", "vehicle.registration", "vehicle.firstRegistration", "customer.birthDate",
           "customer.licenseDate"]
VIN_LENGTH = 17


def checkable(group: Group) -> bool:
    """True if every part of every document is text, so a value can be looked up."""
    return all(not isinstance(part, Image) for document in group.documents for part in document.parts)


def not_in_text(extraction: Extraction, group: Group) -> list[str]:
    """Checked fields whose value does not appear in the group's text."""
    text = "\n".join(document.text for document in group.documents)
    compact = _compact(text)
    return [path for path in CHECKED if (value := _value(extraction, path)) is not None
            and not _appears(value, compact)]


def vin_problem(extraction: Extraction) -> str | None:
    """What is wrong with the length of the VIN, as a line for the model; None if it is right or there is no VIN."""
    vin = _value(extraction, "vehicle.vin")
    if vin is None or (length := len(_compact(vin))) == VIN_LENGTH:
        return None
    return (f"vehicle.vin: {vin!r} has {length} characters, a VIN has {VIN_LENGTH}. Read it again character by character "
            "and count repeated characters; use null if you cannot read it with certainty")


def without(extraction: Extraction, paths: list[str]) -> Extraction:
    """A copy with the values at these paths set to null."""
    data = extraction.model_dump()
    for path in paths:
        section, field = path.split(".")
        data[section][field] = None
    return Extraction.model_validate(data)


def _appears(value: Any, compact_text: str) -> bool:
    if isinstance(value, date):
        return any(re.search(rf"(?<!\d){re.escape(form)}(?!\d)", compact_text) for form in _date_forms(value))
    return _compact(str(value)) in compact_text


def _compact(text: str) -> str:
    """Upper case without spaces and dashes: 'LJ 11-TAA' and 'lj11taa' are the same registration."""
    return re.sub(r"[\s\-–]", "", text).upper()


def _date_forms(value: date) -> list[str]:
    """How a date is written in Slovenian documents, without spaces: 3.2.1981, 03.02.1981, 1981-02-03 (as 19810203
    after dashes are removed), 3/2/1981."""
    d, m, y = value.day, value.month, value.year
    return [f"{d}.{m}.{y}", f"{d:02}.{m:02}.{y}", f"{d}.{m:02}.{y}", f"{d:02}.{m}.{y}", f"{y}{m:02}{d:02}",
            f"{d}/{m}/{y}", f"{d:02}/{m:02}/{y}"]


def _value(extraction: Extraction, path: str) -> Any:
    section, field = path.split(".")
    part = getattr(extraction, section)
    return None if part is None else getattr(part, field)
