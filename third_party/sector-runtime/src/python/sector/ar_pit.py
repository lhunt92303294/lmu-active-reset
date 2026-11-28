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
