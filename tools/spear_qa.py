"""SPEAR QA. Only the explicit live command contacts SeaPowerAgyMCP."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import sys
import time
import uuid
import cec_qa

ROOT = Path(__file__).resolve().parents[1]
QA = ROOT / "tests/qa"
MATRIX = ROOT / "tests/qa-matrix.json"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def save(path, data):
    path.write_text(json.dumps(data, indent=2), encoding="utf-8")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def plan(matrix, profile):
    owners = matrix["profiles"][profile]
    active = set(owners["builtin"] + owners["standalone"])
    return {name: spec for name, spec in matrix["cases"].items()
            if set(spec["requires"]) <= active and profile in spec.get("profiles", matrix["profiles"])}


ALLOWED_ACTIONS = {
    "wait_mission_seconds", "snapshot_suite_health", "snapshot_ew", "snapshot_events", "screenshot",
    "order_jam", "order_fire_weapon", "set_sensor_state", "toggle_map_overlay", "set_radar_posture",
    "order_move_waypoints", "order_set_course", "order_set_speed", "order_set_altitude",
    "order_set_depth", "set_submarine_mast", "set_towed_sonar", "order_formation",
    "order_designate_laser", "order_cease_fire", "order_clear_tasks", "order_drop_tanks",
    "set_map_view", "set_realism_settings", "save_game", "load_save",
    "snapshot_unit_state", "snapshot_contacts", "snapshot_cic",
    "snapshot_warnings", "snapshot_seeker", "snapshot_radar",
}

ALLOWED_ASSERTIONS = {
    "perf_and_logs", "suite_health", "ew_metric", "ew_compare", "combat_events",
    "unit_state", "contact_state", "cic_state", "warning_state",
    "seeker_state", "radar_state", "order_log",
}

EXPECTED_SNAPSHOT_ACTION = {
    "suite_health": "snapshot_suite_health",
    "ew_metric": "snapshot_ew",
    "ew_compare": "snapshot_ew",
    "combat_events": "snapshot_events",
    "unit_state": "snapshot_unit_state",
    "contact_state": "snapshot_contacts",
    "cic_state": "snapshot_cic",
    "warning_state": "snapshot_warnings",
    "seeker_state": "snapshot_seeker",
    "radar_state": "snapshot_radar",
}


def validate_case(case, name, spec, mission):
    require(case["id"] == name and case["missionPath"] == name + ".ini", f"{name}: fixture mismatch")
    require(case["phase"] == ("AIO" if spec else "Prototype"), f"{name}: wrong phase")
    snapshots = {}
    shots = set()
    for step in case["steps"]:
        action = step["action"]
        require(action in ALLOWED_ACTIONS, f"{name}: unreviewed runner action {action}")
        require(not step.get("continueOnError") and not step.get("allowPhysicsApprox")
                and 0 < step.get("timeScale", 1) <= 10, f"{name}: unsafe step {step}")
        if action == "save_game":
            require(not step.get("allowOverwrite"), f"{name}: allowOverwrite is forbidden in QA fixtures")
        if action.startswith("snapshot_"):
            alias = step["alias"]
            require(alias and alias not in snapshots, f"{name}: duplicate snapshot {alias}")
            snapshots[alias] = action
        if action == "screenshot":
            require(step["label"] and step["label"] not in shots, f"{name}: invalid screenshot label")
            shots.add(step["label"])
    require(shots, f"{name}: no screenshot")
    ids = set()
    health = False
    for assertion in case["assertions"]:
        key = assertion["id"]
        require(key and key not in ids, f"{name}: duplicate assertion {key}")
        ids.add(key)
        kind = assertion["kind"]
        require(kind in ALLOWED_ASSERTIONS, f"{name}: unreviewed assertion {kind}")
        if kind == "ew_compare":
            require(assertion.get("leftSnapshot") and assertion.get("rightSnapshot"),
                    f"{name}: incomplete comparison {key}")
        if kind in {"suite_health", "ew_metric"}:
            require(assertion.get("snapshot"), f"{name}: missing snapshot for {key}")
        if kind == "perf_and_logs":
            health = (assertion["minFps"] > 0 and assertion["maxBridgeErrors"] == 0
                      and assertion["maxDynamicEwErrors"] == 0)
            require(health, f"{name}: invalid performance or log limits")
        for field in ("snapshot", "leftSnapshot", "rightSnapshot", "beforeSnapshot", "afterSnapshot"):
            if field in assertion:
                alias = assertion[field]
                require(alias in snapshots, f"{name}: missing snapshot {alias}")
                if kind in EXPECTED_SNAPSHOT_ACTION:
                    expected = EXPECTED_SNAPSHOT_ACTION[kind]
                    require(snapshots[alias] == expected, f"{name}: wrong snapshot type for {key}")
    require(health, f"{name}: missing performance and log assertion")
    if spec:
        require(case["requireDynamicEw"] == ("EW" in spec["requires"]), f"{name}: EW dependency mismatch")
        require(spec["check"] in ("catalog", "network", "loadouts", "runner", "elint", "cec03"), f"{name}: unknown check")
        if name == "SPEAR-CEC-03" or spec["check"] == "cec03":
            require(name == "SPEAR-CEC-03" and spec == {
                "check": "cec03", "requires": ["CEC", "EW"], "profiles": ["integrated"]
            }, "CEC 03 requires integrated CEC and EW")
            source = ROOT / "tests/manual/SPEAR-CEC-03-Progressive-Degradation.ini"
            require(mission == source.read_text(encoding="utf-8-sig"), "CEC 03 fixture differs from manual case")
        if spec["check"] == "elint":
            source = ROOT / "tests/manual/SPEAR-ESM-02-Live-ELINT.ini"
            require(mission == source.read_text(encoding="utf-8-sig"), "ELINT fixture differs from manual case")
        if spec["check"] == "catalog":
            types = sorted(re.findall(r"(?m)^Type=(.+)$", mission))
            require(types and types == sorted(v[0] for v in spec["units"].values()), f"{name}: IR roster drift")
        if spec["check"] == "loadouts":
            expected_loadouts(mission)
        if spec["check"] == "network":
            count = sum(map(int, re.findall(r"(?m)^NumberOfTaskforce1\w+=(\d+)$", mission)))
            require(count == len(set(spec["participants"])) > 1, f"{name}: network roster drift")
            require(any(a["kind"] == "ew_compare" for a in case["assertions"]), f"{name}: missing EW comparison")


def check():
    matrix = read(MATRIX)
    names = set(matrix["cases"]) | set(matrix["prototype"])
    require(not set(matrix["cases"]).intersection(matrix["prototype"]), "Prototype included in AIO")
    for ext in ("json", "ini"):
        files = {p.stem for p in QA.glob("*." + ext)}
        require(names == files, f"Unregistered or missing {ext} fixtures: {names ^ files}")
    host = (ROOT / "src/SPEAR.Game/SpearPlugin.cs").read_text(encoding="utf-8")
    pillars = set(re.findall(r'BindPillar\("(\w+)"\)', host))
    profiles = matrix["profiles"]
    require(pillars and set(profiles["integrated"]["builtin"]) == pillars
            and set(profiles["baseline"]["standalone"]) == {"RCS", "IR", "CEC", "EW"}
            and set(profiles["baseline"]["standalone"]) <= pillars
            and not profiles["baseline"]["builtin"]
            and not any(profiles["disabled"].values())
            and not profiles["mixed"]["standalone"]
            and set(profiles["mixed"]["builtin"]) == {"CEC", "EW"}, "Pillar ownership drift")
    for profile, owners in profiles.items():
        active = owners["builtin"] + owners["standalone"]
        require(len(active) == len(set(active)) and set(active) <= pillars, f"{profile}: invalid owners")
        require(plan(matrix, profile), f"{profile}: empty plan")
    require(set(plan(matrix, "integrated")) == set(matrix["cases"]), "Unreachable case")
    for name in sorted(names):
        validate_case(read(QA / (name + ".json")), name, matrix["cases"].get(name),
                      (QA / (name + ".ini")).read_text(encoding="utf-8-sig"))
    return matrix


def check_owners(log, matrix, profile):
    owners = matrix["profiles"][profile]
    require(not re.search(r"\[(Error|Fatal)\s*:\s*SPEAR\]", log), "SPEAR error in game.log")
    for pillar in matrix["profiles"]["integrated"]["builtin"]:
        lines = re.findall(r":\s*SPEAR\] \[" + pillar + r"\] (Built-in active.*|Disabled\..*|Standalone detected.*)", log)
        expected = "Disabled."
        if pillar in owners["standalone"]:
            expected = "Standalone detected."
        if pillar in owners["builtin"]:
            expected = "Built-in active."
            require(len(lines) == 1 and f"Patch owner: com.spear.seapower.{pillar.lower()}." in lines[0]
                    and re.search(r"Game methods patched: [1-9]\d*\. Patch errors: 0\.", lines[0]),
                    f"{pillar}: expected active hooks without errors, got {lines}")
        require(len(lines) == 1 and lines[0].startswith(expected), f"{pillar}: expected {expected} got {lines}")


def check_report(report, case, directory):
    name = case["id"]
    require(report["allPassed"] is True and report["gameLeftPaused"] is True
            and len(report["results"]) == 1, f"{name}: failed, unpaused or missing run")
    result = report["results"][0]
    require(result["tcId"] == name and result["missionPath"] == case["missionPath"]
            and result["passed"] is True and not result.get("error"), f"{name}: wrong or failed result")
    actual = result["assertions"]
    minimum = max(a["minFps"] for a in case["assertions"] if a["kind"] == "perf_and_logs")
    require(result["fps"] >= minimum, f"{name}: FPS below {minimum}")
    require(all(a["passed"] is True for a in actual)
            and {a["id"] for a in case["assertions"]} <= {a["id"] for a in actual},
            f"{name}: missing or failed assertion")
    for step in case["steps"]:
        if step["action"] == "screenshot":
            suffix = "_" + step["label"] + ".png"
            require(any(p.endswith(suffix) and (directory / Path(p).name).stat().st_size > 0
                        for p in result["screenshots"]), f"{name}: missing screenshot {suffix}")
    return result["fps"]


def check_catalog(spec, directory, active):
    for unit, (type_id, expected) in spec["units"].items():
        data = read(directory / (unit + ".json"))
        require(data["unitTypeId"] == type_id and data["dynamicIrPluginFound"] is True
                and data["dynamicIrIsLoaded"] is active and data["patchErrors"] == []
                and data["dircmCatalogStatus"] == (expected if active else "Unavailable"),
                f"{unit}: unexpected IR state {data}")


def check_network(spec, data):
    names = set(spec["participants"])
    units = data["units"]
    require(sorted(u["unitName"] for u in units) == sorted(names), "Network participant mismatch")
    for unit in units:
        peers = names - {unit["unitName"]}
        require(unit["side"] == "Player" and unit["totalPeerCount"] == len(peers)
                and sorted(p["peerName"] for p in unit["peers"]) == sorted(peers),
                f"Network peers mismatch for {unit['unitName']}")


def expected_loadouts(mission):
    aircraft = re.split(r"(?m)^\[", mission)
    expected = []
    for section in aircraft:
        if re.match(r"Taskforce\d+Aircraft\d+\]", section):
            fields = dict(re.findall(r"(?m)^(Type|LoadoutVariant)=(.+)$", section))
            expected.append(fields["Type"] + ", " + fields["LoadoutVariant"])
    require(expected and len(set(expected)) == len(expected), "Missing or duplicate RCS fixture loadouts")
    return sorted(expected)


def loadouts(name, log):
    expected = expected_loadouts((QA / (name + ".ini")).read_text(encoding="utf-8-sig"))
    rows = re.findall(r"\[DynamicRCS\] Recomputed .*? \(([^(),]+, [^()]+)\): (Clean=.*)", log)
    records = {key: detail for key, detail in rows if key in expected}
    require(sorted(records) == expected, f"{name}: missing loadout diagnostics, enable DebugLogging")
    return records


ELINT_VIEWS = [
    ("spruance", "Spruance", "toggle"),
    ("warnings", "Spruance", "warnings"),
    ("all", "Spruance", "all"),
    ("tico", "Ticonderoga", "select"),
    ("bunker", "Bunker Hill", "select"),
    ("both", "Bunker Hill", "both"),
    ("closed", "Bunker Hill", "toggle"),
    ("reopened", "Bunker Hill", "toggle"),
    ("single", "Bunker Hill", "single"),
]


def capture_elint(directory, pid, mission):
    for view, unit, action in ELINT_VIEWS:
        check_status(bridge("get_game_status"), pid, mission)
        if action == "select":
            bridge("take_game_screenshot", outputPath=str(directory / "selection.png"),
                   selectUnit=unit, openEwTab=True)
        else:
            bridge("spear_elint", unit=unit, action=action)
        time.sleep(0.6)
        bridge("take_game_screenshot", outputPath=str(directory / (view + ".png")))
        save(directory / (view + ".json"), bridge("spear_elint", unit=unit, action="read"))
    check_status(bridge("get_game_status"), pid, mission)


def check_window_bounds(view, state):
    width, height = state["screen"]
    bounds = []
    for flag, key in (("open", "elintBounds"), ("profileOpen", "profileBounds")):
        if state[flag]:
            x, y, w, h = state[key]
            require(0 <= x < x + w <= width and 0 <= y < y + h <= height,
                    f"{view}: {key} outside {width}x{height}: {state[key]}")
            bounds.append((x, y, x + w, y + h))
    if len(bounds) == 2:
        a, b = bounds
        require(a[2] <= b[0] or b[2] <= a[0] or a[3] <= b[1] or b[3] <= a[1],
                f"{view}: ELINT and 3D Profile overlap: {bounds}")


def check_elint(directory):
    counts = {}
    for view, unit, _ in ELINT_VIEWS:
        state = read(directory / (view + ".json"))
        require((directory / (view + ".png")).stat().st_size > 0, f"Missing {view} screenshot")
        require(state["profileOpen"] == (view in ("both", "closed", "reopened")), f"{view}: 3D Profile state")
        check_window_bounds(view, state)
        rows = state["rows"]
        if view == "closed":
            require(not state["open"] and not rows, "Closed ELINT retained rows")
            continue
        require(state["open"] and state["follows"] and state["onScreen"] and unit in state["title"],
                f"{view}: ELINT did not follow {unit}")
        require("live" in state["summary"] and state["alertsOnly"] == (view == "warnings"),
                f"{view}: unexpected receiver or filter state")
        require(all(len(row) == 7 for row in rows), f"{view}: incorrect column count")
        if view == "warnings":
            require(all(row[4] in ("LOCK", "LAUNCH") for row in rows), "Non-warning visible")
        counts[view] = len(rows)
    require(counts["spruance"] > counts["warnings"] and counts["spruance"] == counts["all"],
            "Expected reports to disappear and return when filtering")
    return counts


def verify(matrix, profile, directory):
    cases = plan(matrix, profile)
    if (directory / "inputs.json").exists():
        inputs = read(directory / "inputs.json")
        require(inputs.get("runnerCompleted") is True, "Incomplete batch or runner failure")
        require(inputs["profile"] == profile and inputs["matrix"] == digest(MATRIX), "Profile or matrix drift")
        for name in cases:
            for ext in (".ini", ".json"):
                require(inputs["hashes"][name + ext] == digest(QA / (name + ext)), f"Stale evidence: {name + ext}")
            check_status(read(directory / (name + ".status.json")), inputs["pid"], name + ".ini")
    log = (directory / "game.log").read_text(encoding="utf-8-sig", errors="replace")
    check_owners(log, matrix, profile)
    owners = matrix["profiles"][profile]
    ir_active = "IR" in owners["builtin"] + owners["standalone"]
    results = {}
    for path in directory.glob("*/report.json"):
        report = read(path)
        name = report["results"][0]["tcId"]
        require(name in cases and name not in results, f"Unexpected or duplicate report: {name}")
        fps = check_report(report, read(QA / (name + ".json")), path.parent)
        results[name] = {"fps": fps}
        spec = cases[name]
        if spec["check"] == "catalog":
            check_catalog(spec, directory, ir_active)
        elif spec["check"] == "network":
            check_network(spec, read(directory / "network.json"))
        elif spec["check"] == "loadouts":
            results[name]["loadouts"] = loadouts(name, log)
        elif spec["check"] == "elint":
            results[name]["rows"] = check_elint(directory)
        elif spec["check"] == "cec03":
            results[name]["cases"] = cec_qa.verify(directory, read(directory / "inputs.json")["pid"])
    require(results.keys() == cases.keys(), f"Missing reports: {cases.keys() - results.keys()}")
    return results


def compare(matrix, directory):
    results = {}
    builds = set()
    for profile in matrix["profiles"]:
        folder = directory / profile
        builds.add(read(folder / "inputs.json")["hashes"]["SPEAR.Game.dll"])
        results[profile] = verify(matrix, profile, folder)
    require(len(builds) == 1, "Profiles exercised different staged DLLs")
    for name, baseline in results["baseline"].items():
        if "loadouts" in baseline:
            require(baseline["loadouts"] == results["integrated"][name]["loadouts"],
                    f"{name}: standalone and integrated loadout records differ")
    return results


def bridge(command, **payload):
    # SeaPowerAgyMCP BridgeProtocol, including the temporary SPEAR QA commands.
    request = {"id": uuid.uuid4().hex, "command": command, "payloadJson": json.dumps(payload)}
    port = int(os.environ.get("SEAPOWER_BRIDGE_PORT", 17891))
    with socket.create_connection(("127.0.0.1", port), timeout=15) as client:
        client.sendall((json.dumps(request) + "\n").encode())
        with client.makefile("r", encoding="utf-8-sig") as stream:
            response = json.loads(stream.readline())
    require(response["id"] == request["id"] and response["ok"] is True,
            f"{command}: {response.get('error', 'invalid response')}")
    return json.loads(response["dataJson"])


def check_status(status, pid, mission, allowed_saves=None):
    require(status["processId"] == pid, "Game process changed")
    if mission is None:
        require(status["sceneState"] == "MainMenu" and not status.get("currentMissionPath"),
                "Start from a fresh main menu in a dedicated QA session")
    else:
        current_name = Path(status["currentMissionPath"].replace("\\", "/")).name if status.get("currentMissionPath") else ""
        allowed = {mission}
        if allowed_saves:
            allowed |= {
                Path(s.replace("\\", "/")).name
                for s in allowed_saves
                if Path(s.replace("\\", "/")).name.startswith("qa_") and s.endswith(".sav")
            }
        require(status["sceneState"] == "InMission" and status["isPaused"] is True
                and status["unitCount"] > 0 and current_name in allowed,
                f"Expected paused {mission}, got {status}")


def wait_for_owners(log, matrix, profile, pid):
    # Keel can report MainMenu a few frames before SPEAR finishes registration.
    deadline = time.monotonic() + 30
    while True:
        check_status(bridge("get_game_status"), pid, None)
        contents = log.read_text(encoding="utf-8-sig", errors="replace")
        if (time.monotonic() >= deadline or
                all(f"SPEAR] [{pillar}]" in contents for pillar in matrix["profiles"]["integrated"]["builtin"])):
            check_owners(contents, matrix, profile)
            return
        time.sleep(0.5)


def live(matrix, profile, runner, game, batch, expected_pid=None):
    cases = plan(matrix, profile)
    assets = game / "Sea Power_Data/StreamingAssets"
    log = game / "BepInEx/LogOutput.log"
    require(runner.is_file(), f"Missing SeaPowerAgyMCP runner {runner}")
    hashes = {}
    for name in cases:
        for ext in (".ini", ".json"):
            hashes[name + ext] = digest(QA / (name + ext))
        mission = name + ".ini"
        require(digest(assets / "user/missions" / mission) == hashes[mission], f"Stale mission: {mission}")
    dll = "SPEAR.Game.dll"
    hashes[dll] = digest(ROOT / "dist/SPEAR" / dll)
    require(hashes[dll] == digest(assets / "SPEAR" / dll), "Installed SPEAR differs from dist/SPEAR")
    status = bridge("get_game_status")
    pid = status["processId"]
    require(expected_pid is None or pid == expected_pid, "Game replaced before fixture launch")
    check_status(status, pid, None)
    wait_for_owners(log, matrix, profile, pid)
    require(re.fullmatch(r"[A-Za-z0-9_-]+", batch), "Use a simple batch name")
    directory = ROOT / "dist" / ("qa-" + batch) / profile
    directory.mkdir(parents=True)
    print("Evidence:", directory, flush=True)
    inputs = {"profile": profile, "pid": pid, "hashes": hashes, "matrix": digest(MATRIX),
              "runner": str(runner), "runnerCompleted": False}
    save(directory / "inputs.json", inputs)
    env = dict(os.environ, SEAPOWER_RUNS_DIR=str(directory), SEAPOWER_GAME_DIR=str(game))
    previous = None
    try:
        for name, spec in cases.items():
            check_status(bridge("get_game_status"), pid, previous)
            subprocess.run([shutil.which("pwsh") or "powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass",
                            "-File", str(runner), "-File",
                            str(QA / (name + ".json")), "-NoLaunch", "-Timeout", "300"],
                           env=env, check=True)
            previous = name + ".ini"
            status = bridge("get_game_status")
            save(directory / (name + ".status.json"), status)
            check_status(status, pid, previous)
            if spec["check"] == "catalog":
                for unit in spec["units"]:
                    save(directory / (unit + ".json"), bridge("get_unit_ir_report", unitName=unit))
            elif spec["check"] == "network":
                save(directory / "network.json", bridge("get_datalink_matrix", sideFilter="Player"))
            elif spec["check"] == "elint":
                capture_elint(directory, pid, previous)
            elif spec["check"] == "cec03":
                cec_qa.capture(directory, pid, previous, bridge, check_status)
    finally:
        (directory / "game.log").write_bytes(log.read_bytes())
    inputs["runnerCompleted"] = True
    save(directory / "inputs.json", inputs)
    result = verify(matrix, profile, directory)
    save(directory / "verified.json", result)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="mode", required=True)
    commands.add_parser("check")
    commands.add_parser("compare").add_argument("directory", type=Path)
    replay = commands.add_parser("replay")
    replay.add_argument("directory", type=Path)
    replay.add_argument("--case", help="Replay a focused run")
    run = commands.add_parser("live")
    run.add_argument("--batch", required=True)
    run.add_argument("--runner", type=Path, default=ROOT.parent / "SeaPowerAgyMCP/scripts/run_qa.ps1")
    run.add_argument("--game", type=Path, default=Path(os.environ.get(
        "SEAPOWER_GAME_DIR", r"G:\Program Files (x86)\Steam\steamapps\common\Sea Power")))
    for command in (replay, run):
        command.add_argument("profile")
    args = parser.parse_args()
    matrix = check()
    if args.mode == "check":
        for profile in matrix["profiles"]:
            print(profile, ", ".join(plan(matrix, profile)))
        return
    if args.mode == "compare":
        profiles = compare(matrix, args.directory)
        print(f"Matrix PASS: {sum(map(len, profiles.values()))} cases across {len(profiles)} profiles")
        return
    require(args.profile in matrix["profiles"], f"Unknown profile: {args.profile}")
    if args.mode == "live":
        results = live(matrix, args.profile, args.runner.resolve(), args.game.resolve(), args.batch)
    else:
        if args.case:
            require(args.case in plan(matrix, args.profile), "Case unavailable for this profile")
            matrix["cases"] = {args.case: matrix["cases"][args.case]}
        results = verify(matrix, args.profile, args.directory)
    for name, result in results.items():
        print(f"{args.mode} PASS {name} ({result['fps']:.1f} FPS)")


if __name__ == "__main__":
    try:
        main()
    except (ValueError, KeyError, TypeError, IndexError, OSError, subprocess.CalledProcessError) as error:
        sys.exit(f"SPEAR QA failed: {error}")
