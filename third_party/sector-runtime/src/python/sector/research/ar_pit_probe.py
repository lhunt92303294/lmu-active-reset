"""LMU Active Reset - pit test (read-only).

Runs Sector's snapshot observer (v28, built from source by the release workflow) for the whole drive and compares the
car's full physics state - the same parts Sector's exact restore works with - at three moments:
  * when a checkpoint is saved ("save" on stdin from the app),
  * after LMU rebuilt the car (garage / pits: the car's topology token changes),
  * 1 s and 6 s after a restore ("restore" on stdin) - what the position restore did not bring back.
Each comparison goes to the log file (part of the app's Copy log). Nothing is written to the game; the observer only
reads, on LMU's physics thread, about once a second.
"""

import argparse
import ctypes
import hashlib
import json
import struct
import sys
import threading
import time
from ctypes import wintypes as W
from datetime import datetime
from pathlib import Path

from sector.paths import PROJECT_ROOT
from sector.observers.run_physics_observer import k, modules as _modules, load_observer


def modules(pid):
    # Windows refuses a module list now and then (error 24) while LMU loads or unloads a module: try again
    for attempt in range(20):
        try:
            return _modules(pid)
        except OSError:
            if attempt == 19:
                raise
            time.sleep(0.25)

KERNEL = ctypes.WinDLL("kernel32", use_last_error=True)
KERNEL.CreateFileMappingW.restype = W.HANDLE
KERNEL.CreateFileMappingW.argtypes = [W.HANDLE, ctypes.c_void_p, W.DWORD, W.DWORD, W.DWORD, W.LPCWSTR]
KERNEL.MapViewOfFile.restype = ctypes.c_void_p
KERNEL.MapViewOfFile.argtypes = [W.HANDLE, W.DWORD, W.DWORD, W.DWORD, ctypes.c_size_t]
KERNEL.GetTickCount64.restype = ctypes.c_uint64

DLL_NAME = "lmu-snapshot-observer-25661166-v28.dll"
MAGIC = 0x4C4D55534E503052
TYRES = ("FL", "FR", "RL", "RR")
# TirePersistentState: total_mass, sector_mass[8], cached_sector_inertia[3], update_phase, reserved, fb0, fb8, fc0
TYRE_FIELDS = (("total mass", 0, "d"), ("thermal fb0", 104, "d"), ("thermal fb8", 112, "d"), ("accumulated fc0", 120, "d"))
# the parts compared byte for byte (the order of the report)
PARTS = (
    ("tire_state", "tyre persistent state (mass, thermal fb0/fb8/fc0)"),
    ("tire_mass_cache", "tyre mass cache"),
    ("thermal_grid", "tyre temperature model (72 x 9 per tyre)"),
    ("tread_history", "tread history"),
    ("wheel_phase", "wheel rotation"),
    ("brake_state", "brake state"),
    ("powertrain", "powertrain"),
    ("transmission", "gearbox"),
    ("shift_observed", "gear shift"),
    ("powertrain_control", "powertrain control"),
    ("driveline_cache", "drivetrain cache"),
    ("driveline_outputs", "drivetrain outputs"),
    ("integration", "engine integration"),
    ("native_cache", "native cache"),
    ("history", "solver history"),
    ("bodies", "rigid bodies (positions, speeds, masses)"),
    ("recipes", "suspension joints (layout + geometry)"),
    ("memory", "joint force memory"),
    ("dependencies", "mechanical dependencies"),
    ("links", "mechanical links"),
)
# v0.15.5 setup check: the fields Sector's exact restore writes (vehicle_memory_bindings.c, Sector's own LMU build),
# compared between two garage rebuilds - a field that changes with the setup is written back to the checkpoint's value
# by a restore after the pits, unless the restore leaves it out (suspension joints, aero with another aero setup).
AERO_FIELDS = (0x39d8, 0x39f0, 0x3a08, 0x3a20, 0x3a38, 0x3a48, 0x40d8, 0x3c28, 0x3c20, 0x3bb8, 0x3bc8, 0x3df0, 0x3de8,
               0x3d98, 0x3da8, 0x4090, 0x3f60)
