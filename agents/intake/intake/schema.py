"""The extraction schema and the closed list of codes for missing data.

The schema is the one mcp-applications accepts (mcp-servers/applications/records.py), so the agent cannot produce data
the tool would refuse.
"""
from __future__ import annotations

from applications.records import Extraction

__all__ = ["DOCUMENT_CODES", "Extraction", "KASKO", "KEY_FIELDS", "MISSING_CODES", "PHOTO_CODES",
           "CERTIFICATE_FIELDS", "KASKO_FIELDS", "VIEWS"]

KASKO = "AO+KASKO"
VIEWS = ["spredaj", "zadaj", "levo", "desno", "stevec"]

# documents the customer has to submit; the codes are the ones in the test data (test-cases/data/test_set.json)
DOCUMENT_CODES = ["prometno_dovoljenje", "potrdilo"]
# the five views of the vehicle, required for casco only
PHOTO_CODES = [f"fotografija_{view}" for view in VIEWS]
# key fields (konkretizacija, C2), named by their path in the schema; missing if empty or unreadable
KEY_FIELDS = ["vehicle.vin", "vehicle.registration", "vehicle.make", "vehicle.model", "vehicle.firstRegistration",
              "vehicle.powerKw", "customer.birthDate", "customer.licenseDate", "insurance.type"]
# key fields of the claims certificate, checked only when a certificate was submitted
CERTIFICATE_FIELDS = ["certificate.premiumClass", "certificate.claims5Years"]
# casco also needs the mileage the customer states (the assessment compares it to the odometer)
KASKO_FIELDS = ["vehicle.km"]

MISSING_CODES = DOCUMENT_CODES + PHOTO_CODES + KEY_FIELDS + CERTIFICATE_FIELDS + KASKO_FIELDS
