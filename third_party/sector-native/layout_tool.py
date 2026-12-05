"""LMU Active Reset - layout tool for the Sector source port (MIT, like Sector).

A layout file (layouts/<id>.json) holds everything that is specific to one LMU build: the exe identity that Sector's
runtime checks, the 15 hook targets with their prolog bytes, the game data addresses and how the game structures
moved compared with Steam build 25661166 (Sector's own build). This tool turns it into a C header, so a new LMU build
needs only a new layout file and no change to the C code.

  python layout_tool.py check  layouts/<id>.json
  python layout_tool.py header layouts/<id>.json <out.h>
  python layout_tool.py new    layouts/<base>.json <copy-log.txt> <new-id> ["name"]
  python layout_tool.py seeds  <layouts/<id>.json | sector> car-seeds/proven-25661166.json <out.json>

"new" copies the base layout (hook targets, addresses and structure values still to be updated for the new build)
and fills the identity (exe hash, appBuild, file hashes, UI bundle) from an app Copy log taken on the new build.
It marks the file "verified": false; Build-SectorPack.ps1 refuses such a file until the values have been checked.
"""
import json
import os
import re
import sys

# Hook targets in Sector's order (reset_hook_targets.h) and the RVA macro each one also defines.
TARGETS = [
    ("OuterUpdate", "OUTER_UPDATE"), ("Dynamics", "DYNAMICS"), ("ScoreUpdate", "SCORE_UPDATE"),
    ("Contacts", "CONTACTS"), ("PhysicsClear", "PHYSICS_CLEAR"), ("PhysicsReconstruct", "PHYSICS_RECONSTRUCT"),
    ("PhysicsDestroy", "PHYSICS_DESTROY"), ("PhysicsConstruct", "PHYSICS_CONSTRUCT"),
    ("VehicleDestroy", "VEHICLE_DESTROY"), ("VehicleConstruct", "VEHICLE_CONSTRUCT"), ("SetControl", "SET_CONTROL"),
    ("CollisionCorrect", "COLLISION_CORRECT"), ("CollisionPrepare", "COLLISION_PREPARE"),
    ("CollisionSpatialRefresh", "COLLISION_SPATIAL_REFRESH"), ("CollisionRemovePairs", "COLLISION_REMOVE_PAIRS"),
]
DATA = ["SCORING_OWNER", "CONTACT_WORLD", "WORKER_LOCK", "CONTROL_LOCK", "GATE_LOCK",
        "VT_BAR", "VT_BALL", "VT_HINGE", "VT_ORIENTATION", "VT_ENGINE"]
VEHICLE = ["OWNER_PHYSICS", "VEH_EXPORT", "VEH_EXPORT_MASS", "VEH_COLLISION_BODY", "VEH_OVERLAP", "VEH_PENDING",
           "VEH_ROAD", "VEH_SCORING", "VEH_FAILURE", "VEH_FUEL_INITIAL"]
# Sector's own values (Steam 25661166): the "from" side of every shift, used for sanity checks.
SECTOR = {"wheel_stride": 0x6b0, "node_stride": 0x110, "cell_stride": 0x60, "row_stride": 0x1cc8,
          "thermal_coefficients": 4, "puncture_coefficients": 6}


class LayoutError(Exception):
    pass


def num(value, what):
    if isinstance(value, bool):
        raise LayoutError(f"{what}: not a number")
    if isinstance(value, int):
        return value
    if isinstance(value, str) and re.fullmatch(r"0x[0-9a-fA-F]+|[0-9]+", value):
        return int(value, 0)
    raise LayoutError(f"{what}: expected a number like \"0x618\", got {value!r}")


def shifts(value, what):
    """[["0x618", "0x40"], ...]: offsets at or above 'from' move by 'delta' (the highest matching entry wins)."""
    if not isinstance(value, list):
        raise LayoutError(f"{what}: expected a list of [from, delta]")
    out = []
    for i, pair in enumerate(value):
        if not isinstance(pair, list) or len(pair) != 2:
            raise LayoutError(f"{what}[{i}]: expected [from, delta]")
        start, delta = num(pair[0], f"{what}[{i}] from"), num(pair[1], f"{what}[{i}] delta")
        if delta % 4 or delta < 0 or delta > 0x10000:
            raise LayoutError(f"{what}[{i}]: delta {delta:#x} looks wrong")
        if out and (start <= out[-1][0] or delta < out[-1][1]):
            raise LayoutError(f"{what}: entries must go up in 'from' and must not shrink")
        out.append((start, delta))
    return out


def shift_macro(name, entries):
    if not entries:
        return f"#define {name}(o) (o)"
    body = "(o)"
    for start, delta in entries:
        body = f"((o) >= {start:#x}u ? (o) + {delta:#x}u : {body})"
    return f"#define {name}(o) {body}"


