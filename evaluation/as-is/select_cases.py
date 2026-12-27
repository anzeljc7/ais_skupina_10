"""Pick the manual evaluation subset without inspecting answer keys."""
from pathlib import Path
from random import SystemRandom

ROOT = Path(__file__).resolve().parents[2]
DOCS = ROOT / "test-documents"
DATA = ROOT / "test-cases" / "data"
GROUPS = ((1, 8), (9, 14), (15, 22), (23, 29), (30, 33), (34, 36))


def available(split):
    return sorted(p.name for p in (DOCS / split).glob("V[0-9][0-9]") if (p / "submission").is_dir())


def select_cases(rng=None):
    rng = rng or SystemRandom()
    pool = available("held-out")
    chosen = []
    for low, high in GROUPS:
        chosen.extend(rng.sample([c for c in pool if low <= int(c[1:]) <= high], 2))
    rng.shuffle(chosen)
    return chosen
