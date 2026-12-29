"""Run SPEAR's complete Windows regression matrix in an exclusive Sea Power session."""
import argparse
from contextlib import contextmanager
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
from datetime import datetime

import spear_qa as qa
from spear_qa import ROOT, digest, read, require, save

DIST = ROOT / "dist"
PENDING = DIST / "qa-pending.json"
SETTINGS = Path.home() / "AppData/LocalLow/Triassic Games/Sea Power/usersettings.ini"
RCS = "SP_DynamicRCS"
TEMP = {"IR": "DynamicIrMod.dll", "CEC": "CecMod.dll", "EW": "DynamicEwMod.dll"}
MODS = {"RCS": RCS, **{p: "SPEAR-QA-Baseline-" + p for p in TEMP}}
DEPENDENCIES = {"3835527459", "3737267013", "SPEAR"}
ORDER = re.compile(r"(?ms)^\[LoadOrder\]\n.*?(?=^\[|\Z)")


def profile_files(original, owners):
    enabled = set(owners["builtin"] + owners["standalone"])
    keep = DEPENDENCIES | {MODS[p] for p in owners["standalone"]}
    sections = ORDER.findall(original)
    require(len(sections) == 1, "Expected one active LoadOrder")
    entries = re.findall(r"(?m)^Mod\d+Directory=([^,\n]+),[^,\n]+,([^\n]+)$", sections[0])
    names = [name for name, _ in entries]
    require(all(names.count(n) == 1 for n in DEPENDENCIES | {RCS}), "Missing or duplicate installed QA mods")
    require(not set(names).intersection(MODS[p] for p in TEMP), "Existing QA load order entries")
    entries.extend((MODS[p], "0") for p in TEMP if MODS[p] in keep)
    lines = ["[LoadOrder]"] + [f"Mod{i}Directory={name},{name in keep},{source}"
                              for i, (name, source) in enumerate(entries, 1)]
    lines.append(f"NumberOfModFiles={len(entries)}\n\n")
    config = "".join(f"[{p}]\nEnabled = {str(p in enabled).lower()}\n" for p in MODS)
    config += f"[Seeker]\nEnabled = {str('Seeker' in enabled).lower()}\nEnablePrototype = false\n[Radar]\nEnabled = {str('Radar' in enabled).lower()}\n[Guns]\nEnabled = {str('Guns' in enabled).lower()}\n[CIC]\nEnabled = {str('CIC' in enabled).lower()}\n[AI]\nEnabled = {str('AI' in enabled).lower()}\n[AirOps]\nEnabled = {str('AirOps' in enabled).lower()}\n[RCS.Diagnostics]\nDebugLogging = true\n"
    return ORDER.sub(lambda _: "\n".join(lines), original), config


def powershell(*args):
    return subprocess.check_output(
        [shutil.which("pwsh") or "powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", *args],
        text=True, errors="replace").strip()


def processes():
    ids = powershell("-Command", "(Get-Process -Name 'Sea Power' -ErrorAction SilentlyContinue).Id; exit 0")
    return {int(pid) for pid in ids.splitlines()}


def idle():
    require(not processes(), "Sea Power is running. Refusing to change its files.")


def mcp(server, game, command, **arguments):
    request = {"jsonrpc": "2.0", "id": 1, "method": "tools/call",
               "params": {"name": command, "arguments": arguments}}
    response = subprocess.check_output([str(server)], input=json.dumps(request) + "\n",
                                       encoding="utf-8", timeout=350,
                                       env=dict(os.environ, SEAPOWER_GAME_DIR=str(game)))
    reply = json.loads(response)
    require("result" in reply, str(reply.get("error")))
    message = reply["result"]["content"][0]["text"]
    require(not reply["result"].get("isError"), message)
    return json.loads(message)


@contextmanager
def session(server, game, missions):
    idle()
    log = game / "BepInEx/LogOutput.log"
    previous = log.stat().st_mtime_ns if log.exists() else None
    status = mcp(server, game, "launch_game", waitReadyTimeoutSeconds=300)
    pid = status["processId"]
    require(processes() == {pid} and not status.get("currentMissionPath"), "Unexpected game at launch")
    try:
        deadline = time.monotonic() + 300
        while status["sceneState"] == "Loading" or (
                status.get("keelInstalled") and not status.get("keelStartupComplete")):
            require(time.monotonic() < deadline, "Sea Power startup timed out")
            time.sleep(1)
            status = qa.bridge("get_game_status")
            require(status["processId"] == pid, "Game changed during startup")
        qa.check_status(status, pid, None)
        require(log.stat().st_mtime_ns != previous and processes() == {pid},
                "No fresh game log or multiple game processes")
        initial_ooda = None
        try:
            initial_ooda = qa.bridge("set_realism_settings")
        except Exception:
            pass
        yield pid
    finally:
        # The MCP close tool targets every Sea Power process. Never close another session.
        running = processes()
        if running:
            if initial_ooda:
                try:
                    qa.bridge("set_realism_settings",
                              playerOodaLoop=initial_ooda.get("previousPlayerOodaLoop"),
                              hostileOodaLoop=initial_ooda.get("previousHostileOodaLoop"),
                              restore=True)
                except Exception:
                    pass
            current = qa.bridge("get_game_status")
            mission = current.get("currentMissionPath")
            is_tracked_save = bool(mission) and Path(mission).name.startswith("qa_") and mission.endswith(".sav")
            require(running == {pid} and current["processId"] == pid
                    and (not mission or Path(mission).resolve() in missions or is_tracked_save),
                    "Session changed. Leaving the game open and backups pending.")
            mcp(server, game, "close_game", forceAfterSeconds=30)
        idle()


