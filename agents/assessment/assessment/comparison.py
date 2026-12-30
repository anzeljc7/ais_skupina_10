"""What the model saw on the photos, compared with what the customer stated in the application.

The result holds facts only; the rules in Camunda decide which of them is a flag (N5 plate, N6 mileage, Z2 views).
"""
from __future__ import annotations

from typing import Any

from agent_common.values import compact

from assessment.checks import legible_plates
from assessment.photos import EXTERIOR, ODOMETER, VIEWS, Photos
from assessment.schema import Condition, Damage, Exterior, Odometer, Readings, VehicleAssessment

# what a usable photo of a view has to show; the two sides are not told apart
SHOWS = {"spredaj": "spredaj", "zadaj": "zadaj", "levo": "stran", "desno": "stran"}


def compare(submitted: Photos, answers: dict[str, Any], stated_registration: str | None,
            stated_km: int | None) -> VehicleAssessment:
    """The assessment without the value. answers holds the valid answer per group; a group without a readable photo has
    none."""
    exterior: Exterior | None = answers.get(EXTERIOR)
    odometer: Odometer | None = answers.get(ODOMETER)

    plate, plate_matches = _plate(exterior, stated_registration)
    odometer_km = _odometer_km(submitted, odometer)

    usable = _usable_exterior_views(submitted, exterior)
    if odometer_km is not None:
        usable.add("stevec")

    return VehicleAssessment(
        readings=Readings(registration=plate, km=odometer_km),
        damages=_damages(submitted, exterior),
        condition=_condition(exterior),
        missingViews=submitted.missing_views,
        unusableViews=[view for view in VIEWS if view not in usable and view not in submitted.missing_views],
        photoRegistrationMatch=plate_matches,
        kmDeviation=_deviation(odometer_km, stated_km),
        confidence=min((answer.confidence for answer in answers.values()), default=0.0))


def _plate(exterior: Exterior | None, stated: str | None) -> tuple[str | None, bool | None]:
    """(plate as read, does it match the application). One plate that differs is enough for a mismatch (N5)."""
    plates = legible_plates(exterior) if exterior else []
    if not plates:
        return None, None
    if stated is None:
        return plates[0], None
    for plate in plates:
        if compact(plate) != compact(stated):
            return plate, False
    return plates[0], True


def _odometer_km(submitted: Photos, odometer: Odometer | None) -> int | None:
    """The reading of the latest photo that can be used."""
    if odometer is None:
        return None
    legible = [photo for photo in odometer.photos if photo.usable and photo.km is not None]
    if not legible:
        return None
    round_of = {photo.number: photo.document.round for photo in submitted.groups[ODOMETER].photos}
    latest = max(legible, key=lambda photo: (round_of[photo.photo], photo.photo))
    return latest.km


def _deviation(odometer_km: int | None, stated_km: int | None) -> float | None:
    """Share of the stated mileage by which the odometer differs from it (N6 above 10 %)."""
    if odometer_km is None or stated_km is None:
        return None
    if stated_km == 0:
        return 0.0 if odometer_km == 0 else 1.0
    return abs(odometer_km - stated_km) / stated_km


def _usable_exterior_views(submitted: Photos, exterior: Exterior | None) -> set[str]:
    """Outside views with at least one photo that can be used and shows what it should."""
    if exterior is None:
        return set()
    submitted_as = {photo.number: photo.view for photo in submitted.groups[EXTERIOR].photos}
    usable = set()
    for photo in exterior.photos:
        view = submitted_as[photo.photo]
        if photo.usable and photo.shows == SHOWS[view]:
            usable.add(view)
    if not legible_plates(exterior):
        usable -= {"spredaj", "zadaj"}  # no plate was read, so the vehicle cannot be confirmed (Z2)
    return usable


def _condition(exterior: Exterior | None) -> Condition | None:
    """A condition the model gives although it could use no photo is a guess."""
    if exterior is None or not any(photo.usable for photo in exterior.photos):
        return None
    return exterior.condition


def _damages(submitted: Photos, exterior: Exterior | None) -> list[Damage]:
    """The model names a photo by its number, the record by the id of its document."""
    if exterior is None:
        return []
    document_id = {photo.number: photo.document.id for photo in submitted.groups[EXTERIOR].photos}
    return [Damage(part=damage.part, type=damage.type, severity=damage.severity, documentId=document_id[damage.photo])
            for damage in exterior.damages]