AERO_CONFIG = (0x41d0, 0x41d8, 0x41e0, 0x41e8, 0x41f0, 0x41f8, 0x4200, 0x4208, 0x4210, 0x4218, 0x4220, 0x4228, 0x4230,
               0x4238, 0x4240, 0x39e0, 0x39e8, 0x39f8, 0x3a00, 0x3a10, 0x3a18, 0x3a28, 0x3a30, 0x3a40, 0x3a50, 0x3a58,
               0x3a60, 0x3a68, 0x3a70, 0x3bc0, 0x3bd0, 0x3da0, 0x3db0)
PHYS_WRITTEN = ((0x448, 8), (0x450, 8), (0x18, 8), (0x20, 8), (0x30, 8), (0x38, 8), (0x46c8, 8), (0x48a0, 8), (0x48a8, 8),
                (0x48b0, 8), (0x48b8, 8), (0x48e8, 8), (0x48f0, 8), (0x48f8, 8), (0x49d8, 8), (0x4a18, 8), (0x4a58, 8),
                (0x46d0, 8), (0x46e0, 8), (0x46e8, 8), (0x4b38, 8), (0x4ac0, 8), (0x4668, 8), (0x50, 8), (0x4b30, 4),
                (0x4bb8, 4), (0x4ba8, 16), (0x4ae8, 8), (0x48, 8), (0x4810, 8), (0x4818, 8), (0x4820, 2), (0x4828, 24),
                (0x24b0, 24), (0x2500, 72), (0x4bc8, 48), (0x2498, 24), (0x2550, 24), (0x2648, 8),
                (0x4f8, 8), (0x500, 8), (0x520, 8), (0x528, 8), (0x45e2, 1))
WHEEL_WRITTEN = ((0x4b8, 8), (0x5d8, 8), (0x120, 16), (0x5e0, 32), (0x630, 8), (0x138, 8), (0x302, 1), (0x308, 32),
                 (0x3e0, 1), (0x3b8, 8), (0x3c8, 8), (0x300, 2), (0x3f0, 8))
TIRE_WRITTEN = ((8, 1), (0xfa0, 16), (0xc90, 64), (0x1088, 48), (0xc18, 8), (0xc20, 24), (0xc, 4), (0xfb0, 8), (0xfb8, 8),
                (0xfc0, 8), (0xce4, 12)) + tuple(f for s in range(8) for f in
                ((0x28 + s * 0x60, 8), (0x30 + s * 0x60, 24), (0x48 + s * 0x60, 24), (0x60 + s * 0x60, 16)))
ENGINE_WRITTEN = ((0x1f8, 8), (0x250, 8), (0x260, 8), (0x280, 8), (0x208, 56), (0x240, 12), (0x50, 8), (0x1b0, 8),
                  (0x98, 16), (0x108, 16))
GEARBOX_WRITTEN = ((0x64, 4),)

HEADER = ("root_count", "total_count", "constraint_count", "geometry_status", "memory_valid", "mechanical_status",
          "bank_status", "plan_status", "plan_fields", "binding_status", "thermal_plan_status", "terminal_failure")


