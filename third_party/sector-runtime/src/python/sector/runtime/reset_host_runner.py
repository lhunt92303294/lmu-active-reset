"""Explicitly commanded offline physical reset with no session expiry.

The observation gate supplies context evidence only. Native admission, lifecycle
epoch, typed plan preflight and contact reconstruction are
separate requirements inside the host. A restore additionally requires --allow-writes
and a successful preparation reported by this same running module.
"""

import argparse
import ctypes as C
import datetime
import hashlib
import json
from pathlib import Path
import subprocess
import struct
import time
import uuid
from urllib.error import URLError

from sector.telemetry.capture_context import PROJECT, KERNEL, get_json
from sector.telemetry.capture_preparation_steam25661166 import verify_telemetry
from sector.ar_build import APP_BUILD  # Active Reset: build packs
from sector.telemetry.context_gate import assess_player_observation
from sector.research.probe_contacts_14200 import context
from sector.observers.run_physics_observer import k, modules, read_process, load_observer
from sector.runtime.resident_identity import HOST_REVISION, NO_PHYSICS_STEP
from sector.ar_sessions import waiting_text  # Active Reset: also race-weekend sessions
from sector.ar_pit import app_carry_restore as _app_carry_restore  # Active Reset: through the pits
from sector.ar_pit import app_hold as _app_hold  # Active Reset: the pause after a restore

MAGIC = 0x4C4D555253543031


class Report(C.Structure):
    _fields_ = (
        [
            (name, C.c_uint64)
            for name in (
                "action",
                "result",
                "fields",
                "forward_writes",
                "recovery_writes",
                "flow_result",
                "cause",
                "contact_mask",
                "contact_calls",
                "saves",
                "loads",
                "callbacks",
                "pins",
                "epoch",
                "readable",
                "verified_fields",
                "mismatched_fields",
            )
        ]
        + [
            (name, C.c_double * 3)
            for name in (
                "saved_position",
                "before_position",
                "after_position",
            )
        ]
        + [("speed", C.c_double)]
    )


class LegacyIPC(C.Structure):
    _fields_ = [
        ("magic", C.c_uint64),
        ("version", C.c_uint64),
        ("pid", C.c_uint64),
        ("stop", C.c_int32),
        ("status", C.c_int32),
        ("heartbeat_ms", C.c_int64),
        ("allow", C.c_int32),
        ("permit_writes", C.c_int32),
        ("owner_thread", C.c_uint64),
        ("request_id", C.c_int64),
        ("request_action", C.c_int64),
        ("request_tick", C.c_int64),
        ("report_sequence", C.c_int64),
        ("completed_id", C.c_int64),
        ("error", C.c_int32),
        ("reserved", C.c_int32),
        ("report", Report),
        ("physical_field_write_attempts", C.c_int64),
    ]

    @property
    def allow_observation(self):
        return self.allow

    @property
    def physics_writes(self):
        return self.physical_field_write_attempts


class BodyworkIPC(LegacyIPC):
    _fields_ = [
        (f"bodywork_{name}", C.c_uint64)
        for name in (
            "result",
            "components",
            "meshes",
            "vertex_bytes",
            "attempted_writes",
            "verified_writes",
            "recovery_writes",
        )
    ]


class IPC(BodyworkIPC):
    _fields_ = [
        (f"bodywork_{name}", C.c_uint64)
        for name in ("check", "component_index", "mesh_index", "mesh_flags")
    ] + [("bodywork_observed", C.c_int64), ("bodywork_limit", C.c_int64)]


BODYWORK_CHECKS = (
    "none",
    "graphics_root_range",
    "component_count",
    "component_array_range",
    "damage_value",
    "replay_component",
    "dirty_flag",
    "damage_event_count",
    "part_count",
    "part_array_range",
    "mesh_object_range",
    "vertex_count",
    "vertex_budget",
    "submesh_count",
    "vertex_buffer_range",
    "original_buffer_range",
    "submesh_array_range",
    "overlapping_restore_spans",
)