def load(path):
    with open(path, encoding="utf-8") as f:
        spec = json.load(f)
    check(spec)
    return spec


def check(spec):
    for key in ("id", "name", "exe_sha256", "app_build", "targets", "layout", "files", "ui_contract"):
        if key not in spec:
            raise LayoutError(f"missing \"{key}\"")
    if not re.fullmatch(r"[a-z0-9][a-z0-9.-]{2,40}", spec["id"]):
        raise LayoutError("id: lower-case letters, digits, '-' and '.' only")
    if not re.fullmatch(r"[0-9a-fA-F]{64}", spec["exe_sha256"]):
        raise LayoutError("exe_sha256: expected 64 hex digits")
    if not 14000 <= num(spec["app_build"], "app_build") <= 99999:
        raise LayoutError("app_build looks wrong")
    names = [t.get("name") for t in spec["targets"]]
    if names != [n for n, _ in TARGETS]:
        raise LayoutError("targets: expected exactly these, in this order: " + ", ".join(n for n, _ in TARGETS))
    for t in spec["targets"]:
        if not re.fullmatch(r"[0-9a-fA-F]{32}", t.get("prolog", "")):
            raise LayoutError(f"target {t['name']}: prolog must be 16 bytes as 32 hex digits")
        if not 0x1000 <= num(t.get("rva"), f"target {t['name']} rva") < 0x10000000:
            raise LayoutError(f"target {t['name']}: rva looks wrong")
    lay = spec["layout"]
    for key in DATA:
        num(lay.get("data", {}).get(key), f"layout.data.{key}")
    for key in VEHICLE:
        num(lay.get("vehicle", {}).get(key), f"layout.vehicle.{key}")
    shifts(lay.get("physics_shifts"), "layout.physics_shifts")
    shifts(lay.get("tire_shifts"), "layout.tire_shifts")
    for part, stride in (("wheel", "wheel_stride"), ("node", "node_stride"), ("row", "row_stride")):
        sec = lay.get(part)
        if not isinstance(sec, dict):
            raise LayoutError(f"missing layout.{part}")
        shifts(sec.get("shifts"), f"layout.{part}.shifts")
        value = num(sec.get("stride"), f"layout.{part}.stride")
        if value < SECTOR[stride] or value % 8:
            raise LayoutError(f"layout.{part}.stride {value:#x} looks wrong (Sector's build: {SECTOR[stride]:#x})")
    if num(lay.get("wheel", {}).get("base"), "layout.wheel.base") % 8:
        raise LayoutError("layout.wheel.base looks wrong")
    if num(lay.get("cell_stride"), "layout.cell_stride") < SECTOR["cell_stride"]:
        raise LayoutError("layout.cell_stride looks wrong")
    t, p = num(lay.get("thermal_coefficients"), "thermal"), num(lay.get("puncture_coefficients"), "puncture")
    if not (4 <= t <= 12 and 6 <= p <= 16):
        raise LayoutError("coefficient counts look wrong")
    if not isinstance(lay.get("no_bodywork"), bool):
        raise LayoutError("layout.no_bodywork must be true or false")
    if "pit_limiter" in lay:
        # Active Reset v0.14.10: the pit limiter byte in this build's physics object (Sector's build: 0x45e2). Only set
        # it once the position restore's learner proved it on this build (Copy log: "pit limiter: physics+0x...").
        value = num(lay["pit_limiter"], "layout.pit_limiter")
        if not 0x618 <= value < 0x10000:
            raise LayoutError(f"layout.pit_limiter {value:#x} looks wrong (Sector's build: 0x45e2)")
    if len(spec["files"]) != 5 or not all(re.fullmatch(r"[0-9A-Fa-f]{64}", f.get("sha256", "")) for f in spec["files"]):
        raise LayoutError("files: expected the 5 files with their SHA-256 (from a Copy log)")
    ui = spec["ui_contract"]
    if not (ui.get("member") and re.fullmatch(r"[0-9a-f]{64}", ui.get("sha256", "")) and int(ui.get("size", 0)) > 0):
        raise LayoutError("ui_contract: member, size and sha256 needed (from a Copy log)")
    if spec["files"][0]["sha256"].lower() != spec["exe_sha256"].lower():
        raise LayoutError("files[0] (Le Mans Ultimate.exe) does not match exe_sha256")


