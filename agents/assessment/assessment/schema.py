"""What the model fills from the photos, and the record the agent stores.

The model names photos by their number in the message, never by document id. It has no field for the value of the
vehicle, for a comparison with the application or for a flag: those are set by code.
"""
from __future__ import annotations

from typing import Annotated, Literal

from applications.records import Condition, Damage, Readings, VehicleAssessment
from pydantic import BaseModel, ConfigDict, Field

__all__ = ["Condition", "Damage", "Exterior", "Odometer", "Readings", "VehicleAssessment"]

PhotoNumber = Annotated[int, Field(description="Number of the photo in the message")]
# only about what the model reports, so that a view it cannot use does not also lower the confidence
Confidence = Annotated[float, Field(ge=0, le=1, description="Lowest confidence in the values you filled, 0 to 1")]


class Seen(BaseModel):
    model_config = ConfigDict(extra="forbid")


class ExteriorPhoto(Seen):
    photo: PhotoNumber
    # comes first and is not stored: the model finds clearly more damage when it describes every photo before it decides
    surface: Annotated[str, Field(description=(
        "What an intact vehicle would not have on its panels, bumpers, lamps, windows and wheels, and where; "
        "'nothing' if there is nothing"))]
    shows: Annotated[Literal["spredaj", "zadaj", "stran", "drugo"], Field(
        description="What the photo really shows: front, rear or side of a vehicle, or something else")]
    usable: Annotated[bool, Field(description="Sharp, bright and complete enough to judge this part of the vehicle")]
    registration: Annotated[str | None, Field(
        max_length=20, description="Registration plate of the vehicle; null if not visible or not fully legible")] = None


class SeenDamage(Seen):
    photo: PhotoNumber
    part: Annotated[str, Field(min_length=1, max_length=60, description="Damaged part, in Slovenian")]
    type: Literal["praska", "udrtina", "razpoka", "odlomljen del", "druga poškodba"]
    severity: Literal["lažja", "srednja", "hujša"]


class Exterior(Seen):
    photos: Annotated[list[ExteriorPhoto], Field(description="One entry for every photo")]
    damages: Annotated[list[SeenDamage], Field(description="Every damage once; empty if there is none")]
    condition: Annotated[Condition | None, Field(description="Null only if no photo is usable")] = None
    confidence: Confidence


class OdometerPhoto(Seen):
    photo: PhotoNumber
    usable: Annotated[bool, Field(description="Shows an odometer whose every digit is legible")]
    km: Annotated[int | None, Field(ge=0, le=5_000_000, description="Total mileage; null if not legible")] = None


class Odometer(Seen):
    photos: Annotated[list[OdometerPhoto], Field(description="One entry for every photo")]
    confidence: Confidence
