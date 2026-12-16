"""Records written by agents; mirrors services/src/Applications.Api/Contracts/RecordContracts.cs.

Null means the agent could not read the value. Unknown fields are refused here, because Applications would silently
ignore them and the data would be lost.
"""
from __future__ import annotations

from datetime import date
from typing import Annotated, Literal
from uuid import UUID

from pydantic import BaseModel, ConfigDict, Field

Confidence = Annotated[float, Field(ge=0, le=1, description="Lowest confidence in the values, 0 to 1")]
Condition = Literal["odlicno", "dobro", "slabse"]
View = Literal["spredaj", "zadaj", "levo", "desno", "stevec"]


class Record(BaseModel):
    model_config = ConfigDict(extra="forbid")


class Customer(Record):
    id: str | None = None
    name: str | None = None
    birthDate: date | None = None
    licenseDate: Annotated[date | None, Field(description="Date of the driving test, category B")] = None


class Vehicle(Record):
    registration: str | None = None
    vin: str | None = None
    make: str | None = None
    model: str | None = None
    firstRegistration: date | None = None
    powerKw: Annotated[int | None, Field(gt=0)] = None
    km: Annotated[int | None, Field(ge=0, description="Mileage the customer states")] = None


class Insurance(Record):
    type: Literal["AO", "AO+KASKO"] | None = None
    deductible: Annotated[int | None, Field(ge=0, description="Casco deductible in percent")] = None


class Certificate(Record):
    premiumClass: Annotated[int | None, Field(ge=1, le=20)] = None
    claims5Years: Annotated[int | None, Field(ge=0)] = None
    foreign: Annotated[bool | None, Field(description="Issued by a foreign insurer")] = None


class Extraction(Record):
    applicationDate: date | None = None
    customer: Customer | None = None
    vehicle: Vehicle | None = None
    insurance: Insurance | None = None
    certificate: Annotated[Certificate | None, Field(description="Claims history certificate; null if none was submitted")] = None
    missing: list[Annotated[str, Field(min_length=1)]] = Field(description="Data or documents that are missing; empty if complete")
    confidence: Confidence


class Readings(Record):
    registration: str | None = None
    km: Annotated[int | None, Field(ge=0)] = None


class Damage(Record):
    part: str = Field(min_length=1)
    type: str = Field(min_length=1)
    severity: str = Field(min_length=1)
    documentId: Annotated[UUID | None, Field(description="Photo on which the damage is visible")] = None


class VehicleAssessment(Record):
    readings: Annotated[Readings | None, Field(description="Registration and odometer as read from the photos")] = None
    damages: list[Damage]
    condition: Condition | None = None
    missingViews: list[View]
    unusableViews: list[View]
    value: Annotated[int | None, Field(ge=0, description="EUR, from oceni_vrednost; never an own estimate")] = None
    photoRegistrationMatch: bool | None = None
    kmDeviation: Annotated[float | None, Field(ge=0, description="Share by which the odometer differs from the application")] = None
    confidence: Confidence


class WriteResult(BaseModel):
    version: int
    changed: bool = Field(description="False if the same data was already stored")


class StoredExtraction(BaseModel):
    version: int
    data: Extraction