def header(spec):
    lay = spec["layout"]
    exe = bytes.fromhex(spec["exe_sha256"])
    out = [
        f"/* Generated by layout_tool.py from layouts/{spec['id']}.json - do not edit, change the layout file. */",
        "#ifndef LMU_LAYOUT_GENERATED_H", "#define LMU_LAYOUT_GENERATED_H",
        f"#define LMU_LAYOUT_NAME {json.dumps(spec['name'] + ' (appBuild ' + str(num(spec['app_build'], '')) + ')')}",
        f"#define LMU_APP_BUILD {num(spec['app_build'], '')}",
        f"#define LMU_NO_BODYWORK {1 if lay['no_bodywork'] else 0}",
        "#define LMU_EXE_SHA256 {" + ", ".join(f"0x{b:02x}" for b in exe) + "}",
    ]
    for key in DATA:
        out.append(f"#define LMU_RVA_{key} {num(lay['data'][key], key):#x}u")
    for t, (_, macro) in zip(spec["targets"], TARGETS):
        out.append(f"#define LMU_RVA_{macro} {num(t['rva'], macro):#x}u")
    out.append(shift_macro("LMU_PHYS", shifts(lay["physics_shifts"], "")))
    if "pit_limiter" in lay:  # otherwise no pit limiter restore on this build (checkpoint_pit_limiter.h)
        out.append(f"#define LMU_PIT_LIMITER {num(lay['pit_limiter'], ''):#x}u")
    out.append(f"#define LMU_WHEEL_BASE {num(lay['wheel']['base'], ''):#x}u")
    out.append(f"#define LMU_WHEEL_STRIDE {num(lay['wheel']['stride'], ''):#x}u")
    out.append(shift_macro("LMU_WHEEL", shifts(lay["wheel"]["shifts"], "")))
    out.append(shift_macro("LMU_TIRE", shifts(lay["tire_shifts"], "")))
    out.append(f"#define LMU_NODE_STRIDE {num(lay['node']['stride'], ''):#x}u")
    out.append(shift_macro("LMU_NODE", shifts(lay["node"]["shifts"], "")))
    out.append(f"#define LMU_CELL_STRIDE {num(lay['cell_stride'], ''):#x}u")
    out.append(f"#define LMU_THERMAL_COEFFICIENTS {num(lay['thermal_coefficients'], '')}")
    out.append(f"#define LMU_PUNCTURE_COEFFICIENTS {num(lay['puncture_coefficients'], '')}")
    out.append(f"#define LMU_ROW_STRIDE {num(lay['row']['stride'], ''):#x}u")
    out.append(shift_macro("LMU_ROW", shifts(lay["row"]["shifts"], "")))
    for key in VEHICLE:
        out.append(f"#define LMU_{key} {num(lay['vehicle'][key], key):#x}u")
    out.append("#define LMU_GENERATED_TARGETS \\")
    rows = []
    for t in spec["targets"]:
        prolog = ", ".join(f"0x{b:02x}" for b in bytes.fromhex(t["prolog"]))
        rows.append(f"    {{{num(t['rva'], ''):#x}, {{{prolog}}}}} /* {t['name']} */")
    out.append(", \\\n".join(rows))
    out += ["#endif", ""]
    return "\n".join(out)


def parse_copy_log(text):
    files, ui, app_build = [], [], None
    for line in text.splitlines():
        line = line.strip()
        m = re.match(r"file (.+) size (\d+) sha256 ([0-9A-Fa-f]{64})$", line)
        if m:
            files.append({"relative_path": m.group(1), "size": int(m.group(2)), "sha256": m.group(3).upper()})
        m = re.match(r"ui (\S+) size (\d+) sha256 ([0-9a-fA-F]{64}) getIsSingleplayer (\w+) SETTING_GRANDPRIX (\w+)", line)
        if m and m.group(4) == "True" and m.group(5) == "True":
            ui.append({"member": m.group(1), "size": int(m.group(2)), "sha256": m.group(3).lower()})
        m = re.match(r"appBuild (\d+)", line)
        if m:
            app_build = int(m.group(1))
    if len(files) != 5:
        raise LayoutError(f"the Copy log has {len(files)} 'file' lines in its build identity section, expected 5")
    if len(ui) != 1:
        raise LayoutError(f"the Copy log lists {len(ui)} UI bundles with the offline check, expected 1")
    if not app_build:
        raise LayoutError("the Copy log has no appBuild line (LMU must be running when Copy log is pressed)")
    return files, ui[0], app_build


def new(base_path, log_path, new_id, name=None):
    base = load(base_path)
    with open(log_path, encoding="utf-8", errors="replace") as f:
        files, ui, app_build = parse_copy_log(f.read())
    spec = dict(base)
    spec["layout"] = dict(base["layout"])
    spec["layout"].pop("pit_limiter", None)  # must be proven again on the new build
    spec["id"] = new_id
    spec["name"] = name or f"LMU (exe {files[0]['sha256'][:8].lower()})"
    spec["exe_sha256"] = files[0]["sha256"].lower()
    spec["app_build"] = app_build
    spec["files"], spec["ui_contract"] = files, ui
    spec["identity_source"] = f"Copy log {log_path}"
    spec["verified"] = False
    spec["note"] = f"Copied from {base['id']}: hook targets, data addresses and layout still to be checked for this build."
    check(spec)
    return spec