class Probe:
    def __init__(self, pid, log):
        self.pid = pid
        self.log_path = Path(log)
        table_path = PROJECT_ROOT / "compatibility" / "pit-probe-v28.json"
        self.dll = (PROJECT_ROOT / "bin" / DLL_NAME).resolve()
        if not table_path.exists() or not self.dll.exists():
            raise SystemExit("pit test: the observer is not part of this build")
        self.t = json.loads(table_path.read_text(encoding="utf-8"))
        if hashlib.sha256(self.dll.read_bytes()).hexdigest() != self.t["dll_sha256"]:
            raise SystemExit("pit test: the observer module does not match its table")
        self.parts = {n: tuple(v) for n, v in self.t["parts"].items()}
        self.ipc = self.t["ipc"]
        self.lock = threading.Lock()
        self.latest = None          # (frame bytes, time)
        self.saved = None           # frame at the last save
        self.saved_at = None
        self.rebuilt_reported = None
        self.pending = []           # (due time, label) reports after a restore
        self.topo_seen = None       # v0.15.5 setup check: the car's topology now, frames since it changed
        self.topo_new = None
        self.topo_count = 0
        self.rebuild = None         # the first frames of the last rebuild (for the next one)
        self.view = None

    # ------------------------------------------------------------------ log
    def write(self, text):
        line = f"{datetime.now():%Y-%m-%d %H:%M:%S} {text}\n"
        try:
            if self.log_path.exists() and self.log_path.stat().st_size > 400_000:
                self.log_path.replace(self.log_path.with_suffix(".old.log"))
            with self.log_path.open("a", encoding="utf-8") as f:
                f.write(line)
        except OSError:
            pass
        try:
            print(text, flush=True)
        except (OSError, ValueError):
            pass  # the app stopped reading (it is closing this runner)

    # ------------------------------------------------------------------ ipc
    def _i32(self, name):
        return ctypes.c_int32.from_address(self.view + self.ipc[name])

    def _i64(self, name):
        return ctypes.c_int64.from_address(self.view + self.ipc[name])

    def beat(self):
        self._i64("heartbeat_ms").value = KERNEL.GetTickCount64()

    def attach(self):
        listed = modules(self.pid)
        if any("easyanticheat" in m["name"].lower() or m["name"].lower().startswith("eac") for m in listed):
            raise SystemExit("pit test: Easy Anti-Cheat is running - not loading the observer")
        size = self.t["ipc_size"]
        name = f"Local\\LMU_Snapshot25661166_v28_{self.pid}"
        mapping = KERNEL.CreateFileMappingW(W.HANDLE(-1), None, 4, 0, size, name)
        existed = ctypes.get_last_error() == 183
        if not mapping:
            raise SystemExit("pit test: no shared memory for the observer")
        self.view = KERNEL.MapViewOfFile(mapping, 0xF001F, 0, 0, size)
        if not self.view:
            raise SystemExit("pit test: the observer's shared memory can't be mapped")
        resident = any(m["name"].lower() == DLL_NAME for m in listed)
        if not existed or not resident:
            ctypes.memset(self.view, 0, 64)
            struct.pack_into("<QQQ", (ctypes.c_char * 24).from_address(self.view), 0, MAGIC, 1, self.pid)
        self._i32("stop").value = 0
        self._i32("allow_observation").value = 0
        self.beat()
        if not resident:
            handle = k.OpenProcess(0x43A, False, self.pid)
            if not handle:
                raise SystemExit("pit test: LMU can't be opened (run both normally, not as administrator)")

            class Beat:  # load_observer keeps the heartbeat alive through this while LMU loads the module
                def __setattr__(_, n, v):
                    if n == "heartbeat_ms":
                        self.beat()
            try:
                load_observer(handle, self.pid, self.dll, Beat())
            except OSError:
                # load_observer checks the module list once more after loading; that list can be refused (error 24)
                if not any(m["name"].lower() == DLL_NAME for m in modules(self.pid)):
                    raise
            finally:
                k.CloseHandle(handle)
        deadline = time.monotonic() + 8
        while time.monotonic() < deadline:
            self.beat()
            if self._i32("status").value == 2:
                break
            time.sleep(0.05)
        status, error = self._i32("status").value, self._i32("error").value
        if status != 2:
            raise SystemExit(f"pit test: the observer did not start (status {status}, error {error})")
        self._i32("allow_observation").value = 1
        self.write(f"pit test: observer running in LMU (pid {self.pid}){' - reused' if resident else ''}")

    def read_frame(self):
        seq = self._i64("sequence")
        for _ in range(4):
            a = seq.value
            if a % 2:
                time.sleep(0.002)
                continue
            data = ctypes.string_at(self.view + self.t["ipc_frame"], self.t["frame_size"])
            if seq.value == a:
                return a, data
        return None, None

    # ------------------------------------------------------------------ frames
    def u64(self, frame, part):
        off, _ = self.parts[part]
        return struct.unpack_from("<Q", frame, off)[0]

    def part(self, frame, name):
        off, size = self.parts[name]
        return frame[off:off + size]

    def valid(self, frame):
        return frame is not None and self.u64(frame, "total_count") > 0 and self.u64(frame, "memory_valid") == 1

    def compare(self, title, a, b):
        out = [f"== {title} =="]
        hdr = []
        for h in HEADER:
            x, y = self.u64(a, h), self.u64(b, h)
            hdr.append(f"{h} {x}" if x == y else f"{h} {x} -> {y}")
        out.append("  " + ", ".join(hdr))
        for tok in ("topology_token", "configuration_token"):
            x, y = self.u64(a, tok), self.u64(b, tok)
            out.append(f"  {tok.replace('_', ' ')}: {'same' if x == y else 'CHANGED'} ({x:016x} -> {y:016x})")
        # structure: body masses (first 32 bytes of each body) and joint layout (kind + the two bodies)
        n = min(self.u64(a, "total_count"), self.u64(b, "total_count"), 32)
        bs = self.t["body_size"]
        ba, bb = self.part(a, "bodies"), self.part(b, "bodies")
        mass_diff = [i for i in range(n) if ba[i * bs:i * bs + 32] != bb[i * bs:i * bs + 32]]
        out.append(f"  body masses: {'same' if not mass_diff else 'differ for bodies ' + str(mass_diff)} ({n} bodies)")
        r = self.t["recipe"]
        ra, rb = self.part(a, "recipes"), self.part(b, "recipes")
        c = min(self.u64(a, "constraint_count"), self.u64(b, "constraint_count"), 64)
        layout_diff, geo_diff = [], []
        for i in range(c):
            pa, pb = ra[i * r["size"]:(i + 1) * r["size"]], rb[i * r["size"]:(i + 1) * r["size"]]
            key = slice(r["body_indices"], r["kind"] + 4)
            if pa[key] != pb[key]:
                layout_diff.append(i)
            g = slice(r["geometry"], r["geometry"] + r["geometry_size"])
            if pa[g] != pb[g]:
                geo_diff.append(i)
        out.append(f"  joint layout: {'same' if not layout_diff else 'differs at ' + str(layout_diff)}; "
                   f"joint geometry: {'same' if not geo_diff else f'{len(geo_diff)} of {c} differ'} ({c} joints)")
        # every part, byte for byte
        for name, label in PARTS:
            pa, pb = self.part(a, name), self.part(b, name)
            d = sum(1 for x, y in zip(pa, pb) if x != y)
            out.append(f"  {label}: {'same' if d == 0 else f'differs ({d} of {len(pa)} bytes)'}")
        # the tyre values Sector keeps on each tyre (what keeps the pressure after a restore?)
        ta, tb = self.part(a, "tire_state"), self.part(b, "tire_state")
        size = len(ta) // 4
        for w in range(4):
            vals = []
            for label, off, fmt in TYRE_FIELDS:
                x = struct.unpack_from("<" + fmt, ta, w * size + off)[0]
                y = struct.unpack_from("<" + fmt, tb, w * size + off)[0]
                vals.append(f"{label} {x:.6g}" + ("" if x == y else f" -> {y:.6g}"))
            out.append(f"  {TYRES[w]} tyre: " + ", ".join(vals))
        self.write("\n".join(out))

    # ------------------------------------------------------------------ setup check (v0.15.5)
    @staticmethod
    def _value(raw, off, size):
        b = raw[off:off + size]
        if size == 8:
            return f"{struct.unpack('<d', b)[0]:.9g}"
        if size == 4:
            return f"{struct.unpack('<f', b)[0]:.7g}/{struct.unpack('<i', b)[0]}"
        if size in (1, 2):
            return str(int.from_bytes(b, "little"))
        return "[" + ", ".join(f"{struct.unpack_from('<d', b, i)[0]:.6g}" for i in range(0, size - size % 8, 8)) + \
               ("" if size % 8 == 0 else f", +{size % 8} bytes {b[size - size % 8:].hex()}") + "]"

    def _diff(self, label, ra, rb, fields, base=0):
        out = []
        for off, size in fields:
            a, b = ra[base + off:base + off + size], rb[base + off:base + off + size]
            if a != b:
                out.append(f"    {label}+0x{off:x}: {self._value(ra, base + off, size)} -> {self._value(rb, base + off, size)}")
        return out

    def compare_setup(self, a, b):
        """Two garage rebuilds: the fields the exact restore writes that are not the same in the two new cars."""
        out = ["== Setup check: this rebuild vs the previous rebuild (fields Sector's exact restore writes) =="]
        out.append(f"  configuration token: {self.u64(a, 'configuration_token'):016x} -> {self.u64(b, 'configuration_token'):016x}")
        pa, pb = self.part(a, "raw_physics"), self.part(b, "raw_physics")
        if not any(pa) or not any(pb):
            out.append("  (no physics bytes - the observer of this app version has none)")
            self.write("\n".join(out))
            return
        aero = sum(1 for o in AERO_CONFIG if pa[o:o + 8] != pb[o:o + 8])
        out.append(f"  aero setup values: {'same' if not aero else f'{aero} of {len(AERO_CONFIG)} differ (aero setup changed: kept after the pits)'}")
        lines = self._diff("aero (left out when the aero setup changed)", pa, pb, [(o, 8) for o in AERO_FIELDS])
        lines += self._diff("physics", pa, pb, PHYS_WRITTEN)
        for w in range(4):
            lines += self._diff(f"{TYRES[w]} wheel", pa, pb, WHEEL_WRITTEN, 0x618 + w * 0x6b0)
        ta, tb = self.part(a, "raw_tires"), self.part(b, "raw_tires")
        size = len(ta) // 4
        for w in range(4):
            lines += self._diff(f"{TYRES[w]} tyre", ta[w * size:(w + 1) * size], tb[w * size:(w + 1) * size], TIRE_WRITTEN)
        lines += self._diff("engine", self.part(a, "raw_engine"), self.part(b, "raw_engine"), ENGINE_WRITTEN)
        lines += self._diff("gearbox", self.part(a, "raw_gearbox"), self.part(b, "raw_gearbox"), GEARBOX_WRITTEN)
        n = min(self.u64(a, "total_count"), self.u64(b, "total_count"), 32)
        bs = self.t["body_size"]
        ba, bb = self.part(a, "bodies"), self.part(b, "bodies")
        for i in range(n):
            x, y = ba[i * bs:i * bs + 32], bb[i * bs:i * bs + 32]
            if x != y:
                lines.append(f"    body {i} mass/inertia: {self._value(ba, i * bs, 32)} -> {self._value(bb, i * bs, 32)}")
        other = sum(1 for i in range(0, len(pa) - 7, 8) if pa[i:i + 8] != pb[i:i + 8])
        out.append(f"  written fields that differ: {len(lines)}; all 8-byte words of the physics object that differ: {other}")
        out += lines[:200]
        if len(lines) > 200:
            out.append(f"    ... {len(lines) - 200} more")
        self.write("\n".join(out))

    def track_rebuild(self, frame):
        topo = self.u64(frame, "topology_token")
        if self.topo_seen is None:
            self.topo_seen = topo
            return
        if topo == self.topo_seen:
            self.topo_new, self.topo_count = None, 0
            return
        if topo != self.topo_new:
            self.topo_new, self.topo_count = topo, 0
        self.topo_count += 1
        if self.topo_count < 3:
            return
        self.topo_seen, self.topo_new, self.topo_count = topo, None, 0
        if "raw_physics" not in self.parts:
            return
        if self.rebuild is None:
            self.write("pit test: setup check - first rebuild kept; the next pit visit is compared with it")
        else:
            self.compare_setup(self.rebuild, frame)
        self.rebuild = frame

    # ------------------------------------------------------------------ commands from the app
    def commands(self):
        for line in sys.stdin:
            cmd = line.strip().lower()
            now = time.monotonic()
            with self.lock:
                if cmd == "save":
                    self.pending.append((now + 1.5, "save"))
                elif cmd == "restore":
                    self.pending.append((now + 1.0, "1 s after the restore"))
                    self.pending.append((now + 6.0, "6 s after the restore"))
                elif cmd == "quit":
                    break
        with self.lock:
            self.pending.append((0, "quit"))

    def run(self):
        self.attach()
        threading.Thread(target=self.commands, daemon=True).start()
        last_seq = None
        stable = 0
        while True:
            self.beat()
            if self._i32("status").value != 2:
                self.write(f"pit test: the observer stopped (status {self._i32('status').value}, error {self._i32('error').value})")
                return
            seq, frame = self.read_frame()
            if frame is not None and seq != last_seq:
                last_seq = seq
                if self.valid(frame):
                    self.latest = (frame, time.monotonic())
                    self.track_rebuild(frame)
                    if self.saved is not None:
                        same = self.u64(frame, "topology_token") == self.u64(self.saved, "topology_token")
                        stable = 0 if same else stable + 1
                        if stable == 3 and self.rebuilt_reported != self.u64(frame, "topology_token"):
                            self.rebuilt_reported = self.u64(frame, "topology_token")
                            self.compare("LMU rebuilt the car: the checkpoint's state vs the rebuilt car", self.saved, frame)
            now = time.monotonic()
            with self.lock:
                due = [p for p in self.pending if p[0] <= now]
                self.pending = [p for p in self.pending if p[0] > now]
            for _, label in due:
                if label == "quit":
                    self._i32("allow_observation").value = 0
                    self._i32("stop").value = 1
                    self.write("pit test: stopped")
                    return
                if self.latest is None:
                    self.write(f"pit test: {label} - no frame from the observer yet")
                    continue
                frame, at = self.latest
                if now - at > 3:
                    self.write(f"pit test: {label} - the last frame is {now - at:.0f} s old (car not driving?)")
                    continue
                if label == "save":
                    self.saved, self.saved_at, self.rebuilt_reported, stable = frame, datetime.now(), None, 0
                    self.write(f"pit test: checkpoint state kept (topology {self.u64(frame, 'topology_token'):016x}, "
                               f"configuration {self.u64(frame, 'configuration_token'):016x}, "
                               f"{self.u64(frame, 'total_count')} bodies, {self.u64(frame, 'constraint_count')} joints)")
                    self.write("  " + save_check(self.u64(frame, "bank_status")))
                elif self.saved is not None:
                    self.compare(f"{label}: the checkpoint's state vs now", self.saved, frame)
            time.sleep(0.05)