assert C.sizeof(Report) == 216 and C.sizeof(LegacyIPC) == 328
assert C.sizeof(BodyworkIPC) == 384 and C.sizeof(IPC) == 432


def ipc_type_for_magic(magic):
    revision = magic - 0x4C4D555253543030
    return LegacyIPC if revision <= 20 else BodyworkIPC if revision <= 22 else IPC


def bodywork_diagnostics(ipc):
    if ipc.magic < 0x4C4D555253543030 + 21:
        return {}
    row = {name: getattr(ipc, name) for name, _ in BodyworkIPC._fields_}
    if ipc.magic >= 0x4C4D555253543030 + 23:
        row.update({name: getattr(ipc, name) for name, _ in IPC._fields_})
        code = ipc.bodywork_check
        row["bodywork_check_name"] = (
            BODYWORK_CHECKS[code] if code < len(BODYWORK_CHECKS) else "unknown"
        )
    return row


def as_dict(report):
    return {
        name: list(getattr(report, name))
        if isinstance(getattr(report, name), C.Array)
        else getattr(report, name)
        for name, _ in report._fields_
    }


def context_attempt(ipc, hotkeys, reasons, fetch=get_json, clock=KERNEL.GetTickCount64):
    """A failed transport read revokes admission without killing the runner."""
    try:
        before = fetch("/navigation/state")["state"]
        game = fetch("/rest/sessions/GetGameState")
        after = fetch("/navigation/state")["state"]
        return before, game, after
    except (TimeoutError, URLError, ConnectionError):
        ipc.allow = 0
        ipc.permit_writes = 0
        ipc.heartbeat_ms = clock()
        if hotkeys:
            hotkeys.pending = None
            hotkeys.armed = False
        reasons["context_transport_retry"] = reasons.get("context_transport_retry", 0) + 1
        return None


def final_acknowledgement(view, ipc, last_id):
    sequence = ipc.report_sequence
    copy = type(ipc).from_buffer_copy(C.string_at(view, C.sizeof(ipc)))
    if (
        sequence & 1
        or copy.report_sequence != ipc.report_sequence
        or copy.report_sequence != sequence
        or copy.completed_id <= last_id
    ):
        return None
    row = as_dict(copy.report)
    row.update(bodywork_diagnostics(copy))
    row.update(
        id=copy.completed_id, physical_field_write_attempts=copy.physical_field_write_attempts
    )
    return row


def process_exit_code(handle):
    """Query the original process handle, even after its PID has been reused."""
    query = k.GetExitCodeProcess
    query.argtypes = [C.c_void_p, C.POINTER(C.c_uint32)]
    query.restype = C.c_int
    code = C.c_uint32()
    if not query(handle, C.byref(code)):
        raise C.WinError(C.get_last_error())
    return None if code.value == 259 else code.value  # STILL_ACTIVE


def shutdown_failure(previous, exit_code, status, restored):
    if exit_code is not None:
        return f"LMU process exited (code 0x{exit_code:08X}); hook restoration is unavailable"
    if status != 3 or not all(value is True for value in restored.values()):
        return previous or "Host quarantine or hook shutdown failure"
    return previous


