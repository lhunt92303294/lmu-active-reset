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
  2. The release workflow runs Build-SectorPack.ps1, which builds a pack for every verified layout file into
     third_party\sector-runtime\builds\<id>\, then builds the app.
     By hand: powershell -ExecutionPolicy Bypass -File third_party\sector-native\Build-SectorPack.ps1 -ZigPath
     C:\zig\zig.exe [-Layout <id>] [-LmuFolder "D:\...\Le Mans Ultimate"]. If that LMU build is installed on the
     PC, its files are measured and compared with the layout. Nothing in the LMU folder is ever changed.
  3. The app uses a pack only when the running LMU exe has exactly that hash; otherwise Basic reset.

What a layout can describe (details in lmu_build_layout.h)
  - Moved physics fields, wheel records, tyre model, tread nodes, thermal cells, puncture lookup rows and vehicle
    fields; more thermal coefficients per tread node/cell (saved and restored too).
  - LMU_NO_BODYWORK: bodywork (dents, panels) and detached-part restore left out when a build's bodywork code is not
    ported; then the graphics hooks are not installed and a car with a detached wheel can't be restored.
  - Hooks, data addresses and vtables of that build; hook prologs are checked at load (Python + module).

Adding another LMU build
  1. layout_tool.py new layouts\<closest>.json <Copy log of the new build> <new-id> "<name>"  - a draft layout with the
     identity values (exe hash, appBuild, the 5 files, the UI bundle) taken from the Copy log.
  2. Claude fills and checks the rest (hooks, addresses, struct shifts) with the lmuport tools against Sector's
     reference build and sets "verified": true. No C code changes are needed unless the game changed a formula.
  3. The release workflow builds the new pack; test in offline Practice and send a Copy log.