def layout(game, cases, bridge):
    assets = game / "Sea Power_Data/StreamingAssets"
    config = game / "BepInEx/config"
    plugins = game / "BepInEx/plugins/SeaPowerTestBridge"
    package = DIST / "SPEAR"
    files = {config / f"com.{name}.seapower.cfg": None
             for name in ("spear", "dynamicrcs", "dynamicir", "cecmod", "dynamicew")}
    files[SETTINGS] = None
    for name in ("SeaPowerTestBridge.dll", "SeaPowerMcpContracts.dll"):
        files[plugins / name] = bridge / name
    probe_src = bridge / "probes/SPEAR.QA.dll"
    if probe_src.is_file():
        files[plugins / "probes/SPEAR.QA.dll"] = probe_src
    for name in cases:
        require(re.fullmatch(r"[\w-]+", name), "Invalid fixture name")
        files[assets / "user/missions" / (name + ".ini")] = qa.QA / (name + ".ini")
    for name in ("SPEAR.Game.dll", "_info.ini", "cec_profiles.template.ini"):
        files[assets / "SPEAR" / name] = package / name
    for table in (package / "rcs_tables").glob("*.csv"):
        files[assets / "SPEAR/rcs_tables" / table.name] = table
    return files


def snapshot(directory, files):
    backup = directory / "backup"
    backup.mkdir()
    hashes = {}
    for i, (target, source) in enumerate(files.items()):
        target.parent.mkdir(parents=True, exist_ok=True)
        require(target.parent.is_dir() and not target.is_symlink(), f"Invalid destination {target}")
        if source:
            require(source.is_file(), f"Missing input {source}")
        hashes[str(target)] = None
        if target.exists():
            copy = backup / str(i)
            shutil.copy2(target, copy)
            hashes[str(target)] = digest(copy)
            require(digest(target) == hashes[str(target)], f"Backup mismatch {target}")
    save(backup / "files.json", hashes)


def restore(directory, game):
    idle()
    backup = directory / "backup"
    hashes = read(backup / "files.json")
    # Verify the complete set before changing anything. Recovery also works after a partial restore.
    assets = game / "Sea Power_Data/StreamingAssets"
    for i, (name, expected) in enumerate(hashes.items()):
        target = Path(name)
        require(target == SETTINGS or target.resolve().is_relative_to(game), f"Unexpected backup path {target}")
        require(not target.is_symlink(), f"Unexpected link at {target}")
        if expected:
            require(digest(backup / str(i)) == expected, f"Damaged backup for {name}")
    for i, (name, expected) in enumerate(hashes.items()):
        target = Path(name)
        if expected:
            shutil.copy2(backup / str(i), target)
            require(digest(target) == expected, f"Failed to restore {name}")
        elif target.exists():
            target.rename(backup / f"staged-{i}")
    for pillar in TEMP:
        folder = assets / MODS[pillar]
        if folder.exists():
            folder.rename(directory / folder.name)
    require(all((digest(Path(n)) == h if h else not Path(n).exists()) for n, h in hashes.items()),
            "Restoration verification failed")
    save(directory / "restored.json", {"verifiedFiles": len(hashes)})
    PENDING.unlink()
    print(f"Restored and verified {len(hashes)} file states", flush=True)


