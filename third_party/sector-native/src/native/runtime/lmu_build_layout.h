/*
 * LMU Active Reset change to Sector (MIT): every LMU-build-specific number of the reset module in one place.
 *
 * Sector's source names game fields by their offset in Steam build 25661166 (appBuild 14200). The macros below
 * keep those names in the code and translate them to the build selected at compile time:
 *   (default)                 Steam build 25661166, exe SHA-256 66942337...  - Sector's own values, unchanged
 *   LMU_LAYOUT_GENERATED      any other build: the values come from layouts\<id>.json (see layout_tool.py)
 *
 * Example - LMU build 7f23b14c (layouts\build-7f23b14c.json), from its code compared with 25661166:
 *   physics (HDV)   < 0x618 unchanged; wheel records 0x618 + w*0x6c0 (was 0x6b0); a wheel record gained 0x10 bytes
 *                   between +0x570 and +0x590 (+0x570 and below unchanged, +0x590 and up +0x10: the wheel inertia
 *                   update reads +0x4b8/+0x4f0/+0x130 as before and +0x5d8 at +0x5e8); everything from 0x20d8 (after the wheels) +0x40
 *   tyre model      < 0xcd0 unchanged, >= 0xcd0 +0x20
 *   tread node      stride 0x110 -> 0x120; < 0x60 unchanged, >= 0x60 +0x10; the thermal coefficients block at
 *                   +0x40 grew from 4 to 6 doubles (this build caches two more row coefficients per node)
 *   inner/outer cell stride 0x60 -> 0x70, coefficients 4 -> 6 doubles at +0x40
 *   lookup row      stride 0x1cc8 -> 0x1cd0; 8 bytes inserted before +0x1b0 (+0x98 and below unchanged)
 *   vehicle         collision export 0x159e8 -> 0x15a38 (+0x50 block), 0x16cf9.. -> +0x50, 0x17b28 -> +0x100,
 *                   scoring 0x1cec8 -> 0x1cfd8, 0x1cf9c -> 0x1d0ac, 0x440d8 -> 0x441e8 (+0x110)
 *   unchanged       rigid bodies, constraints (all four kinds), engine, gearbox, shaft, scoring record internals,
 *                   tyre contact surfaces
 */
#ifndef LMU_BUILD_LAYOUT_H
#define LMU_BUILD_LAYOUT_H

#if defined(LMU_LAYOUT_GENERATED)

/* Another LMU build: Build-SectorPack.ps1 generates this header from layouts\<id>.json (layout_tool.py). */
#include "lmu_layout_generated.h"

#else /* Steam build 25661166 */

#define LMU_LAYOUT_NAME "Steam build 25661166 (appBuild 14200)"
#define LMU_APP_BUILD 14200
#define LMU_NO_BODYWORK 0
#define LMU_EXE_SHA256                                                                             \
    {0x66, 0x94, 0x23, 0x37, 0x81, 0x3b, 0x30, 0x1b, 0x87, 0xd1, 0x2e, 0xdf, 0xa3, 0x30, 0xf3, 0x33,   \
     0x54, 0xa2, 0xa4, 0xb8, 0xcd, 0x9b, 0x04, 0x88, 0x85, 0xcb, 0xf7, 0x7e, 0xb6, 0xf9, 0x40, 0xcf}
#define LMU_RVA_SCORING_OWNER 0x1e194c8u
#define LMU_RVA_CONTACT_WORLD 0x1aa4090u
#define LMU_RVA_WORKER_LOCK 0x3b8a968u
#define LMU_RVA_CONTROL_LOCK 0x1a5a5c8u
#define LMU_RVA_GATE_LOCK 0x1a5a5f0u
#define LMU_RVA_VT_BAR 0x1807698u
#define LMU_RVA_VT_BALL 0x1807ba8u
#define LMU_RVA_VT_HINGE 0x1807d18u
#define LMU_RVA_VT_ORIENTATION 0x1808098u
#define LMU_RVA_VT_ENGINE 0x1793578u
#define LMU_RVA_OUTER_UPDATE 0xcd1f40u
#define LMU_RVA_DYNAMICS 0xecb4e0u
#define LMU_RVA_SCORE_UPDATE 0xcf19f0u
#define LMU_RVA_CONTACTS 0xef8880u
#define LMU_RVA_PHYSICS_CLEAR 0xed0b50u
#define LMU_RVA_PHYSICS_RECONSTRUCT 0xee32d0u
#define LMU_RVA_PHYSICS_DESTROY 0xee3320u
#define LMU_RVA_PHYSICS_CONSTRUCT 0xee35d0u
#define LMU_RVA_VEHICLE_DESTROY 0xf720e0u
#define LMU_RVA_VEHICLE_CONSTRUCT 0xf722c0u
#define LMU_RVA_SET_CONTROL 0xf73de0u
#define LMU_RVA_COLLISION_CORRECT 0xf4eac0u
#define LMU_RVA_COLLISION_PREPARE 0xf4e7b0u
#define LMU_RVA_COLLISION_SPATIAL_REFRESH 0xf702e0u
#define LMU_RVA_COLLISION_REMOVE_PAIRS 0xfedfa0u
#define LMU_PHYS(o) (o)
/* Active Reset: the pit limiter byte (physics +0x45E2), proven by the position restore's learner against telemetry on
 * the Alpine A424, Ferrari 499P and BMW M Hybrid V8. Generated layouts leave it undefined: no pit limiter restore
 * there until the byte is proven on that build. */
#define LMU_PIT_LIMITER 0x45e2u
#define LMU_WHEEL_BASE 0x618u
#define LMU_WHEEL_STRIDE 0x6b0u
#define LMU_WHEEL(r) (r)
#define LMU_TIRE(o) (o)
#define LMU_NODE_STRIDE 0x110u
#define LMU_NODE(o) (o)
#define LMU_CELL_STRIDE 0x60u
#define LMU_THERMAL_COEFFICIENTS 4
#define LMU_PUNCTURE_COEFFICIENTS 6
#define LMU_ROW_STRIDE 0x1cc8u
#define LMU_ROW(o) (o)
#define LMU_OWNER_PHYSICS 0x159a8u
#define LMU_VEH_EXPORT 0x159e8u
#define LMU_VEH_EXPORT_MASS 0x15a50u
#define LMU_VEH_COLLISION_BODY 0x16d00u
#define LMU_VEH_OVERLAP 0x16cf9u
#define LMU_VEH_PENDING 0x16cfau
#define LMU_VEH_ROAD 0x17b28u
#define LMU_VEH_SCORING 0x1cec8u
#define LMU_VEH_FAILURE 0x1cf9cu
#define LMU_VEH_FUEL_INITIAL 0x440d8u

#endif

/* Derived values, identical in form for every build. */
#define LMU_WHEEL_AT(w, r) (LMU_WHEEL_BASE + (w) * LMU_WHEEL_STRIDE + LMU_WHEEL(r))
#define LMU_NODE_BLOCK (7u * LMU_NODE_STRIDE)
#define LMU_ROW_LOOKUP_COUNT 1716u
#define LMU_VEH_EXPORT_MASS_REL (LMU_VEH_EXPORT_MASS - LMU_VEH_EXPORT)
#define LMU_THERMAL_COEFF_BYTES (8u * LMU_THERMAL_COEFFICIENTS)
#define LMU_PUNCTURE_COEFF_BYTES (8u * LMU_PUNCTURE_COEFFICIENTS)

#endif
