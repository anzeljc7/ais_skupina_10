"""Does an answer of the model make sense by itself? Nothing here knows what the customer stated.

An invalid answer raises ValidationError (it does not fit the schema) or InvalidAnswer (it does not fit the photos).
A doubtful one is returned with a problem: it is asked again, but the last one counts even if the doubt stays.
"""
from __future__ import annotations

from typing import Any

from agent_common.rounds import Checked, InvalidAnswer
from agent_common.values import compact

from assessment.photos import ODOMETER, Group
from assessment.schema import Exterior, ExteriorPhoto, Odometer, OdometerPhoto

# a reading above this is read again: the model sometimes adds a zero (148.000 km as 1480000)
MAX_PLAUSIBLE_KM = 1_000_000


def check_answer(group: Group, answer: Any) -> Checked:
    if group.name == ODOMETER:
        return _check_odometer(group, answer)
    return _check_exterior(group, answer)


def _check_odometer(group: Group, answer: Any) -> Checked:
    odometer = Odometer.model_validate(answer)
    if problems := _photo_problems(group, odometer.photos):
        raise InvalidAnswer(problems)
    return Checked(odometer, _mileage_doubt(odometer))


def _check_exterior(group: Group, answer: Any) -> Checked:
    exterior = Exterior.model_validate(answer)
    problems = _photo_problems(group, exterior.photos)

    numbers = [photo.number for photo in group.photos]
    for damage in exterior.damages:
        if damage.photo not in numbers:
            problems.append(f"damages: there is no photo {damage.photo}")

    if exterior.condition is None and any(photo.usable for photo in exterior.photos):
        problems.append("condition: required, because at least one photo is usable")

    if problems:
        raise InvalidAnswer(problems)
    return Checked(exterior, _plate_doubt(exterior))


def _photo_problems(group: Group, entries: list[ExteriorPhoto] | list[OdometerPhoto]) -> list[str]:
    """The answer needs exactly one entry for every photo."""
    expected = [photo.number for photo in group.photos]
    reported = sorted(entry.photo for entry in entries)
    if reported == expected:
        return []
    return [f"photos: one entry is needed for each of the photos {expected}, got {reported}"]


def _plate_doubt(exterior: Exterior) -> str | None:
    """Photos of one vehicle show one plate. The model is not told the one in the application."""
    different = {compact(plate) for plate in legible_plates(exterior)}
    if len(different) <= 1:
        return None
    return ("photos.registration: the photos show different registrations. Read each plate again character by "
            "character; keep them different if they really are")


def _mileage_doubt(odometer: Odometer) -> str | None:
    if all(photo.km is None or photo.km <= MAX_PLAUSIBLE_KM for photo in odometer.photos):
        return None
    return "photos.km: more than a car drives. Read the odometer again digit by digit and count the zeros"


def legible_plates(exterior: Exterior) -> list[str]:
    return [photo.registration for photo in exterior.photos
            if photo.usable and photo.registration and photo.registration.strip()]