SECTOR_EXE = "66942337813b301b87d12edfa330f33354a2a4b8cd9b048885cbf77eb6f940cf"


def seeds(spec, proven):
    """Car-state starting places for the app's position restore, translated from Sector's build to this layout.
    spec None = Sector's own build. Output: CarSlot records per value id, as the app saves learned places."""
    if spec is None:
        phys_shifts, base, stride, wheel_shifts, exe, vehicle_ok = [], 0x618, 0x6b0, [], SECTOR_EXE, True
        tire_shifts = []
    else:
        lay = spec["layout"]
        phys_shifts = shifts(lay["physics_shifts"], "")
        base, stride = num(lay["wheel"]["base"], ""), num(lay["wheel"]["stride"], "")
        wheel_shifts = shifts(lay["wheel"]["shifts"], "")
        tire_shifts = shifts(lay["tire_shifts"], "")
        exe, vehicle_ok = spec["exe_sha256"].lower(), False      # the vehicle structure is not described by a layout

    def shift(entries, o):
        d = 0
        for start, delta in entries:
            if o >= start:
                d = delta
        return o + d

    def slot(region, offset, item):
        return {"Region": region, "Pointer": -1, "Offset": offset, "Width": int(item["width"]),
                "Scale": float(item["scale"]), "Bias": float(item["bias"])}

    out = {}
    for item in proven["physics"]:
        o = num(item["offset"], "physics offset")
        if 0x618 <= o < 0x20d8:
            raise LayoutError(f"{item['id']}: {o:#x} is inside the wheel records - list it under 'wheel'")
        out.setdefault(item["id"], []).append(slot(1, shift(phys_shifts, o), item))
    for item in proven["wheel"]:
        r = num(item["offset"], "wheel offset")
        for w in range(4):
            out.setdefault(f"{item['kind']}{w}", []).append(slot(1, base + w * stride + shift(wheel_shifts, r), item))
    rejected = {}
    if vehicle_ok:
        for item in proven.get("vehicle_sector_build_only", []):
            out.setdefault(item["id"], []).append(slot(0, num(item["offset"], "vehicle offset"), item))
        # places that matched the telemetry but did not hold a restored value: the app never learns them
        for item in proven.get("does_not_hold_sector_build_only", []):
            rejected.setdefault(item["id"], []).append(slot(0, num(item["offset"], "vehicle offset"), item))
    # v0.13.1: the tyre gas and rim places of the position restore (Sector's build: wheel record + 0x3E8 -> tyre,
    # tyre + 0xFB0 gas, wheel record + 0x3F0 rim), moved with this layout. The app uses them only for this exact exe.
    tyre = {"wheel_base": hex(base), "wheel_stride": hex(stride),
            "tyre_pointer": hex(shift(wheel_shifts, 0x3E8)), "rim": hex(shift(wheel_shifts, 0x3F0)),
            "gas": hex(shift(tire_shifts, 0xFB0))}
    result = {"exe_sha256": exe, "layout": spec["id"] if spec else "sector-25661166", "quantities": out, "tyre": tyre}
    if rejected:
        result["rejected"] = rejected
    return result


def main(argv):
    try:
        if len(argv) == 2 and argv[0] == "check":
            spec = load(argv[1])
            print(f"OK: {spec['id']} ({spec['name']}), verified: {spec.get('verified', True)}")
        elif len(argv) == 3 and argv[0] == "header":
            spec = load(argv[1])
            with open(argv[2], "w", encoding="utf-8", newline="\n") as f:
                f.write(header(spec))
            print(f"Header written: {argv[2]}")
        elif len(argv) == 4 and argv[0] == "seeds":
            spec = None if argv[1] == "sector" else load(argv[1])
            with open(argv[2], encoding="utf-8") as f:
                result = seeds(spec, json.load(f))
            with open(argv[3], "w", encoding="utf-8", newline="\n") as f:
                json.dump(result, f, indent=1)
                f.write("\n")
            print(f"Car-state seeds written: {argv[3]} ({sum(len(v) for v in result['quantities'].values())} places)")
        elif len(argv) in (4, 5) and argv[0] == "new":
            spec = new(*argv[1:])
            path = os.path.join(os.path.dirname(os.path.abspath(argv[1])), spec["id"] + ".json")
            if os.path.exists(path):
                raise LayoutError(f"{path} already exists")
            with open(path, "w", encoding="utf-8", newline="\n") as f:
                json.dump(spec, f, indent=2)
                f.write("\n")
            print(f"New layout written: {path} (appBuild {spec['app_build']}, exe {spec['exe_sha256'][:8]}) - not verified yet")
        else:
            print(__doc__)
            return 2
    except (LayoutError, OSError, ValueError) as error:
        print(f"Layout error: {error}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
