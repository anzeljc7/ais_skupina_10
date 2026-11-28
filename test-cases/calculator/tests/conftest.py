import copy
import json
import sys
from pathlib import Path

import pytest

KOREN = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(KOREN))
from sklepanje.registri import Registri  # noqa: E402


@pytest.fixture(scope="session")
def registri():
    return Registri()


@pytest.fixture(scope="session")
def zbirka():
    return json.loads((KOREN.parent / "data" / "testna_zbirka.json").read_text(encoding="utf-8"))


@pytest.fixture()
def primer(zbirka):
    """Sveža kopija čiste vloge AO + kasko (V04), ki jo testi posamično pokvarijo."""
    return copy.deepcopy(next(p for p in zbirka if p["id"] == "V04"))
