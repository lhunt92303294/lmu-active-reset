"""Resolve resident DLLs against their own verified build, including app upgrades."""

import hashlib
import json
import os
from pathlib import Path
import re

HOST_REVISION = 28


def physical_host_identity(name):
    match = re.fullmatch(r"lmu-physical-reset-v(\d+)-25661166(?:-([0-9a-f]{32}))?\.dll", name)
    if not match or not 1 <= int(match[1]) <= HOST_REVISION:
        return None
    revision = int(match[1])
    if match[2] and revision < 9:
        return None
    prefix = f"LMU_PhysicalReset_{name}_" if match[2] else f"LMU_PhysicalReset25661166_v{revision}_"
    return (
        "sector.runtime.reset_host_runner",
        f"steam-25661166-physical-reset-v{revision}.json",
        prefix,
        0x4C4D555253543030 + revision,
    )


# Active Reset (v0.22.11): the app keeps one runtime copy per release next to each other, "sector-1.0.0-[pack-]<hash>".
APP_RELEASE = re.compile(r"sector-\d+\.\d+\.\d+-(?:[A-Za-z0-9_.]+-)*[0-9a-f]{16}")


def app_release_profile(resident, manifest, project):
    """The profile of a module loaded by an earlier version of the app (updated while LMU kept running), or None.

    Only a sibling of the runtime copy in use counts. The caller still checks the file against the profile's hash, that
    the module stopped cleanly and that every one of its targets holds LMU's own code again."""
    root = resident.parent.parent
    if (
        resident.parent.name != "bin"
        or root.parent != project.parent
        or not APP_RELEASE.fullmatch(root.name)
        or not APP_RELEASE.fullmatch(project.name)
    ):
        return None
    try:
        profile = json.loads((root / "compatibility" / manifest).read_text())
        current = json.loads((project / "compatibility" / manifest).read_text())
        resident.stat()
    except (OSError, ValueError):
        raise ValueError(
            "The files of the app version that was connected before are gone. Restart LMU."
        ) from None
    if profile.get("build") != current.get("build") or not profile.get("targets"):
        raise ValueError("The reset module in LMU was made for another LMU version. Restart LMU.")
    return profile


def resident_profile(entry, manifest, project, runtime_store=None):
    """Never confuse a stopped older release with the current release's DLL path."""
    name = entry["name"].lower()
    resident = Path(entry["path"]).resolve()
    project = Path(project).resolve()
    root = resident.parent.parent
    if runtime_store is None:
        runtime_store = Path(os.environ.get("APPDATA", "")) / "Sector" / "runtime"
    runtime_store = Path(runtime_store).resolve()
    earlier = None if resident.parent == project / "bin" else app_release_profile(resident, manifest, project)
    if earlier is not None:
        profile = earlier
    elif resident.parent != project / "bin":
        # Only a content-addressed Sector installation may supply an older profile.
        release = re.fullmatch(r"\d+\.\d+\.\d+-([0-9a-f]{16})", root.name)
        if resident.parent.name != "bin" or root.parent != runtime_store or not release:
            raise ValueError(f"Unrecognized resident location: {resident}. Restart LMU.")
        inventory_bytes = (root / "release-manifest.json").read_bytes()
        if hashlib.sha256(inventory_bytes).hexdigest()[:16] != release[1]:
            raise ValueError(f"Resident release manifest changed: {root.name}. Restart LMU.")
        inventory = json.loads(inventory_bytes)
        profile_bytes = (root / "compatibility" / manifest).read_bytes()
        if hashlib.sha256(profile_bytes).hexdigest() != inventory.get(f"compatibility/{manifest}"):
            raise ValueError(f"Resident profile changed: {name}. Restart LMU.")
        profile = json.loads(profile_bytes)
        canonical = re.sub(r"-[0-9a-f]{32}(?=\.dll$)", "", name)
        if inventory.get(f"bin/{canonical}") != profile["dll_sha256"]:
            raise ValueError(f"Resident binary/profile mismatch: {name}. Restart LMU.")
    else:
        profile = json.loads((project / "compatibility" / manifest).read_text())
    if (
        resident.name.lower() != name
        or hashlib.sha256(resident.read_bytes()).hexdigest() != profile["dll_sha256"]
    ):
        raise ValueError(f"Resident DLL hash mismatch: {name}. Restart LMU.")
    return profile


# Active Reset (v0.24.2): the reset module's own report "no physics step of the car within 2 seconds" (LMU still loading
# or paused). It then switched its hooks off successfully (status 4; it reports 5 when that failed) and ended before it
# was ready, so it never touched the car. As closed as a normal stop; every other error stays refused.
NO_PHYSICS_STEP = (4, 112)


def never_started(state, magic):
    host = 0x4C4D555253543030 < magic <= 0x4C4D555253543030 + HOST_REVISION
    return host and (state.status, state.error) == NO_PHYSICS_STEP


def verify_stopped_resident(state, magic, pid):
    if (
        state.magic != magic
        or state.pid != pid
        or state.version != 1
        or not (state.status == 3 and not state.error or never_started(state, magic))
        or state.stop != 1
        or state.allow_observation
    ):
        raise ValueError("Snapshot module not cleanly stopped")