Car-state seeds (car-seeds/proven-25661166.json)
  Places the position restore proved on Sector's build, translated per layout by layout_tool.py seeds into each pack's
  car-seeds.json. "does_not_hold_sector_build_only" lists places that matched the telemetry but did not keep a restored
  value (LMU's display copies); they are written as "rejected" and the app never learns them.

Save-check diagnostics (v0.13.3, pit test only)
  checkpoints/checkpoint_bank.h/.c: checkpoint_diag + checkpoint_fail(tag, code). Every non-OK, non-bad-argument return
  of the save/prepare chain (engine_integration 1, solver_history 2, cached_mass 3, transmission_partial 4,
  vehicle_partial 5, persistent_bank 6, checkpoint_bank 7) records file * 10000 + line once. Behaviour is unchanged;
  only the pit-test observer reads it (bank_status = stage * 1000000 + tag). Sector's own module is the original binary.

Exact restore after the pits (v0.14.0, opt-in pack "sector-ar" = Sector's own build compiled from this source)
  restore/sector_carry.h: every successful save also copies the pointer-free checkpoint (saved frame, deformation,
  aero, sector, collision pose, contact settings, tyre model values) into "Local\AR_SectorCarry_<pid>". The section
  outlives the module copy (handle never closed). After LMU rebuilt the car, the app arms it (armed + armed_tick, 15 s)
  and asks the listener for a restore; runtime/physical_reset_host.cpp accepts the HOST_RESTORE without a checkpoint
  of its own when armed, and the adapter (vehicle_restore_adapter.cpp adopt_carry) takes the carried checkpoint over:
  the rebuilt car's addresses with the checkpoint's values, topology token taken from the rebuilt car (it hashes
  addresses); Sector's own preparation still compares the structure (bodies, joints, configuration token, masses).
  Not restored on a rebuilt car: suspension joints (plan slots 32-95) and hinge axes, bodywork. Refused (position
  restore instead): deformed / detached wheels, flat tyres, other tread node count or compound, other aero config,
  other tyre contact settings, any refusal of Sector's preparation (the section's result / detail says which).
  Build-SectorPack.ps1 -Layout sector builds this pack without a layout define.
  v0.14.1: restore/tire_puncture_state.h also captures and plans the rim temperature (wheel record + 0x3F0) when both
  values are plausible (150-1200 K; never a reason to refuse). Carry layout version 2 (Tire.rim).
  v0.14.3: checkpoints/checkpoint_energy_store.h/.c rebuilt from Sector's released module (exports energy_store_valid /
  _save / _plan / _offsets; physics +0x4F8, +0x500, +0x520, +0x528; limits 1e9 / 1e11), which the published source
  lacked: SnapshotFrame.energy (read in vehicle_state_reader.cpp before the native bindings), the workspace's energy
  bank (saved after the shift transient, planned after it), and the four fields in the physics write list.
  Carry layout version 3.
  v0.14.7: carried restore keeps the rebuilt car's aero (no aero fields in the plan, same_config check skipped) when
  the aero setup differs and the rebuilt car's aero is healthy (the checkpoint is healthy by capture). Refusals from a
  differing configuration token report result 41 with the differing parts (config_diff bits). Carry layout version 4:
  sector_carry::Diag after the data (config diff, aero changed, wheel +0x5D8 / +0x4B8 / rim / +0x3B8, saved vs rebuilt).
  v0.14.8: config_diff compares the fuel bytes the configuration token hashes (density, base mass, additional mass),
  not the fuel quantity.
  v0.14.9: checkpoints/checkpoint_pit_limiter.{h,c}: the pit limiter byte (LMU_PIT_LIMITER, physics +0x45E2 on Steam
  build 25661166, proven by the position restore's learner) is saved with every checkpoint and planned like the energy
  store (slot 104, 1 byte, whitelisted). Value must be 0 or 1 at save and at restore, otherwise no limiter restore
  (never a refusal). Generated layouts do not define LMU_PIT_LIMITER: no limiter restore on other builds until the
  byte is proven there (car-seeds / the learner's Copy log), then define it in the layout. Carry layout version 5
  (the snapshot frame grew by PitLimiterState).
  v0.14.10: layouts may name the pit limiter byte ("layout": {"pit_limiter": "0x..."}, this build's physics offset);
  layout_tool.py header then defines LMU_PIT_LIMITER. "new" drops it, so a new build needs its own proof (the position
  restore's learner, Copy log "pit limiter: physics+0x..."). The app uses the carry section with every build pack.
  v0.15.0: layout files are no longer kept in this repository. The release workflow builds packs from the layouts in
  the EXTRA_LAYOUTS secret (base64 of a zip of layout files) into one encrypted file (EXTRA_KEY, format ARX1, see
  src/LmuActiveReset/Reset/PackImport.cs); the app imports it (Restore -> Build packs). Build-SectorPack.ps1 takes
  -LayoutDir / -OutDir / -AppVersion / -NoOwn for that; with no layouts it builds Sector's own build only.
  v0.15.8: adopt_carry rebases a carried checkpoint's clocks onto the rebuilt car's when they are ahead (a checkpoint
  kept in an earlier session; LMU's physics clock restarts with every session): simulation_time (the native bank
  takes a clock going back as a new session and clears itself) and the shift transient's clock_a8 / event_50 (its
  preparation refuses a saved clock ahead of the car's; the elapsed time since the shift event is kept, as Sector's
  own shift preparation does). vehicle_checkpoint_prepare tags its refusals with the stage (checkpoint_fail 901-906,
  bank preparations 911-917), shown in the carry result's detail.
  v0.16.0: Build-SectorPack.ps1 writes "bodywork" into build.json (false for a layout with no_bodywork): the app then
  rejects restores after bodywork damage on that build, as the module can't undo it.
  v0.16.2: layouts/build-e3550310.json - LMU V1.5 (public). Hook targets, data addresses, vehicle offsets and the
  structure shifts from lmuport.py against Sector's build; the vtable addresses also checked by their contents; the
  wheel inertia, fuel mass and tyre inertia partition code matches the layout. No bodywork port.
  v0.16.3: a save refused with VehicleCaptureCause::checkpoint (93008) reports checkpoint_diag in the save report's
  flow_result (vehicle_restore_adapter_capture_detail); the bank saves are tagged 921-929 (thermal history, wheel
  phase, brakes, driveline cache, driveline outputs, powertrain control, shift transient, energy store, pit limiter).
  v0.16.5: layouts/build-24cb5ac9.json - LMU V1.5 hotfix (public, 9 Dec 2026). Every hook target and the wheel
  inertia, fuel mass and tyre inertia partition code match V1.5 apart from their addresses; data addresses from
  lmuport.py, the vtable addresses also checked by their contents; 0 struct fields disagree. No bodywork port.
  v0.19.5: layouts/build-1cfbeb12.json - LMU V1.5 hotfix 2 (public, 15 Dec 2026). Every hook target and the wheel
  inertia, fuel mass and tyre inertia partition code match the V1.5 hotfix apart from their addresses; the vehicle
  structure grew 8 bytes (all vehicle offsets +8); data addresses from lmuport.py, the vtables checked slot by slot by
  their code; 0 struct fields disagree. No bodywork port.
  v0.19.13: vehicle_checkpoint.cpp - vehicle_checkpoint_validate tags which part of the basic shape check refused a
  checkpoint (931 failure latch, 932 geometry, 933 mechanical, 934 memory, 935 native cache, 936 counts / topology).
  v0.22.9: vehicle_checkpoint.cpp - LMU's failure latch 9 (out of fuel) does not refuse a checkpoint when the car has
  fuel: LMU keeps it after a refuel in the garage. The latch is reported as 9310 + its value (1 engine, 2 gearbox,
  3 / 7 clutch, 4 suspension, 5 brakes, 6 accident, 8 electronics, 9 fuel, 10 stopped on track).
  v0.22.10: checkpoint_energy_store.c - battery and virtual energy may be below zero (LMU counts on after the virtual
  energy is used up); the check for >= 0 left out the energy restore.
  v0.22.8: fast restore (off by default; the listener sets ipc.reserved = 0xFA57 before loading the module).
  native_lock_witness.cpp reads a lock's owner straight from memory instead of through ReadProcessMemory;
  physical_reset_host.cpp follows the car's root pointers at every stage and every 64 ownership checks instead of at
  every one (87 Windows calls per restored value became 5) and leaves out the development trace; the adapter's stages
  force a complete check (stage_owner). The transaction itself (compare, write, read back, roll back) is unchanged.
  reset_timing.h: how long the last save, preparation and restore held LMU's physics, for the app's Copy log.
  v0.23.1: restore/pit_state.h - a carried restore (after the garage) also clears LMU's pit state (int32) and pit flag
  (byte, +0x10) of the player's car, as the last two fields of the same transaction (compare, write, read back, roll
  back). The app passes the addresses in the carry header (offsets 72 / 80) before it arms, 0 = leave it alone. Used only
  when the app's address of the lap-count state equals this module's own (scoring +0x160) and the values are ones LMU
  uses (state 0-6, flag 0/1); otherwise not planned, never a reason to refuse. New slot RESTORE_PIT_SLOT, whitelisted
  for these two fields only. Outcome in the header at 88 / 96 (sector_pit::Result), shown in the Copy log.

  v0.24.0: reset_timing.h / physical_reset_host.cpp - the timing section counts the completed restores (offset 64), so
  the app can start its pause after a restore. Diagnostics only: nothing of the restore itself changed.