def run(game, repo, baseline, batch, case=None):
    matrix = qa.check()
    if case:
        require(case in qa.plan(matrix, "integrated"), "Unknown integrated case")
        matrix["cases"] = {case: matrix["cases"][case]}
        matrix["profiles"] = {"integrated": matrix["profiles"]["integrated"]}
    require(re.fullmatch(r"[\w-]+", batch), "Invalid batch name")
    directory = DIST / ("qa-" + batch)
    assets = game / "Sea Power_Data/StreamingAssets"
    runner = repo / "scripts/run_qa.ps1"
    server = repo / "dist/qa-runner-stage3/SeaPowerMcpServer.exe"
    if not server.is_file():
        server = repo / "dist/qa-runner/SeaPowerMcpServer.exe"
    require(server.is_file() and runner.is_file(), "Missing SeaPowerAgyMCP runner")
    require((assets / RCS / "DynamicRcsMod.dll").is_file(), "Missing local standalone RCS")
    require(not (game / "BepInEx/plugins/SeaPowerTestBridge/boot_mission.json").exists(), "Pending boot mission")
    require(not PENDING.exists(), "Unfinished QA run. Use --recover first.")
    idle()
    original = SETTINGS.read_text(encoding="utf-8-sig")
    configs = {p: profile_files(original, owners) for p, owners in matrix["profiles"].items()}
    temporary = {} if case else TEMP
    for p in TEMP:
        require(not (assets / MODS[p]).exists(), f"Existing temporary mod {MODS[p]}")
    for p, dll in temporary.items():
        for name in (dll, "_info.ini"):
            require((baseline / MODS[p] / name).is_file(), f"Missing {MODS[p]}/{name}")
    directory.mkdir()
    print("Evidence:", directory, flush=True)
    build = powershell("-File", str(ROOT / "scripts/build-package.ps1"), "-GameDir", str(game))
    (directory / "build.log").write_text(build, encoding="utf-8")
    output = powershell("-File", str(ROOT / "scripts/build-qa-bridge.ps1"), "-GameDir", str(game),
                        "-QaRepo", str(repo))
    bridge = Path(output.splitlines()[-1])
    files = layout(game, matrix["cases"], bridge)
    rcs = game / "BepInEx/config/com.dynamicrcs.seapower.cfg"
    debug, count = re.subn(r"(?m)^DebugLogging = (true|false)$", "DebugLogging = true",
                           rcs.read_text(encoding="utf-8-sig"))
    require(count == 1, "Missing standalone RCS DebugLogging setting")
    idle()
    snapshot(directory, files)
    save(directory / "pending.tmp", {"batch": batch, "game": str(game)})
    (directory / "pending.tmp").rename(PENDING)
    try:
        for target, source in files.items():
            if source:
                shutil.copy2(source, target)
                require(digest(source) == digest(target), f"Staging failed for {target}")
        for p, dll in temporary.items():
            dest = assets / MODS[p]
            dest.mkdir()
            for name in (dll, "_info.ini"):
                shutil.copy2(baseline / MODS[p] / name, dest / name)
        for profile, (order, config) in configs.items():
            idle()
            SETTINGS.write_text(order, encoding="utf-8")
            (rcs.parent / "com.spear.seapower.cfg").write_text(config, encoding="utf-8")
            rcs.write_text(debug, encoding="utf-8")
            print(f"Starting {profile}", flush=True)
            missions = {assets / "user/missions" / (n + ".ini") for n in qa.plan(matrix, profile)}
            with session(server, game, missions) as pid:
                results = qa.live(matrix, profile, runner, game, batch, expected_pid=pid)
            print(f"{profile} passed {len(results)} cases", flush=True)
        results = {"integrated": results} if case else qa.compare(matrix, directory)
    finally:
        restore(directory, game)
    save(directory / ("focused.json" if case else "matrix.json"), results)
    print(f"{case or 'Matrix'} PASS: {sum(map(len, results.values()))} case(s)", flush=True)


def main():
    import msvcrt
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, default=Path(os.environ.get(
        "SEAPOWER_GAME_DIR", r"G:\Program Files (x86)\Steam\steamapps\common\Sea Power")))
    parser.add_argument("--repo", type=Path, default=ROOT.parent / "SeaPowerAgyMCP")
    parser.add_argument("--baseline", type=Path, default=DIST / "standalone-baseline")
    parser.add_argument("--batch", default=datetime.now().strftime("%Y%m%d-%H%M%S"))
    parser.add_argument("--recover", action="store_true")
    parser.add_argument("--case", help="Only run this case in the integrated profile")
    args = parser.parse_args()
    game = args.game.resolve()
    DIST.mkdir(exist_ok=True)
    with (DIST / "qa.lock").open("a+b") as lock:
        msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        if args.recover:
            state = read(PENDING)
            require(state["game"] == str(game) and re.fullmatch(r"[\w-]+", state["batch"]), "Wrong recovery target")
            restore(DIST / ("qa-" + state["batch"]), game)
        else:
            run(game, args.repo.resolve(), args.baseline.resolve(), args.batch, args.case)


if __name__ == "__main__":
    try:
        main()
    except (ValueError, KeyError, OSError, subprocess.SubprocessError) as error:
        sys.exit(f"Matrix failed: {error}")
