"""LMU Active Reset change to Sector's runtime (MIT): which offline sessions Active Reset may run in.

Sector only allows offline Practice. LMU Active Reset can also allow the other offline sessions of a race weekend
(Qualifying, Warm-up, Race) when the app sets the environment variable AR_RESET_ALL_SESSIONS=1. Everything else
(offline / single-player only, no EAC, exact game build, player in control) is unchanged. Only the player's car is
saved and restored; AI cars and the timing are never touched.
"""

import os

PRACTICE = ("PRACTICE1", "PRACTICE2", "PRACTICE3", "PRACTICE4")
OTHER = ("QUALIFY1", "QUALIFY2", "QUALIFY3", "QUALIFY4", "WARMUP", "RACE1", "RACE2", "RACE3", "RACE4")


def all_sessions():
    return os.environ.get("AR_RESET_ALL_SESSIONS") == "1"


def allowed_sessions():
    return PRACTICE + OTHER if all_sessions() else PRACTICE


def session_allowed(name):
    return name in allowed_sessions()


def native_session(name):
    """LMU's shared-memory session number (mSession): 1-4 practice, 5-8 qualifying, 9 warm-up, 10-13 race."""
    if name in PRACTICE:
        return int(name[-1])
    if name.startswith("QUALIFY"):
        return 4 + int(name[-1])
    if name == "WARMUP":
        return 9
    if name.startswith("RACE"):
        return 9 + int(name[-1])
    return None


def formation_lap(session, phase):
    """v0.24.2 (a switch in the app, off by default): a race's formation lap counts as driving too. phase is LMU's own
    shared-memory mGamePhase: 3 is the formation lap. Every other phase that is not green stays refused."""
    return os.environ.get("AR_FORMATION_LAP") == "1" and all_sessions() and str(session).startswith("RACE") and phase == 3


def waiting_text():
    return "Waiting for an offline session." if all_sessions() else "Waiting for offline Practice."
