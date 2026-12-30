"""LMU Active Reset change to Sector's runtime (MIT): "through the pits".

The app keeps a Basic-reset copy of each checkpoint. When LMU rebuilds the car (leaving the garage after a setup
change), Sector's checkpoint ends; the app then restores the copy itself, after stopping this listener. While the app
wants that, it creates the file named by AR_PIT_FLAG, and the restore key without a checkpoint of Sector's own is
ignored here instead of being answered with "Save a checkpoint before restoring". With a checkpoint of its own,
Sector restores as always.
"""

import os


def app_restores_copy():
    path = os.environ.get("AR_PIT_FLAG")
    return bool(path) and os.path.exists(path)


def app_carry_restore():
    """v0.14.0: the app asks for Sector's exact restore of the checkpoint carried across a car rebuild (the module's
    carry section is armed). The restore is issued without a checkpoint of this listener's own; the module adopts the
    carried one or refuses, and the app then falls back to the position restore."""
    path = os.environ.get("AR_CARRY_FLAG")
    return bool(path) and os.path.exists(path)


def app_damage():
    """v0.16.0: why the car can't be restored right now (a wheel or part came off, or damage the restore can't undo),
    or None. The app watches LMU's telemetry and keeps the reason in the file named by AR_DAMAGE_FLAG."""
    path = os.environ.get("AR_DAMAGE_FLAG")
    if not path:
        return None
    try:
        with open(path, encoding="utf-8") as f:
            text = f.read().strip()
    except OSError:
        return None
    return text or "Restore rejected: the car is damaged."


def app_hold():
    """v0.24.0: the app holds LMU's physics for a moment after a restore (a countdown). The keys belong to the app then:
    the restore key ends the countdown, it must not ask for another restore."""
    path = os.environ.get("AR_HOLD_FLAG")
    return bool(path) and os.path.exists(path)
