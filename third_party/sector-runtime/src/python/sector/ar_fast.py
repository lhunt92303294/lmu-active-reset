"""LMU Active Reset change to Sector's runtime (MIT), v0.22.8: the fast restore (a switch in the app, off by default).

The app sets AR_FAST_RESTORE=1. The reset module is then told so before it is loaded (ipc.reserved = REQUEST; the
app's build of the module clears it, Sector's original module leaves it), and the listener's rounds react at once to a
key press, a request of the app or a finished command instead of waiting out the rest of their 50 ms. Every round makes
the same checks as before.
"""

import os
import time

REQUEST = 0xFA57
STEP = 0.004


def enabled():
    return os.environ.get("AR_FAST_RESTORE") == "1"


def wait_round(seconds, finished, pressed, requested, clock=time.monotonic, sleep=time.sleep):
    """Waits for the next round. Ends early when a native command finished, a key of the app went down (returned, so a
    short tap is not lost while the round reads the game's state) or the app asked for something."""
    start = clock()
    until = start + seconds
    while True:
        if finished():
            return None
        keys = pressed()
        if keys is not None:
            return keys
        if clock() > start and requested():
            return None
        left = until - clock()
        if left <= 0:
            return None
        sleep(min(STEP, left))
