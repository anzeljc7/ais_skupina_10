import copy
import json
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))
from underwriting.registries import Registries  # noqa: E402


@pytest.fixture(scope="session")
def registries():
    return Registries()


@pytest.fixture(scope="session")
def test_set():
    return json.loads((ROOT.parent / "data" / "test_set.json").read_text(encoding="utf-8"))


@pytest.fixture()
def case(test_set):
    """Fresh copy of a clean MTPL + casco application (V04) that individual tests break."""
    return copy.deepcopy(next(c for c in test_set if c["id"] == "V04"))
