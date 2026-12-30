"""Small checks of what a model returned."""
from __future__ import annotations

import re

from pydantic import ValidationError


def compact(text: str) -> str:
    """Upper case without spaces and dashes: 'LJ 11-TAA' and 'lj11taa' are the same registration."""
    return re.sub(r"[\s\-–]", "", text).upper()


def problem_lines(error: ValidationError) -> list[str]:
    """Validation errors as short lines for the model, e.g. 'vehicle.powerKw: Input should be greater than 0'."""
    return [f"{'.'.join(map(str, e['loc']))}: {e['msg']}" for e in error.errors()]
