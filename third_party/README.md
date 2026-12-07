# Third-party: Sector reset runtime

`sector-runtime/` is the reset runtime of **Sector 1.0.0** by illandiii (https://github.com/sector-lmu/Sector),
MIT licence (`LICENSE-Sector.txt`). It contains:

- `bin/lmu-physical-reset-v28-25661166.dll` - the reset module that runs inside Le Mans Ultimate
  (this copy is the energy-restore build: it also restores Virtual Energy and the hybrid battery).
  It uses MinHook (`LICENSE-MinHook.txt`).
- `src/python`, `scripts`, `compatibility` - the reset listener that loads and drives the module.
- `python/` - an embedded Python 3.13 (Python Software Foundation licence, `python/LICENSE.txt`).

LMU Active Reset starts the listener and talks to it through the same session files Sector's own app uses.
LMU Active Reset's changes are listed in `sector-runtime/ACTIVE-RESET-PATCHES.txt`. When LMU updates, this folder must be replaced by a Sector release
(or our own build) that supports the new game version.