STAGES = {1: "engine / solver history / mechanical chain", 2: "tyre thermal + tread history", 3: "wheel phase",
          4: "brakes", 5: "driveline cache", 6: "driveline outputs", 7: "powertrain control", 8: "shift transient"}
CHAIN = {1: "checkpoint_engine_integration.c", 2: "checkpoint_solver_history.c", 3: "checkpoint_cached_mass.c",
         4: "checkpoint_transmission_partial.c", 5: "checkpoint_vehicle_partial.c", 6: "checkpoint_persistent_bank.c",
         7: "checkpoint_bank.c"}


def save_check(status):
    """Active Reset 0.13.3: Sector's own save check on this frame (the observer tags the stage that refused it)."""
    if status == 0:
        return "Sector's save check: passes"
    stage, rest = divmod(status, 1000000)
    if stage == 0:
        return f"Sector's save check: the observer compared with its own earlier save (result {status}, 0 = fine)"
    text = f"Sector's save check: REFUSED (code {status}) in {STAGES.get(stage, f'stage {stage}')}"
    if stage == 1 and rest:
        if rest >= 900000:
            text += f", result {rest - 900000} (not tagged)"
        else:
            f, line = divmod(rest, 10000)
            text += f", first failing check {CHAIN.get(f, f'file {f}')} line {line}"
    return text


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--pid", type=int, required=True)
    p.add_argument("--log", required=True)
    args = p.parse_args()
    probe = Probe(args.pid, args.log)
    try:
        probe.run()
    except SystemExit as e:
        probe.write(str(e))
        raise
    except Exception as e:  # diagnostics only: never take anything else down
        probe.write(f"pit test: failed - {type(e).__name__}: {e}")
        raise SystemExit(1)


if __name__ == "__main__":
    main()
