Sector's reset module, source edition - LMU Active Reset changes (MIT, see LICENSE-Sector.txt; MinHook BSD)
===========================================================================================================

What this is
  The native source of Sector 1.0.0 (by illandiii, https://github.com/sector-lmu/Sector), copied from its
  repository, with one change: every LMU-build-specific number now comes from src\native\runtime\lmu_build_layout.h.
  Without a define the module is exactly Sector's own build for Steam 25661166. For any other LMU build the values
  come from a layout file, layouts\<id>.json: Build-SectorPack.ps1 turns it into a header (layout_tool.py) and
  compiles with -DLMU_LAYOUT_GENERATED. All changes to Sector's code: ACTIVE-RESET-CHANGES.diff.

Building a build pack (on Windows)
  1. Download Zig 0.16.0 for Windows (x86_64) from https://ziglang.org/download/ and unzip it, e.g. to C:\zig.
  2. Run build.bat. With Zig in C:\zig (or set ZIG=...\zig.exe) it first runs Build-SectorPack.ps1, which builds a
     pack for every verified layout file into third_party\sector-runtime\builds\<id>\, then builds the apps.
     By hand: powershell -ExecutionPolicy Bypass -File third_party\sector-native\Build-SectorPack.ps1 -ZigPath
     C:\zig\zig.exe [-Layout <id>] [-LmuFolder "D:\...\Le Mans Ultimate"]. If that LMU build is installed on the
     PC, its files are measured and compared with the layout. Nothing in the LMU folder is ever changed.
  3. The app uses a pack only when the running LMU exe has exactly that hash; otherwise Basic reset.

What differs on build 7f23b14c (details in lmu_build_layout.h)
  - Physics, wheel records, tyre model, tread nodes, thermal cells, puncture lookup rows and several vehicle fields
    moved; this build caches two more thermal coefficients per tread node/cell, which are saved and restored too.
  - Bodywork (dents, panels) and detached-part restore are NOT ported: this build rewrote the bodywork components.
    The graphics hooks are not installed; a car with a detached wheel can't be restored (same as Basic reset).
  - Hooks, data addresses and vtables point to this build's code; hook prologs are checked at load (Python + module).

Adding another LMU build
  1. layout_tool.py new layouts\<closest>.json <Copy log of the new build> <new-id> "<name>"  - a draft layout with the
     identity values (exe hash, appBuild, the 5 files, the UI bundle) taken from the Copy log.
  2. Claude fills and checks the rest (hooks, addresses, struct shifts) with the lmuport tools against Sector's
     reference build and sets "verified": true. No C code changes are needed unless the game changed a formula.
  3. build.bat (with Zig) builds the new pack; test in offline Practice and send a Copy log.

Car-state seeds (car-seeds/proven-25661166.json)
  Places the position restore proved on Sector's build, translated per layout by layout_tool.py seeds into each pack's
  car-seeds.json. "does_not_hold_sector_build_only" lists places that matched the telemetry but did not keep a restored
  value (LMU's display copies); they are written as "rejected" and the app never learns them.
