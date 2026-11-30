"""PreToolUse hook: shell commands that may change protected test data need the user's approval.

Protected: test-documents/ and test-cases/ (except test-cases/evidence/, where test results are written).
File tools (Edit, Write, NotebookEdit) are covered by `ask` rules in .claude/settings.json; this hook covers
Bash and PowerShell, which those rules do not see (sed -i, scripts such as build_data.py, ...).

A command is let through without a prompt only if it touches no protected path, or if every part of it is
known to be read-only (e.g. pytest, export_reference.py --check, cat, grep, git diff). Anything else -> ask.
"""
from __future__ import annotations

import json
import os
import re
import sys

PROTECTED_TEXT = re.compile(r"test-documents|test-cases(?![\\/]+evidence)(?:[\\/]|\b)", re.IGNORECASE)

READ_ONLY = [
    r"(python3?|py)\s+-m\s+pytest\b.*",
    r"pytest\b.*",
    r"(python3?|py)\s+(\S*[\\/])?export_reference\.py\s+--check\s*",
    r"(cat|head|tail|less|grep|rg|ls|wc|file|stat|diff|tree|du|sha256sum|md5sum|jq)\b.*",
    r"find\b(?!.*(-delete|-exec|-ok)).*",
    r"git\s+(status|diff|log|show|blame|ls-files|add|commit|push)\b.*",  # do not change the working tree
    r"(echo|printf|true|date)\b.*",
    r"(Get-Content|gc|Get-ChildItem|gci|dir|Select-String|sls|Test-Path|Get-Item|Measure-Object)\b.*",
]
READ_ONLY_RE = [re.compile(p, re.IGNORECASE | re.DOTALL) for p in READ_ONLY]
REDIRECT = re.compile(r"(?<![0-9&])>>?\s*([^\s;&|]+)|\b[12]>>?\s*([^\s;&|]+)")
HARMLESS_TARGET = re.compile(r"^(&[12]|/dev/null|\$null|nul)$|[\\/]evidence[\\/]|^(\.\./)*evidence[\\/]", re.IGNORECASE)


def _protected_dir(path: str, project: str) -> bool:
    rel = os.path.relpath(os.path.abspath(path), os.path.abspath(project)).replace("\\", "/").lower()
    if rel.startswith(".."):
        return False
    return rel == "test-documents" or rel.startswith("test-documents/") or (
        (rel == "test-cases" or rel.startswith("test-cases/")) and not rel.startswith("test-cases/evidence"))


def _is_read_only(command: str) -> bool:
    for target in (a or b for a, b in REDIRECT.findall(command)):
        if not HARMLESS_TARGET.search(target.strip("'\"")):
            return False
    if re.search(r"\b(tee|Set-Content|Out-File|Add-Content)\b", command, re.IGNORECASE):
        return False
    for part in re.split(r"&&|\|\||[;|\n]", command):
        part = REDIRECT.sub("", part).strip().lstrip("{(").rstrip("})").strip()
        if not part or re.match(r"(cd|Set-Location|pushd|popd)\b", part, re.IGNORECASE):
            continue
        if not any(r.fullmatch(part) for r in READ_ONLY_RE):
            return False
    return True


def main() -> None:
    data = json.load(sys.stdin)
    command = (data.get("tool_input") or {}).get("command") or ""
    project = os.environ.get("CLAUDE_PROJECT_DIR") or data.get("cwd") or os.getcwd()
    touches = bool(PROTECTED_TEXT.search(command)) or _protected_dir(data.get("cwd") or project, project)
    if not touches or _is_read_only(command):
        return
    json.dump({"hookSpecificOutput": {
        "hookEventName": "PreToolUse",
        "permissionDecision": "ask",
        "permissionDecisionReason": "Command may change protected test data (test-documents/ or test-cases/ "
                                    "outside evidence/). Approve only if you explicitly want this change.",
    }}, sys.stdout)


if __name__ == "__main__":
    main()