def run(args):
    from sector.runtime.physical_reset_hotkeys import (
        HotkeyCommands,
        WindowsKeys,
        expected_restore_fields,
        virtual_key,
        preparation_ready,
    )
    from sector.desktop.reset_desktop_session import DesktopSession
    from sector.desktop.reset_feedback import Feedback, report_feedback

    from sector import ar_fast  # Active Reset: the fast restore (off by default)

    fast = ar_fast.enabled()
    desktop = getattr(args, "desktop", None) or DesktopSession(None)
    expected_fields = expected_restore_fields(args.revision)
    hotkeys = HotkeyCommands(expected_fields) if getattr(args, "hotkeys", False) else None
    feedback = Feedback(
        PROJECT / "work/ui-audio", muted=getattr(args, "mute", False) or not hotkeys
    )
    keyboard = None
    if hotkeys:
        save_vk, restore_vk = virtual_key(args.save_key), virtual_key(args.restore_key)
        if save_vk == restore_vk or not args.allow_writes:
            raise ValueError("Distinct hotkeys and explicit write opt-in required")
        keyboard = WindowsKeys(args.pid, save_vk, restore_vk)
    if not args.offline_launch_confirmed:
        raise ValueError("Offline launch without EAC must be explicitly confirmed")
    if desktop.stopped():
        return
    binary, _, _ = verify_telemetry(args.pid)
    telemetry_profile = json.loads(
        (PROJECT / "compatibility/steam-25661166-telemetry.json").read_text()
    )
    if telemetry_profile.get("continuous_capture") is not True:
        raise ValueError(
            "Rebuild with scripts/build/Build-ResetDesktop.ps1 to enable continuous capture."
        )
    context()
    game = get_json("/rest/sessions/GetGameState")
    if game.get("inControlOfVehicle") is not True or game.get("inMonitor") is not False:
        raise ValueError("Enter driving mode in offline Practice.")
    listed = modules(args.pid)
    if any(
        "easyanticheat" in m["name"].lower() or m["name"].lower().startswith("eac") for m in listed
    ):
        raise ValueError("EAC module present")
    from sector.observers.audit_snapshot_25661166 import audit

    previous = audit(args.pid)
    dll = (PROJECT / f"bin/lmu-physical-reset-v{args.revision}-25661166.dll").resolve()
    if any(m["name"].lower() == dll.name.lower() for m in listed):
        raise ValueError("Physical host already resident; do not replace a resident module")
    profile = json.loads(
        (PROJECT / f"compatibility/steam-25661166-physical-reset-v{args.revision}.json").read_text()
    )
    if hashlib.sha256(dll.read_bytes()).hexdigest() != profile["dll_sha256"]:
        raise ValueError("Host DLL hash mismatch")
    if args.revision >= 9:
        unique = dll.with_name(dll.stem + "-" + uuid.uuid4().hex + ".dll")
        with unique.open("xb") as target:
            target.write(dll.read_bytes())
        dll = unique
    image = next(m for m in listed if m["name"].lower() == "le mans ultimate.exe")
    handle = k.OpenProcess(0x43A, False, args.pid)
    if not handle:
        raise OSError("Process access unavailable")
    prefix = (
        PROJECT
        / "logs"
        / (
            datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%S%fZ")
            + f"_physical_reset_host_v{args.revision}"
        )
    )
    prefix.parent.mkdir(parents=True, exist_ok=True)
    ipc_class = ipc_type_for_magic(0x4C4D555253543030 + args.revision)
    mapping = view = ipc = native = console = None
    originals = []
    failure = None
    reports = []
    physical_trace = None
    reasons = {}
    closing = False
    outcome = "stopped"
    no_physics = False  # Active Reset: the module saw no physics step and closed itself

    @C.WINFUNCTYPE(C.c_int, C.c_uint)
    def console_close(event):
        nonlocal closing, outcome
        if event not in (2, 5, 6):
            return 0
        closing = True
        outcome = "user_stopped"
        if ipc is not None:
            ipc.allow = 0
            ipc.permit_writes = 0
            ipc.stop = 1
            until = time.monotonic() + 3
            while ipc.status in (1, 2) and time.monotonic() < until:
                time.sleep(0.01)
        return 1

    close_api = C.WinDLL("kernel32").SetConsoleCtrlHandler
    close_api.argtypes = [C.c_void_p, C.c_int]
    close_api(console_close, 1)
    try:
        # A current failure must not disconnect the listener or discard a healthy
        # checkpoint. The pinned adapter validates capture and restores the latch.
        for target in profile["targets"]:
            address = image["base"] + target["rva"]
            raw = read_process(handle, address, 32)
            if not raw.startswith(bytes.fromhex(target["prolog"])):
                raise ValueError("Changed target: " + target["name"])
            originals.append((address, raw, target["name"]))
        if desktop.stopped():
            return
        metadata = dict(
            pid=args.pid,
            owner_thread=args.owner_thread,
            previous=previous,
            dll_sha256=profile["dll_sha256"],
            allow_writes=args.allow_writes,
            request_file=str(args.request_file.resolve()),
            profile=profile,
        )
        Path(str(prefix) + ".metadata.json").write_text(json.dumps(metadata, indent=2))
        mapping = k.CreateFileMappingW(
            C.c_void_p(-1),
            None,
            4,
            0,
            C.sizeof(ipc_class),
            (
                f"Local\\LMU_PhysicalReset_{dll.name}_{args.pid}"
                if args.revision >= 9
                else f"Local\\LMU_PhysicalReset25661166_v{args.revision}_{args.pid}"
            ),
        )
        if not mapping or C.get_last_error() == 183:
            raise ValueError("Host mapping already exists or is unavailable")
        view = k.MapViewOfFile(mapping, 0xF001F, 0, 0, C.sizeof(ipc_class))
        if not view:
            raise OSError("Host mapping unavailable")
        ipc = ipc_class.from_address(view)
        C.memset(view, 0, C.sizeof(ipc_class))
        ipc.magic, ipc.version, ipc.pid = MAGIC + args.revision - 1, 1, args.pid
        ipc.owner_thread = args.owner_thread
        ipc.heartbeat_ms = KERNEL.GetTickCount64()
        if fast:
            ipc.reserved = ar_fast.REQUEST
        load_observer(handle, args.pid, dll, ipc)
        for _ in range(100):
            if ipc.status >= 2:
                break
            ipc.heartbeat_ms = KERNEL.GetTickCount64()
            time.sleep(0.05)
        if ipc.status != 2:
            no_physics = (ipc.status, ipc.error) == NO_PHYSICS_STEP
            raise RuntimeError(f"Host refused: {ipc.status}/{ipc.error}")
        if fast:
            # Active Reset: the app's module took the request over (cleared it); Sector's original module doesn't know it
            module_fast = ipc.reserved != ar_fast.REQUEST
            if not module_fast:
                ipc.reserved = 0
            print(f"Fast restore: on (module {'fast' if module_fast else 'standard'}).", flush=True)
        if args.revision >= 10:
            from sector.runtime.physical_trace import TraceReader

            physical_trace = TraceReader(
                f"Local\\LMU_PhysicalReset_{dll.name}_{args.pid}",
                Path(str(prefix) + ".physical.jsonl"),
                revision=args.revision,
            )
        native_path = Path(str(prefix) + ".native.jsonl")
        native_path.touch(exist_ok=False)
        console = Path(str(prefix) + ".native-result.txt").open("w")
        native = subprocess.Popen(
            [str(binary), str(args.pid), "0", str(native_path)],
            stdout=console,
            stderr=console,
        )
        print(
            json.dumps(dict(host="active", log_prefix=prefix.name, writes_require_command=True)),
            flush=True,
        )
        if hotkeys:
            print(
                f"{args.save_key}: SAVE | {args.restore_key}: RESTORE | Ctrl+C: STOP.",
                flush=True,
            )
        desktop.publish(
            phase="active",
            message="Ready to save a checkpoint.",
            checkpoint=False,
            log_prefix=prefix.name,
        )
        tail, telemetry = "", None
        host_session = None  # Active Reset: a checkpoint never carries over into another session
        last_completed = sent_id = 0
        prepared_at = 0.0
        early_keys = None

        def key_pressed():
            if not hotkeys or not hotkeys.armed or hotkeys.pending:
                return None
            keys = keyboard.read()
            return keys if keys[0] and not keys[3] and (keys[1] or keys[2]) else None

        with (
            native_path.open() as incoming,
            Path(str(prefix) + ".reports.jsonl").open("w") as output,
        ):
            while not closing and ipc.status == 2 and native.poll() is None:
                started = KERNEL.GetTickCount64()
                keys_now, early_keys = early_keys, None  # only for this round: never a late key press
                if physical_trace:
                    physical_trace.drain()
                if process_exit_code(handle) is not None:
                    break
                if desktop.stopped():
                    outcome = "user_stopped"
                    break
                desktop_action = desktop.take_request(
                    idle=bool(hotkeys) and not hotkeys.pending and ipc.completed_id == sent_id
                )
                observation = context_attempt(ipc, hotkeys, reasons)
                if observation is None:
                    # Active Reset: a restore pauses the game data for a moment; a desktop request whose native
                    # command is still running finishes with that command's report, not as canceled
                    if not (hotkeys and hotkeys.pending):
                        desktop.finish_request()
                    desktop.publish(phase="paused", readiness="Waiting for game data")
                    prepared_at = 0.0
                    time.sleep(0.05)
                    continue
                before, game, after = observation
                if host_session is None:
                    host_session = after.get("gameSession")
                elif after.get("gameSession") != host_session:
                    desktop.finish_request()
                    outcome = "context_changed"
                    desktop.publish(checkpoint=False, message=waiting_text())
                    break
                tail += incoming.read()
                lines = tail.split("\n")
                tail = lines.pop()
                for line in lines:
                    if line:
                        telemetry = json.loads(line)
                now = KERNEL.GetTickCount64()
                decision = assess_player_observation(
                    before, after, game, telemetry, now, started, observation_build=APP_BUILD
                )
                ipc.allow = int(decision["context_decision"] == "allowed")
                ipc.heartbeat_ms = now
                reasons[decision["reason"]] = reasons.get(decision["reason"], 0) + 1
                if decision["context_decision"] == "forbidden":
                    if not (hotkeys and hotkeys.pending):  # Active Reset: see above
                        desktop.finish_request()
                    not_green = decision["reason"] == "not_green_driving_phase"
                    phase_now = telemetry.get("phase") if not_green else None
                    if not_green:  # for the Copy log: which phase LMU reports
                        seen = f"not green: phase {phase_now} ({after.get('gamePhase')})"
                        if seen not in reasons:
                            print(seen, flush=True)
                        reasons[seen] = reasons.get(seen, 0) + 1
                    if decision["reason"] in ("monitor_or_not_realtime", "player_not_in_control", "not_green_driving_phase"):
                        # Monitor/focus transitions alone do not age or erase a checkpoint.
                        # Active Reset: neither does a non-green phase in a race (formation lap, full-course yellow, finish).
                        ipc.permit_writes = 0
                        if hotkeys:
                            hotkeys.pending = None
                            hotkeys.armed = False
                        desktop.publish(
                            phase="paused",
                            readiness="Waiting for the green flag" if not_green and phase_now < 5 else "Waiting for driving",
                            race_phase=phase_now,
                        )
                        time.sleep(0.05)
                        continue
                    outcome = "context_changed"
                    desktop.publish(checkpoint=False, message=waiting_text())
                    break
                acknowledged = None
                completed = ipc.completed_id
                sequence = ipc.report_sequence
                if completed > last_completed and not sequence & 1:
                    copy = type(ipc).from_buffer_copy(C.string_at(view, C.sizeof(ipc)))
                    if (
                        copy.report_sequence == ipc.report_sequence == sequence
                        and copy.completed_id == completed
                    ):
                        row = as_dict(copy.report)
                        row.update(bodywork_diagnostics(copy))
                        row.update(
                            id=completed,
                            physical_field_write_attempts=copy.physical_field_write_attempts,
                        )
                        reports.append(row)
                        acknowledged = row
                        if hotkeys and row["action"] in (1, 3) and row["result"] == 0:
                            # Active Reset: also a successful restore - one carried across a car rebuild is this
                            # host's checkpoint now, even when its report arrives after the pending command was
                            # dropped (the restore pauses the game data, so the hotkeys may no longer wait for it)
                            hotkeys.saved = True
                        output.write(json.dumps(row, allow_nan=False) + "\n")
                        output.flush()
                        print(json.dumps(row, allow_nan=False), flush=True)
                        desktop.report(row)
                        event = report_feedback(row)
                        if hotkeys and event:
                            print(event[1], flush=True)
                            # Active Reset: a refused exact restore for the app (carried checkpoint) is quiet - the app
                            # goes on with the position restore, so a rejected sound would be wrong
                            if not (event[0] == "rejected" and _app_carry_restore()):
                                feedback.play(event[0])
                        last_completed = completed
                        prepared_at = (
                            time.monotonic() if preparation_ready(row, expected_fields) else 0.0
                        )
                if hotkeys:
                    settings = desktop.settings()
                    if settings and ipc.completed_id == sent_id:
                        save_key, restore_key, sound = settings
                        feedback.muted = not sound
                        if (args.save_key, args.restore_key) != (
                            save_key,
                            restore_key,
                        ) and hotkeys.rebind():
                            keyboard.save_vk = virtual_key(save_key)
                            keyboard.restore_vk = virtual_key(restore_key)
                            args.save_key, args.restore_key = save_key, restore_key
                            desktop.publish(save_key=save_key, restore_key=restore_key)
                    focused, save, restore, modifiers = keys_now or keyboard.read()
                    desktop.publish(
                        phase="active" if ipc.allow else "paused",
                        readiness="Connected to LMU" if ipc.allow else "Waiting for driving",
                        race_phase=None,
                    )
                    command = hotkeys.poll(
                        focused,
                        # Active Reset: no new save or restore while the app's countdown runs
                        bool(ipc.allow) and (bool(hotkeys.pending) or not _app_hold()),
                        save,
                        restore,
                        modifiers,
                        time.monotonic(),
                        acknowledged,
                        desktop_action=desktop_action,
                    )
                    if desktop.request and not hotkeys.pending and not command:
                        desktop.finish_request(
                            error=hotkeys.notice or "Reset canceled or acknowledgement expired."
                        )
                    if hotkeys.notice:
                        print(hotkeys.notice, flush=True)
                        # Active Reset: see above (the app falls back) - except a damage refusal, which is final
                        if not _app_carry_restore() or getattr(hotkeys, "notice_damage", False):
                            desktop.publish(message=hotkeys.notice, last_event="rejected")
                            feedback.play("rejected")
                    # Do not queue input while a previous native request is in flight.
                    if command and ipc.completed_id != sent_id:
                        hotkeys.pending = None
                        command = {}
                else:
                    command = (
                        json.loads(args.request_file.read_text())
                        if args.request_file.exists()
                        else {}
                    )
                if command.get("stop") is True:
                    outcome = "user_stopped"
                    break
                request_id, action = command.get("id", 0), command.get("action", 0)
                if type(request_id) is not int or type(action) is not int:
                    raise ValueError("Malformed command")
                if (
                    request_id > sent_id
                    and action in (1, 2, 3)
                    and ipc.allow
                    and ipc.completed_id == sent_id
                ):
                    if action == 3 and (
                        not args.allow_writes
                        or not prepared_at
                        or time.monotonic() - prepared_at > 60
                    ):
                        raise ValueError(
                            "Restore requires explicit write opt-in and recent native preparation"
                        )
                    ipc.permit_writes = int(action == 3 and args.allow_writes)
                    ipc.request_action = action
                    ipc.request_tick = now
                    ipc.request_id = request_id  # Publish last.
                    sent_id = request_id
                    desktop.command(action, request_id=sent_id)
                if fast:
                    early_keys = ar_fast.wait_round(
                        0.05,
                        lambda: ipc.completed_id > last_completed and not ipc.report_sequence & 1,
                        key_pressed,
                        desktop.requested,
                    )
                else:
                    time.sleep(0.05)
    except KeyboardInterrupt:
        outcome = "user_stopped"
        print("Stopping; restoring original hooks.", flush=True)
    except Exception as error:
        failure = f"{type(error).__name__}: {error}"
    finally:
        desktop.finish_request(error="Reset listener disconnected.")
        desktop.publish(phase="stopping", readiness="Disconnecting")
        if ipc is not None:
            ipc.allow = 0
            ipc.permit_writes = 0
            ipc.stop = 1
            for _ in range(350):
                if process_exit_code(handle) is not None or ipc.status in (3, 4, 5):
                    break
                time.sleep(0.02)
            # A native command can complete while HTTP is timing out or while
            # shutdown drains the callback. Preserve its final acknowledgement.
            row = final_acknowledgement(view, ipc, reports[-1]["id"] if reports else 0)
            if row is not None:
                reports.append(row)
                desktop.report(row)
                with Path(str(prefix) + ".reports.jsonl").open("a") as output:
                    output.write(json.dumps(row, allow_nan=False) + "\n")
                print(json.dumps(row, allow_nan=False), flush=True)
            restored = {}
            exit_code = process_exit_code(handle)
            for address, raw, name in originals:
                if exit_code is not None:
                    restored[name] = None
                    continue
                try:
                    restored[name] = read_process(handle, address, 32) == raw
                except Exception:
                    restored[name] = False
            # The process can exit while its original prologues are being read.
            exit_code = process_exit_code(handle)
            if exit_code is not None:
                restored = dict.fromkeys(restored)
            failure = shutdown_failure(failure, exit_code, ipc.status, restored)
            if (
                no_physics
                and exit_code is None
                and (ipc.status, ipc.error) == NO_PHYSICS_STEP
                and restored
                and all(value is True for value in restored.values())
            ):
                failure = None  # closed, with LMU's own code back in place: the caller tries again
                outcome = "no_physics"
            if ipc.reserved == 1 and not failure and outcome != "no_physics" and outcome != "user_stopped":
                outcome = "vehicle_reset"
                desktop.publish(checkpoint=False, message="Vehicle reset. Save a new checkpoint.")
            summary = dict(
                status=ipc.status,
                error=ipc.error,
                process_exit_code=exit_code,
                failure=failure,
                stop_reason=outcome,
                restored=restored,
                reports=reports,
                context_reasons=reasons,
                physical_field_write_attempts=ipc.physical_field_write_attempts,
            )
            Path(str(prefix) + ".summary.json").write_text(json.dumps(summary, indent=2))
            print(json.dumps(summary, indent=2), flush=True)
        if native is not None:
            # This is our read-only telemetry child, not the game process.
            if native.poll() is None:
                native.terminate()
            native.wait(timeout=5)
        if console:
            console.close()
        if physical_trace:
            physical_trace.close()
        close_api(console_close, 0)
        if view:
            k.UnmapViewOfFile(view)
        if mapping:
            k.CloseHandle(mapping)
        k.CloseHandle(handle)
    if failure:
        raise RuntimeError(failure)
    return outcome


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--revision", type=int, choices=range(1, 100), default=HOST_REVISION)
    parser.add_argument("--pid", type=int, required=True)
    parser.add_argument("--owner-thread", type=int, default=0)
    parser.add_argument("--request-file", type=Path, required=True)
    parser.add_argument("--offline-launch-confirmed", action="store_true")
    parser.add_argument("--allow-writes", action="store_true")
    parser.add_argument("--hotkeys", action="store_true")
    parser.add_argument("--save-key", default="F6")
    parser.add_argument("--restore-key", default="F7")
    parser.add_argument("--mute", action="store_true")
    args = parser.parse_args()
    if args.owner_thread < 0:
        parser.error("Owner thread 0 selects native discovery")
    run(args)
