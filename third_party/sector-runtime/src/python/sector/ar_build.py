"""LMU Active Reset change to Sector's runtime (MIT): the LMU appBuild number this runtime copy is for.

Sector pins appBuild 14200 (Steam build 25661166). LMU Active Reset can run a build pack for another LMU build; the pack's
ar-build.json (next to release-manifest.json) then names that build's appBuild. Without the file nothing changes.
All exact-hash checks (executable, files, UI contract, module) stay as they are and come from the pack.
"""

import json
from pathlib import Path

DEFAULT_APP_BUILD = 14200


def _load():
    path = Path(__file__).resolve().parents[3] / "ar-build.json"
    try:
        value = json.loads(path.read_text(encoding="utf-8-sig"))["app_build"]
    except FileNotFoundError:
        return DEFAULT_APP_BUILD
    if type(value) is not int or not 10000 <= value <= 99999:
        raise ValueError("ar-build.json: invalid app_build")
    return value


APP_BUILD = _load()


def target_rva(name, default):
    """RVA of a hook target of this runtime copy's module (a build pack replaces the compatibility file)."""
    path = Path(__file__).resolve().parents[3] / "compatibility" / "steam-25661166-physical-reset-v28.json"
    try:
        for target in json.loads(path.read_text(encoding="utf-8-sig"))["targets"]:
            if target["name"] == name:
                return int(target["rva"])
    except FileNotFoundError:
        pass
    if APP_BUILD != DEFAULT_APP_BUILD:
        raise ValueError("No hook target %s for appBuild %d" % (name, APP_BUILD))
    return default
