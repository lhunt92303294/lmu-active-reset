Inactive Reset engine in LMU Active Reset
================================================

Source:  https://github.com/kyraws/inactive-reset (MIT licence, (c) 2026 Kyraws)
Commit:  3e9fbe2f2b7eb00674bdd92d2845bfa370d60408 (19 Nov 2026)
Taken:   src/InactiveReset.Core/*.cs and discovery-*.json                -> Core\ (see Active Reset patches)
         offsets/shared-memory.json (unchanged)                      -> offsets\
         LICENSE, NOTICE                                              -> *-InactiveReset.txt
Added:   InactiveReset.Core.csproj (builds the engine for .NET 10 inside the LMU Active Reset solution)

LMU Active Reset uses this engine only as "Basic reset": when the running Le Mans Ultimate is not the
build Sector's reset module supports, it saves a checkpoint from LMU's shared memory and resets the car on track
with the engine's direct reset (position, direction and - on a suitable straight - speed and gear). Sector's
module and this engine never run at the same time. The engine finds its memory addresses in the running game by
itself and refuses when it cannot prove them; it only works in offline Practice and refuses while Easy Anti-Cheat
runs.

To update: copy the same files from a newer Inactive Reset release and record the commit here.

Active Reset patches (patch-level 1, v0.7.3)
  Core\discovery-motion.json: VehicleEuler, TyreRecords and TyreFlag0 no longer pin the immediates
    "add rcx, 0x159E8" and "imul rcx, rax, 0x110" (wildcarded). VehicleMatrix and TyreRecordStride already read those
    values from the same instructions.
  Core\MotionLayout.cs (Discover): tries every field and reports all unrecognised ones together; afterwards proves that
    the three loosened anchors matched the same instruction as VehicleMatrix / TyreRecordStride (else it refuses).
  Checked on a readable LMU build: all 102 anchors resolve to the same values and addresses as the original patterns.

Active Reset patch 2 (v0.7.5)
  Core\ActiveResetBuildScan.cs + Core\discovery-scan-signatures.json (embedded): read-only build scan. For every motion
    anchor that does not match exactly once, masked fingerprints of the surrounding code (made from a known LMU build,
    struct offsets / addresses / call targets wildcarded) vote for where that code starts in the running image; the
    best candidates are reported with +-160 bytes of code. It does not change what the resolver accepts.

Active Reset patch 3 (v0.7.6) - alternative searches
  CodeAnchor.cs: "anyOf" alternatives (exactly one may match, two = ambiguous = refused) and transform "lea9shl"
    (value = 9 << imm8, for "lea rcx,[r10+r10*8]; shl rcx,n").
  MotionLayout.Discover: anchors may carry "checks" (an operand of the matched code must equal an expression of resolved
    fields, + - and *k); evaluated after all fields resolve. SameSite proofs per alternative; PhysicsPoseReset = WheelStride
    instruction - 18.
  discovery-motion.json: alternatives for PauseFlagRva#1, GearRevBase, GearActiveRevOverride (rdi base), TyreCount,
    TyreRecords, TyreRecordStride, TyreFlag0, TyreFlag1 (rewritten loop), VehicleRoadQuery, VehicleRoadPointer#1 (rewritten
    road lookup, proven against VehiclePosition and RoadPointer+8); wildcards: VehiclePoseDirty#1 (rip constant),
    PhysicsPoseReset (wheel stride immediate).
  discovery-motion-contracts.json: DrivenWheelRateModel0 now one generic shape whose six displacements must equal
    WheelRate - WheelRecordBase + k*WheelStride (k = 1,0,3,2,1,0).
  Verified with a Python port of the resolver (incl. Validate) on mapped images: all 79 fields + 2 contracts on an older
  readable build (04e640d7, values unchanged) and on a second LMU build's code.

Active Reset patch 4 (v0.8.0) - tyre searches
  discovery-tyres.json: compound/freshFlags/uniformFlag/savedWear anchors #0 no longer pin a logging line number
    ("mov r8d,0x1D7A" -> "41 B8 ?? ?? 00 00"); alternatives for heatWearOffset#1 (reordered code, checked:
    lea operand = heatWearOffset+0x10), thermalNodesTableOffset#1 (r10/r11 swapped), tyreBulkTemperatureOffset#1
    (xmm6, checked: tyre pointer operand = tyrePointerOffset). AutomaticTyreOffsets: anyOf + checks in Discover, alternatives
    in the cached-profile check; ResolverVersion 3.
Active Reset patch 5 (v0.8.0) - car state
  ActiveResetCarTelemetry.cs: SharedMemoryReader.ReadCar() (fuel, energy, battery, water/oil, brake and tyre temperatures,
    wear, damage). ActiveResetCarState.cs: read-only learner (vehicle + physics structures and the objects they point to;
    proportional or temperature relation to the telemetry, >= 6 samples over >= 3x the minimum change, at most 8
    locations), CarStateSnapshot (re-proven values + raw tyre thermal nodes), CarStateRestore (IDirectResetExtension:
    proven again and written inside the direct reset's physics pause). DirectReset.Restore: optional extension parameter.

Active Reset patch 6 (v0.9.5) - through the pits
  ActiveResetCarState.cs: CarStateRestore(newTyres: true) - when the car was rebuilt since the save (garage, setup
    change), the saved tyre thermal state is written into the new tyre models if they have the same node layout and
    both the saved and the new node data are plain values (no pointers). Everything else is unchanged.

Active Reset patch 7 (v0.9.6) - more cars, more car state
  DirectPosePlan.cs: the direct reset accepts any linked-body vector of 8-32 bodies (the research used 12-body cars;
    hypercars such as the Alpine have more). All bodies get the same rigid transform as before.
  ActiveResetCarState.cs: the learner reads the whole vehicle structure (0x46000 bytes, was 0x1A000), and a per-wheel
    value (brake temperature, tyre wear) whose other wheels are learned is first looked for at the same stride as
    those wheels (proven with the usual hits, but with a third of the movement).

Active Reset patch 8 (v0.9.7) - restore with any input
  DirectReset.Restore(requireReleasedControls: false): the released throttle/brake/clutch and centred-wheel checks
    are skipped (the app's default; a setting turns them back on). Physics is paused while the pose is written, so the
    inputs cannot affect the write; after the resume they act on the restored car like normal driving.

Active Reset patch 9 (v0.9.8) - pit limiter, battery search
  ActiveResetCarTelemetry.cs: CarTelemetry.SpeedLimiter (TelemInfoV01.mSpeedLimiter, 4 bytes before mFuelCapacity).
  ActiveResetCarState.cs: CarQuantityKind.Flag - an on/off value learned from bytes that are 0/1 and follow at least
    three switches; restored like the other values. Battery charge: scale range 1e-6..1e9 (energy instead of a
    fraction) and a three-sample straight-line search (memory = k * fraction + b).

Active Reset patch 10 (v0.9.9) - brake and tread state
  ActiveResetCarState.cs: when all four brake temperatures are learned in the physics wheel records at the engine's
    wheel stride, the whole brake block is saved and restored (5 doubles from 0x10 before the reported value and the
    double 0x48 after it = Sector's brake state wheel+0x5D8..0x600, +0x630 in Steam 25661166). Per tyre thermal node
    the rubber left (node+0x30; LMU computes the reported wear from it every update, EE4F60) is saved and restored,
    also into new tyre models after the pits. Every value is checked (finite, plausible) at save and before writing.

Active Reset patch 11 (v0.9.11) - exact orientation
  DirectPosePlan.cs: the target orientation (single precision from shared memory) is re-orthonormalised in double
    precision before any body is transformed. Without it the restored bodies kept an orientation error of ~1e-7, and
    Sector's module refused every save of that car afterwards (rigid_prepare_restore rotation check 1e-8, cause 348).

Active Reset patch 12 (v0.9.12) - brake hold after a restore from standstill
  DirectReset.cs: LMU's Hold Brakes setting stays released until the 2-second check after the resume is done (it was
    switched back on right at the resume, and a car restored from standstill in the pits kept the hold pressure).
  ActiveResetCarTelemetry.cs / ActiveResetCarState.cs: brake pressure per wheel (TelemWheelV01.mBrakePressure, wheel+32)
    is learned and restored like the other car values (wide scale range, also predicted from the other wheels); it is
    not checked after the restore because it follows the pedal at once.

Active Reset patch 13 (v0.9.13)
  ActiveResetCarState.cs: a tread node with no rubber left (node+0x30 = 0) is valid (before, one such node skipped the
    tyre's tread wear without a message); a skipped tyre is now named. CarSlot.Describe shows 1-byte flags as u8.

Active Reset patch 14 (v0.9.14) - per-axle values
  ActiveResetCarState.cs: CarStateLearner.Disambiguate - when two wheels learned the same locations (values that are
    equal per axle, like brake pressure), they are split by the engine's wheel stride (lower location = lower wheel);
    locations that are not per wheel are dropped. The other wheels are then predicted from them as before.

Active Reset patch 15 (v0.9.15) - battery, Hold Brakes
  ActiveResetCarState.cs: battery charge is only "learned" with at least one location in the physics structure (the
    vehicle values are display copies that LMU rewrites); tolerance 0.005 of the charge; a 4-byte location that is
    half of a learned 8-byte one is dropped (also from saved files). RollingBrakeHold.Restore: the user's Hold Brakes
    option is put back without the driving-context check (it is a game option, not car state).

Active Reset patch 16 (v0.9.18) - hybrid drive types
  GearMotionPlan.Calculate: drive types 3-8 (seen on the Ferrari 499P: engine on the rear axle, electric motor on the
    front) use the rear axle's wheel rate for the engine speed, instead of refusing the restore.

Active Reset patch 17 (v0.9.19) - car state shared between cars
  ActiveResetCarState.cs: a new car first tries the locations every other car learned on the same LMU version (files
    <exe hash>-*.json; the car data has the same layout for every car of one version). A seed counts once it matched
    this car's telemetry for 8 samples; a proportional seed whose scale does not fit (battery size) gets this car's
    scale once and then also has to move. Seeds that do not match fall back to the normal search.

Active Reset patch 18 (v0.9.20) - built-in places for builds with Sector support
  ActiveResetCarState.cs: CarStateLearner also takes a seed file (LMU Active Reset's car-seeds.json, only used when its exe
    hash is the running exe). Its places are tried first, before the other cars' places, and proven the same way.
  The files are made by third_party/sector-native/layout_tool.py seeds from car-seeds/proven-25661166.json (places
    proven on Sector's build) and the build's layout: reset-runtime/car-seeds.json for Sector's build, and
    builds/<id>/car-seeds.json in every build pack (Build-SectorPack.ps1).
  A proportional seed (one without an offset) is only proven once the value was seen clearly away from zero: at 0
    every scale fits, so a seed could otherwise be accepted on a car standing still with an empty battery.

19. Car values that do not hold, and values LMU sets again after a restore (v0.10.1)
  ActiveResetCarState.cs: CarStateRestore.Guard watches the values that hold by themselves (fuel, virtual energy, battery,
    water and oil temperature) for 8 s after driving resumed. A value that is off, or that jumps more than LMU's own
    driving can explain within 0.1 s, is written again once - only where every learned place still belongs to the same
    car and still holds LMU's current value. A value that falls straight back to where it was is reported as not holding.
  CarStateLearner.ReportNotHolding: the second report for a value (on-track restores only) rejects its places; they are
    saved in the car's file under "rejected", read by every car of the same LMU version and never learned again.
    car-seeds.json may bring rejected places too (layout_tool.py: "does_not_hold_sector_build_only").
  Virtual energy is now searched like the battery (three samples, memory = k * value + b), since the fraction LMU
    reports is also kept in display copies (vehicle +0x5A74 / +0x6CCC on Steam 25661166, f32) that do not hold.
  The learner's file is written to a temporary file first and then swapped in.

20. Rebuilt cars and single misses (v0.10.1)
  CarStateRestore is always created with newTyres: a checkpoint of the position restore also survives the garage on LMU
    versions without the exact restore, and the rebuilt car's new tyre models get the saved thermal state and tread
    wear (same node layout and plain values only, as before). CarStateSnapshot.Physics / CarStateRestore.CarRebuilt
    tell a rebuilt car; the guard then does not count a value that did not hold (LMU may still be setting it up).
  CarStateLearner.Missed / Matched: a learned value that does not match the telemetry at one save is left out of that
    checkpoint; it is learned again only after three misses in a row.

21. Saved checkpoints (v0.10.1)
  ActiveResetCarState.cs: CarStateSnapshot.ToJson / FromJson keep a checkpoint's car state on disk (<name>.carstate next to
    the checkpoint file the app writes with CaptureService.Save). Only places relative to the car's structures and their
    bytes are kept, never an address; FromJson refuses another LMU build (exe hash) or another car. In a later LMU
    process the tyre models are found again like after the garage, and every place is proven against that session's
    telemetry before anything is written. CarStateService.ExecutableSha256 exposes the build hash.

22. Fuel weight (v0.10.1)
  ActiveResetCarState.cs: with the fuel (learned in the physics, f64 x1) the fuel body's mass and inverse mass are written
    in the same physics pause: new mass = mass now + (saved fuel - fuel now) x density. LMU's own update (Steam 25661166
    0x140EE3150 / 0x140EBA3E0) keeps body+0x8 = [fuel+0x448] x [fuel+0x4A8] + [fuel+0x4C8] (+ other parts) and
    body+0x58 = 1 / mass; the fuel structure is read relative to the learned fuel place (+0x60 density, +0x78 body,
    +0x80 base mass), and nothing is written unless the body's inverse mass matches its mass (32 ulp, Sector's check)
    and the mass holds at least fuel x density + base mass. The guard's rewrite of the fuel moves the weight as well.

23. Battery after the garage (v0.10.2)
  CarStateService.ProbeBattery: when the battery LMU reports stops following the learned places (or LMU's two battery
    values, mBatteryChargeFraction and mSoC, stop agreeing after having agreed), battery-probe.log gets one line per
    second with both values and what every learned place holds, plus - after three charge levels - every place that
    follows each of the two values at that moment (CarStateLearner.SearchLine). Read-only diagnostics, max. 180 s.
  CarStateRestore.CheckTelemetry also checks mSoC when it agreed with the battery fraction at the save.
  Capture / PrepareCore: a learned copy in the vehicle that does not match no longer blocks a value whose place in the
    car's physics matches (the physics place never is skipped); the fuel weight uses only matching places.

26. Virtual energy allowance (v0.11.6)
  CarStateLearner.TryRescale: virtual energy is kept in Joules and the Joules per 100 % (the stint's energy allowance)
    differ per track and session, so learned places stopped matching after a track change and the value was learned
    again from scratch (no virtual energy in checkpoints meanwhile). When the place in the physics and at least one more
    learned place all moved by the same factor against the telemetry (within 0.2 %, at 5 % or more), the scales are
    multiplied by that factor and the value is saved; places that do not agree are dropped.
  CarStateService.LogMiss: every learned value that does not match at a save goes to car-state.log (in the Copy log)
    with what each learned place held.

27. Lap probe again (v0.11.7)
  ActiveResetLapProbe.cs (read-only): the laps-left estimate was still off sometimes. lap-probe.log (in the Copy log) gets
    LMU's lap state whenever it changes and around every save and restore, every completed lap with what it used (fuel,
    virtual energy, seconds, LMU's last lap time), the places where LMU keeps the fuel / virtual energy a lap or sector
    started with and the last lap used, and around saves and restores what those places hold.
  BasicReset: the lap count fix notes when it does not run (switched off, or no lap kept with the checkpoint) and the lap
    kept at every save.

28. Tyre pressures (v0.11.8)
  CarTelemetry.TyrePressure (TelemWheelV01.mPressure, kPa) and four learned values "tyrepress0..3": after a restore through
    the pits the pressures stayed at what LMU had set in the garage (about 8 kPa low on a GT3) while the tyre temperatures
    came back. Learned like the battery (memory = k * pressure + b, from three samples at clearly different pressures, so
    Pa / kPa / psi / bar and gauge / absolute all fit); the other wheels are predicted from the wheel stride; saved with
    the checkpoint and written back like the other car values.

29. Tyre gas state (v0.12.2)
  TyreThermal.Gas: the pit test showed tyre+0xFB0 (gas temperature, K), +0xFB8 (absolute pressure, Pa) and +0xFC0 (its
    running temperature) are set to garage values in the pits and were not restored, so the pressure came back about
    4 kPa low after a restore through the pits. Saved and written back with the tyre temperatures, only when Sector's
    path (physics+0x618+wheel*0x6B0 -> +0x3E8) leads to the tyre model the engine found and the values are physical.
    The learned tyre pressure values of patch 28 are gone (display copies / derived values, never an exact match).
  v0.12.3: the tyre gas is its own restore step ("tyre gas") and CarStateRestore.GuardGas watches it for 4.5 s after
    a restore, putting it back (max. twice) when LMU sets it again right after the pits; both are logged to car-state.log.

30. Tyre thermal model (v0.12.5)
  ActiveResetTyreCells.cs: the restored tyre gas fell back within a second after the pits when the tyres had cooled
    there (or were new), because only part of the tyre's thermal model came back. Now all of it, as Sector's exact
    restore writes it: per tyre 72 rows x (7 tread nodes: layers, tread history, coefficients, +0x100; inner and outer
    cell: layers, coefficients), saved by row and written by row into the tyre model there is now (also a new one),
    before the gas. Only where the tyre's cell table is exactly where Sector's reader expects it.
  (v0.12.4 discarded the checkpoint after new tyres; v0.12.5 restores the tyres instead.)
  v0.12.6: switched off (TyreCells.Enabled = false) - the whole-block writes of v0.12.5 undid the position restore's
    contact reset flags. Plan() now lists Sector's exact fields only; it stays off until those are proven separate.
  v0.12.7: TyreCells.ContactRanges / Separate - at every save and every restore the app logs, per tyre, how many of
    the model's values share memory with the position restore's tyre contact data (contact object, record list + one
    record, cache end). Writing is back as an opt-in test switch (Restore -> Options), exact fields only, without any
    value that touches the contact data, and not at all when more than 10 would.
  v0.12.8: the contact records are the tread nodes (504 per tyre, stride 0x110, flags +0x60 / +0x67); Contact.Touches
    now tests the flag bytes and the cache end only, not the whole record list.
  v0.12.9: GuardGas puts the tyre model back together with the gas (switch on) and logs the model's mean temperatures
    (saved vs now) at every mark.
  v0.12.10: the model held (as saved) while the gas still cooled. Saves keep the tyre object (0x1400 bytes) and Sector's
    wheel block (physics+0x618+w*0x6B0, 0x6B0 bytes); GuardGas lists temperatures there >3 K off the save (diagnostics).
  v0.12.11: the scan showed wheel block +0x3F0 (physics+0xA08+w*0x6B0) ~315 K after the pits vs ~350 K saved and nearly
    constant: the rim. Saved as TyreThermal.Rim, restored before the gas ("rim temperature") and put back with it.
  v0.13.0: the rims fixed the pressure drop (they hold within 0.5 kPa for 4 s). ActiveResetTyreCells.cs (the thermal
    model writer, the contact check), the test switch, ProcessMemory.WriteUnchecked and the 0.12.10 scan are removed.
  v0.13.1: CarStateService.GasLayout - the gas / rim places per exe: car-seeds.json "tyre" block (layout_tool.py seeds
    moves 0x3E8 / 0x3F0 with the wheel shifts and 0xFB0 with the tire shifts), else Sector's build, else none (skipped).
    The rim is only taken / written on a wheel whose gas path proved the layout. Stored with the checkpoint (tyre_offsets).

Active Reset patch 30 (v0.15.1) - car state seeds must move
  ActiveResetCarState.cs: a seeded place of a non-flag value is proven only after the telemetry moved by at least the
    minimum change while it kept matching (before: 8 matching samples, which a constant place passed while the car
    stood still). Capture: when every readable learned place is more than 10 minimum changes off LMU's value, it is
    forgotten at once (FarOff) instead of after the third miss.

Active Reset patch 31 (v0.15.2) - brake temperatures need the physics
  ActiveResetCarState.cs: like the battery, a brake temperature is only learned with a place in the physics (vehicle
    places are LMU's display copies, rewritten at once). Capture forgets brake temperatures learned at vehicle places
    only, so they are learned again.

Active Reset patch 32 (v0.15.7) - lap count before the position restore
  ActiveResetLapCount.cs: LapFix.Before / Undo. The lap number (and the lap start, keeping the time into the lap) goes
    back to the checkpoint's lap before the position restore, not after it: lowering it after the car crossed the line
    left LMU's record of the lower lap with an old start, and LMU's lap timer jumped to many minutes. Undone when the
    restore throws. LapFix.Apply after the restore then only refines the lap start (or finds nothing to do).

Active Reset patch 33 (v0.15.8) - virtual energy needs the physics
  ActiveResetCarState.cs: like the battery and the brake temperatures, the virtual energy is only learned with a
    place in the physics (its vehicle places are LMU's display copies; restored there it did not hold). Capture
    forgets virtual energy learned at vehicle places only; a restore skips energy or brake values saved with display
    copies only (older saved checkpoints).
  ActiveResetLapProbe.cs: DumpLapObject - vehicle->[0x358] +0x200..0x480 (f64) at every line crossing and around saves
    and restores (the fuel used in the last lap lives at +0x328 there), to find LMU's fuel at the start of the lap.
  v0.15.9: DumpLapObject logs physics +0x400..+0x600 (f64) instead (vehicle->[0x358] was a table of constants); Report
    names up to 24 possible places while a lap search has not proven one yet.

Active Reset patch 34 (v0.16.4) - lap start times
  ActiveResetCarTelemetry.cs: CarTelemetry gets LapNumber (mLapNumber), LapStartET (TelemInfoV01.mLapStartET, the
    double right after mLapNumber at +24) and TrackName (mTrackName), for the app's lap record (MoTeC lap fix).

Active Reset patch 35 (v0.19.6) - the LMU version in a saved checkpoint
  CaptureService.cs: Save writes "game": { "executable_sha256" } when the checkpoint has one (Checkpoint.Load already
    reads it), so the app can delete saved checkpoints kept on another LMU version.

Active Reset patch 36 (v0.19.8) - fuel / virtual-energy estimate probe (read only)
  ActiveResetEstimateProbe.cs (new) and two calls in ActiveResetLapProbe.cs: at saves, restores, when the lap distance
    wraps and when one of LMU's per-lap trackers changes, lap-probe.log gets the vehicle's line bookkeeping and the
    strategy record's fuel and virtual-energy trackers. LMU V1.5 hotfix 2 (exe 1cfbeb12) only. Nothing is written to the game.

Active Reset patch 37 (v0.19.9) - LMU's fuel / VE lap history put back after a restore
  ActiveResetLapHistory.cs (new) and CarStateService.ReadLapHistory (ActiveResetLapCount.cs): with each checkpoint the
    fuel and VE trackers of the car's strategy record (bytes 0x00..0xA8) are kept; after a restore (both engines) they
    are written back if they are still the same objects, the car is the same and it has not crossed the line since.
    LMU V1.5 hotfix 2 (exe 1cfbeb12) only.
  v0.19.11: also into new trackers (LMU rebuilt the car since the save, e.g. the restore from before the pits);
    another session is told by the session clock and the lap count instead of the tracker pointers.
  v0.19.12: LapHistory.Clean - near-zero laps (< 0.002 or < 1/4 of the biggest) are left out of the 3-lap ring
    (floats 30..32, and the same value at 33..35) and +0xA0/+0xA4 (and +0x98 if it was one) worked out again.

Active Reset patch 38 (v0.19.15) - lighter shared-memory reads
  SharedMemoryReader.ReadCar and ReadLapScoring copy only what they read (the player flags, the scoring info, the
    scoring entries of the cars in the session and, for ReadCar, the player's telemetry entry) in one hold of LMU's
    lock, instead of the whole 325 KB layout; the field offsets ReadCar needs are looked up in the layout once per
    reader. Read() still copies everything. GasLayout.For parses car-seeds.json again only when the file changed.

Active Reset patch 39 (v0.20.2) - fuel / VE lap history repaired after a restore
  LapHistory.Crossing and LapHistory.Repair: after every restore the app watches LMU's next two line crossings (at most
    3 minutes) and takes a "lap" that used next to nothing out of both live trackers (LapHistory.Clean). When the 3-lap
    ring is then empty, the older laps of the second ring stand in for the average. Only on LMU builds whose tracker
    layout is known.

Active Reset patch 40 (v0.20.4) - raw read of the car's physics object
  CarStateService.ReadPhysicsBlock: a read-only copy of the start of the player car's physics object, for the app's
    setup check (which setup values the exact restore after the pits sets back). Nothing is written.

Active Reset patch 41 (v0.21.0) - custom livery cars can be chosen
  LmuSessionClient.ChangeAsync "car": a car that is not in LMU's main car list (getAllVehicles) is accepted when LMU's car
    list (rest/race/car) has an owned entry whose car file name is that id - the "Custom Team #397" cars, which LMU's own
    car selection picks by that name.
  (v0.21.2) That car list is read straight from LMU's local menu interface (read-only), because it is not one of the
    menu calls LmuApiRoutes resolves.

Active Reset patch 42 (v0.21.4) - start without applying LMU's preset again
  LmuSessionClient.StartAsync: applyPreset = false skips refreshing setups and applying LMU's preset before the session
    is generated and loaded (the app uses it when LMU's car has a team livery: the preset names the car without its
    paint). onSave receives the generated session before it is loaded, for the app's log.

Active Reset patch 43 (v0.22.0) - team livery with the car, preset read and apply
  LmuSessionClient.ChangeAsync "car": paintBlobID, teamName and vehicleNumber are sent with the car when given (the body
    LMU's own car picker sends for a team livery). RequestPresetAsync / ApplyPresetAsync: LMU's session preset, read and
    put back (in LMU's main menu), for the app's launcher.

Active Reset patch 44 (v0.22.0) - session values written into LMU's preset at start
  LmuSessionClient.StartAsync: editPreset (only with applyPreset = false) changes LMU's session preset just before the
    session is generated from it (the app's launcher writes its track state, RealRoad time scale, race length and
    weather there). If LMU's generated session then differs from what was sent, the differences are passed to
    onDifference and LMU's generated session is loaded; without editPreset a difference still stops the start.

Active Reset patch 45 (v0.22.1) - LMU's main menu with the last session still loaded
  LmuSessionClient.AllowLoadedSession (default false): when true, the main-menu check also accepts LMU's main menu while
    its last session is still loaded (game state other than GSTATE_SETUP). The app's launcher sets it for its start and
    reads LMU's setup back afterwards.

Active Reset patch 44 addendum (v0.22.4): Differences is public, for the app to compare a preset it applied with LMU's read-back.

Active Reset patch 46 (v0.22.5) - LMU's own start order
  LmuSessionClient.StartAsync: editPreset also works with applyPreset = true (the edited preset is applied to LMU's
    menu; the menu-unchanged check is skipped then), and beforeApply runs between refreshsetups and applyPreset - where
    LMU's own singleplayer start sends the car with its team livery paint (SetCurrentVehicle). Order: refreshsetups,
    beforeApply, applyPreset, generateSaveFileFromSessionPreset, loadGame.

Active Reset patch 47 (v0.23.0) - position restore: shorter, with a second look
  DirectReset.Restore: waits until LMU's clock moves (at most 100 ms) instead of a fixed 50 ms; the checks at every
    boundary read the shared memory without decoding tyres and details (SharedMemoryReader.ReadBoundary). Up to two more
    tries, each in a pause of its own, when the state is not stable or IDirectResetExtension.WantsAnotherFrame says that
    a value did not match - only while nothing has been written. Both 25 ms waits, the stability check, the writes and
    their order are unchanged. DirectResetResult.Timing has the times for the log.
  CarStateRestore.Prepare can run again: every try starts from nothing. A value that fails in all three tries is not
    asked for again until a restore finds it.
  ProcessMemory.ReadMany (neighbouring tyre nodes in one read, single reads when that fails) and
    RequireWritableDataPages (one question per memory region while preparing; every write still makes its own check).
  The idea of a retry on a fresh frame is from Inactive Reset v0.6.0.

Active Reset patch 48 (v0.23.1) - LMU's pit state for the exact restore (read only)
  Core/ActiveResetPitState.cs (PitPlace.Find): the addresses of pitState / pitFlag and countLapFlag of the player's car,
    from the same resolver the position restore uses. Sector's module clears them (sector-native restore/pit_state.h).
  LapMark.InPits: LMU's pit flag at the save. Nothing changes in the position restore.

Active Reset patch 49 (v0.24.0) - an optional pause before LMU goes on
  DirectReset.Restore has an optional beforeResume, called when everything is written and checked, still inside the
  restore's own physics pause. Without it nothing changes. Values, order and checks are the same as before.

Active Reset patch 50 (v0.24.1) - LMU's physics-pause switch on its own
  MotionLayout.FindPauseFlag / GameSession.FindPauseFlag: the switch by the same five code patterns as in the full layout,
    without the other fields. The full layout can't be found while Sector's module is active (its hook on the collision
    correction covers the start of a VehiclePendingCollision pattern). Only the app's pause after a restore uses it; the
    position restore still needs the full layout.
