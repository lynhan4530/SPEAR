"""Offline tests only. All game and process calls are replaced with test doubles."""
import contextlib
import io
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import spear_qa as qa
import run_qa_matrix as batch
import cec_qa as cec
from fake_cec import FakeCec


class QaTests(unittest.TestCase):
    def setUp(self):
        self.matrix = qa.check()
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.case = qa.read(qa.QA / "SPEAR-AIO-Network.json")

    def validate(self):
        name = self.case["id"]
        qa.validate_case(self.case, name, self.matrix["cases"][name],
                         (qa.QA / self.case["missionPath"]).read_text(encoding="utf-8-sig"))

    def test_snapshot_typo(self):
        self.case["assertions"][1]["snapshot"] = "missing"
        with self.assertRaisesRegex(ValueError, "missing snapshot"):
            self.validate()

    def test_physics_cap(self):
        self.case["steps"][3]["timeScale"] = 11
        with self.assertRaisesRegex(ValueError, "unsafe step"):
            self.validate()

    def test_expanded_actions_and_assertions(self):
        self.case["steps"].extend([
            {"action": "order_move_waypoints", "unit": "Tico"},
            {"action": "order_designate_laser", "unit": "A-6E", "targetUnit": "Target"},
            {"action": "order_fire_weapon", "shooterUnit": "Tico", "ammoId": "usn_sm-2"},
            {"action": "set_sensor_state", "unit": "Tico", "enabled": True},
            {"action": "snapshot_unit_state", "alias": "u1", "unit": "Tico"},
            {"action": "snapshot_contacts", "alias": "c1"},
            {"action": "snapshot_cic", "alias": "cic1", "unit": "Tico"},
            {"action": "snapshot_warnings", "alias": "w1", "unit": "Tico"},
            {"action": "snapshot_seeker", "alias": "s1"},
            {"action": "snapshot_radar", "alias": "r1"},
            {"action": "snapshot_events", "alias": "e1"},
            {"action": "save_game", "fileName": "qa_roundtrip.sav"},
        ])
        self.case["assertions"].extend([
            {"id": "U1", "kind": "unit_state", "snapshot": "u1"},
            {"id": "C1", "kind": "contact_state", "snapshot": "c1"},
            {"id": "CIC1", "kind": "cic_state", "snapshot": "cic1"},
            {"id": "W1", "kind": "warning_state", "snapshot": "w1"},
            {"id": "S1", "kind": "seeker_state", "snapshot": "s1"},
            {"id": "R1", "kind": "radar_state", "snapshot": "r1"},
            {"id": "E1", "kind": "combat_events", "snapshot": "e1"},
            {"id": "O1", "kind": "order_log", "textContains": "overcast"},
        ])
        self.validate()

    def test_save_game_forbids_overwrite(self):
        self.case["steps"].append({"action": "save_game", "fileName": "user.sav", "allowOverwrite": True})
        with self.assertRaisesRegex(ValueError, "allowOverwrite"):
            self.validate()

    def test_new_action_rejects_unsafe_flags(self):
        for bad in ({"timeScale": 15}, {"allowPhysicsApprox": True}, {"continueOnError": True}):
            with self.subTest(bad=bad):
                step = {"action": "order_move_waypoints", "unit": "Tico", **bad}
                self.case["steps"].append(step)
                with self.assertRaisesRegex(ValueError, "unsafe step"):
                    self.validate()
                self.case["steps"].pop()

    def test_check_status_allows_tracked_qa_save(self):
        qa.check_status(
            {"processId": 1, "sceneState": "InMission", "isPaused": True, "unitCount": 2,
             "currentMissionPath": r"C:\saves\qa_cic14.sav"},
            1, "SPEAR-AIO-Network.ini", allowed_saves={"qa_cic14.sav"})
        with self.assertRaisesRegex(ValueError, "Expected paused"):
            qa.check_status(
                {"processId": 1, "sceneState": "InMission", "isPaused": True, "unitCount": 2,
                 "currentMissionPath": r"C:\missions\unrelated.ini"},
                1, "SPEAR-AIO-Network.ini", allowed_saves={"qa_cic14.sav"})

    def test_wrong_session(self):
        with self.assertRaisesRegex(ValueError, "main menu"):
            qa.check_status({"processId": 1, "sceneState": "InMission"}, 1, None)
        with self.assertRaisesRegex(ValueError, "Expected paused"):
            qa.check_status({"processId": 1, "sceneState": "InMission", "isPaused": True,
                             "unitCount": 0}, 1, "fixture.ini")

    def test_missing_owner(self):
        with self.assertRaisesRegex(ValueError, "RCS"):
            qa.check_owners("", self.matrix, "baseline")

    def test_delayed_registration(self):
        self.mission = None
        log = self.root / "game.log"
        log.write_text("", encoding="utf-8")
        lines = [f"[Info : SPEAR] [{p}] Disabled." for p in self.matrix["profiles"]["integrated"]["builtin"]]
        with patch.object(qa, "bridge", self.fake_bridge), patch.object(qa.time, "sleep") as wait:
            wait.side_effect = lambda _: log.write_text("\n".join(lines), encoding="utf-8")
            qa.wait_for_owners(log, self.matrix, "disabled", 10)
            wait.assert_called_once()

    def test_registration_timeout(self):
        self.mission = None
        log = self.root / "game.log"
        log.write_text("", encoding="utf-8")
        with patch.object(qa, "bridge", self.fake_bridge), patch.object(qa.time, "monotonic", side_effect=[0, 31]):
            with self.assertRaisesRegex(ValueError, "RCS"):
                qa.wait_for_owners(log, self.matrix, "disabled", 10)

    def test_missing_assertion(self):
        result = dict(tcId=self.case["id"], missionPath=self.case["missionPath"], passed=True, fps=60, assertions=[])
        with self.assertRaisesRegex(ValueError, "missing or failed"):
            qa.check_report(dict(allPassed=True, gameLeftPaused=True, results=[result]), self.case, self.root)

    def test_healthy_network_rejects_receive_only_snapshot(self):
        # A degraded manual capture cannot stand in for the healthy automated baseline.
        with self.assertRaisesRegex(ValueError, "peers mismatch for b"):
            qa.check_network({"participants": ["a", "b"]}, {"units": [
                dict(unitName="a", side="Player", totalPeerCount=1, peers=[dict(peerName="b")]),
                dict(unitName="b", side="Player", totalPeerCount=0, peers=[])]})

    def test_broken_peer(self):
        with self.assertRaisesRegex(ValueError, "peers mismatch"):
            qa.check_network({"participants": ["a", "b"]}, {"units": [
                dict(unitName="a", side="Player", totalPeerCount=1, peers=[dict(peerName="a")]),
                dict(unitName="b")]})

    def fake_bridge(self, command, **payload):
        if self.mission == cec.MISSION:
            return self.cec(command, **payload)
        if command == "get_game_status":
            return dict(processId=10, sceneState="InMission" if self.mission else "MainMenu",
                        currentMissionPath=self.mission, isPaused=True, unitCount=3)
        if command == "get_unit_ir_report":
            spec = self.matrix["cases"]["SPEAR-AIO-IR"]
            type_id, status = spec["units"][payload["unitName"]]
            return dict(unitTypeId=type_id, dynamicIrPluginFound=True, dynamicIrIsLoaded=self.active,
                        patchErrors=[], dircmCatalogStatus=status if self.active else "Unavailable")
        self.assertEqual(command, "get_datalink_matrix")
        names = self.matrix["cases"]["SPEAR-AIO-Network"]["participants"]
        return dict(units=[dict(unitName=n, side="Player", totalPeerCount=len(names)-1,
                                peers=[dict(peerName=p) for p in names if p != n]) for n in names])

    def fake_runner(self, args, env, check):
        self.assertIn("-NoLaunch", args)
        self.assertTrue(check)
        case = qa.read(Path(args[args.index("-File", args.index("-File") + 1) + 1]))
        self.mission = case["missionPath"]
        directory = Path(env["SEAPOWER_RUNS_DIR"]) / case["id"]
        directory.mkdir()
        shots = []
        for step in case["steps"]:
            if step["action"] == "screenshot":
                shot = directory / ("test_" + step["label"] + ".png")
                shot.write_bytes(b"test")
                shots.append(str(shot))
        assertions = [dict(id=a["id"], passed=True) for a in case["assertions"]]
        result = dict(tcId=case["id"], missionPath=self.mission, passed=True, assertions=assertions,
                      fps=60, screenshots=shots)
        qa.save(directory / "report.json", dict(allPassed=True, gameLeftPaused=True, results=[result]))

    def fake_elint(self, directory, pid, mission):
        for view, unit, _ in qa.ELINT_VIEWS:
            (directory / (view + ".png")).write_bytes(b"test")
            qa.save(directory / (view + ".json"), dict(
                open=view != "closed", follows=True, onScreen=True, title="ELINT / " + unit,
                screen=[1920, 1080], elintBounds=[80, 110, 762, 336], profileBounds=[854, 110, 648, 332],
                summary="1 live", alertsOnly=view == "warnings",
                profileOpen=view in ("both", "closed", "reopened"),
                rows=[] if view in ("closed", "warnings") else [["", "", "", "", "SEARCH", "", ""]]))

    def test_elint_overlap_and_offscreen(self):
        self.fake_elint(self.root, 1, "fixture")
        state = qa.read(self.root / "both.json")
        state["profileBounds"] = [64, 110, 648, 332]
        with self.assertRaisesRegex(ValueError, "overlap"):
            qa.check_window_bounds("both", state)
        state["profileBounds"] = [1500, 110, 648, 332]
        with self.assertRaisesRegex(ValueError, "outside"):
            qa.check_window_bounds("both", state)
        state.update(screen=[1280, 720], elintBounds=[80, 40, 762, 336], profileBounds=[64, 388, 648, 332])
        qa.check_window_bounds("both", state)

    def test_elint_filter(self):
        self.fake_elint(self.root, 1, "fixture")
        state = qa.read(self.root / "warnings.json")
        state["rows"] = qa.read(self.root / "all.json")["rows"]
        qa.save(self.root / "warnings.json", state)
        with self.assertRaisesRegex(ValueError, "Non-warning"):
            qa.check_elint(self.root)

    def run_profile(self, profile, runner):
        self.mission = None
        self.cec = FakeCec()
        owners = self.matrix["profiles"][profile]
        self.active = "IR" in owners["builtin"] + owners["standalone"]
        log = []
        for pillar in self.matrix["profiles"]["integrated"]["builtin"]:
            state = "Disabled."
            if pillar in owners["builtin"]:
                state = (f"Built-in active. Patch owner: com.spear.seapower.{pillar.lower()}. "
                         "Game methods patched: 3. Patch errors: 0.")
            if pillar in owners["standalone"]:
                state = "Standalone detected."
            log.append(f"[Info : SPEAR] [{pillar}] {state}")
        mission = (qa.QA / "SPEAR-RCS-Integration.ini").read_text(encoding="utf-8-sig")
        for key in qa.expected_loadouts(mission):
            log.append(f"[DynamicRCS] Recomputed test ({key}): Clean=[1, 2]")
        game = self.root / "game"
        assets = game / "Sea Power_Data/StreamingAssets"
        for path in (self.root / "dist/SPEAR", assets / "SPEAR"):
            path.mkdir(parents=True, exist_ok=True)
            (path / "SPEAR.Game.dll").write_bytes(b"test")
        (assets / "user/missions").mkdir(parents=True, exist_ok=True)
        for fixture in qa.QA.glob("*.ini"):
            (assets / "user/missions" / fixture.name).write_bytes(fixture.read_bytes())
        (game / "BepInEx").mkdir(exist_ok=True)
        (game / "BepInEx/LogOutput.log").write_text("\n".join(log), encoding="utf-8")
        with patch.object(qa, "ROOT", self.root), patch.object(qa, "bridge", self.fake_bridge), \
                patch.object(cec, "time", self.cec), \
                patch.object(qa.subprocess, "run", runner), patch.object(qa, "capture_elint", self.fake_elint), \
                contextlib.redirect_stdout(io.StringIO()):
            qa.live(self.matrix, profile, Path(__file__), game, "test")

    def test_failed_runner_stops_batch(self):
        def fail(*args, **kwargs):
            raise subprocess.CalledProcessError(2, "runner")
        with self.assertRaises(subprocess.CalledProcessError):
            self.run_profile("integrated", fail)
        self.assertFalse((self.root / "dist/qa-test/integrated/verified.json").exists())
        with self.assertRaisesRegex(ValueError, "runner failure"):
            qa.verify(self.matrix, "integrated", self.root / "dist/qa-test/integrated")

    @patch.object(cec, "print", new=lambda *args: None, create=True)
    def test_matrix_and_drift(self):
        for profile in self.matrix["profiles"]:
            self.run_profile(profile, self.fake_runner)
        batch = self.root / "dist/qa-test"
        results = qa.compare(self.matrix, batch)
        self.assertEqual({p: len(r) for p, r in results.items()},
                         {"baseline": 3, "disabled": 1, "mixed": 2, "integrated": 5})
        log = batch / "integrated/game.log"
        log.write_bytes(log.read_bytes().replace(b"Clean=[1", b"Clean=[2"))
        with self.assertRaisesRegex(ValueError, "records differ"):
            qa.compare(self.matrix, batch)
        report = batch / "disabled/P-8A.json"
        data = qa.read(report)
        data["dynamicIrIsLoaded"] = True
        qa.save(report, data)
        with self.assertRaisesRegex(ValueError, "unexpected IR"):
            qa.verify(self.matrix, "disabled", report.parent)

class CecTests(unittest.TestCase):
    def setUp(self):
        # Synthetic verdicts must never appear as live results in a package build log.
        output = patch.object(cec, "print", create=True)
        output.start()
        self.addCleanup(output.stop)
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.folder = self.root / "cec03"
        self.game = FakeCec()

    def capture(self, bridge=None):
        with patch.object(cec, "time", self.game):
            cec.capture(self.root, 10, cec.MISSION, bridge or self.game, qa.check_status)
        return qa.read(self.folder / "observations.json")

    def test_timing_and_pause(self):
        data = self.capture()
        self.assertEqual(len(cec.verify(self.root, 10)), 12)
        self.assertTrue(self.game.cleaned and not self.game.jamming)
        for key, number, due in (("four", 6, 4), ("twelve", 8, 12)):
            for index, value in ((8*due-1, data[key]["sender"]), (8*due, -1)):
                with self.subTest(key=key, index=index):
                    with patch.dict(data[key]["samples"][index], consort=value):
                        with self.assertRaisesRegex(ValueError, "expected visibility"):
                            cec.check_case(number, data, self.folder)
            with patch.dict(data[key], pauseEnd=0):
                with self.assertRaisesRegex(ValueError, "clock advanced"):
                    cec.check_case(number, data, self.folder)
            with patch.dict(data[key]["pausedPair"], consort=data[key]["sender"]):
                with self.assertRaisesRegex(ValueError, "visible while paused"):
                    cec.check_case(number, data, self.folder)
            for change in (dict(source=False), dict(local=True), dict(consort=99)):
                with patch.dict(data[key]["samples"][1], change):
                    with self.assertRaises(cec.MissingEvidence):
                        cec.check_case(number, data, self.folder)
            with patch.dict(data[key]["samples"][1], delay=0):
                with self.assertRaisesRegex(ValueError, "Band changed"):
                    cec.check_case(number, data, self.folder)

    def test_wrong_state_and_incomplete_evidence(self):
        data = self.capture()
        for number, obj, change, verdict in (
                (1, data["baseline"], dict(selected=False), "INCONCLUSIVE"),
                (2, data["on"]["radars"][0], dict(on=False), "INCONCLUSIVE"),
                (3, data["control"]["radars"][-1], dict(grade="Light"), "INCONCLUSIVE"),
                (4, data["unknown"], dict(known=True), "FAIL"),
                (5, data["partial"]["radars"][2], dict(grade="No"), "INCONCLUSIVE"),
                (6, data["heldNear"], dict(consort=-1), "FAIL"),
                (7, data["far"], dict(inReach=False), "FAIL"),
                (7, data["far"], dict(maxNm=250), "FAIL"),
                (8, data["outgoing"], dict(consort=1), "FAIL"),
                (9, data["half"], dict(role="Tier3"), "FAIL"),
                (10, data["offlineIn"], dict(inReach=True), "FAIL"),
                (11, data["recovered"], dict(consort=-1), "FAIL"),
                (12, data["fullLoad"], dict(active=False), "INCONCLUSIVE"),
                (12, data["reducedLoad"]["peer"], dict(scaled=1.5), "FAIL"),
                (12, data["reducedLoad"], dict(worst=2), "FAIL")):
            with self.subTest(tc=number, change=change), patch.dict(obj, change):
                results = cec.write_results(self.folder, data)
                self.assertEqual(results[f"TC-{number:02}"]["verdict"], verdict)
        with self.assertRaisesRegex(ValueError, "Incomplete CEC"):
            cec.verify(self.root, 11)
        (self.folder / "partial.png").unlink()
        with self.assertRaisesRegex(ValueError, "TC-05"):
            cec.verify(self.root, 10)

    def test_interrupt_cleans_damage_and_reports_all_cases(self):
        def interrupted(command, **p):
            if p.get("action") == "loads" and self.game.damaged:
                raise ValueError("interrupted")
            return self.game(command, **p)
        with self.assertRaisesRegex(ValueError, "interrupted"):
            self.capture(interrupted)
        self.assertTrue(self.game.cleaned and not self.game.damaged and not self.game.jamming)
        results = qa.read(self.folder / "results.json")
        self.assertEqual(len(results), 12)
        self.assertEqual(results["TC-12"]["verdict"], "INCONCLUSIVE")

    def test_guard_before_mutation(self):
        self.game.pid = 11
        with self.assertRaisesRegex(ValueError, "process changed"):
            self.capture()
        self.assertFalse(self.game.power or self.game.damaged or self.game.cleaned)

    def test_manual_session_is_never_a_fixture(self):
        with self.assertRaisesRegex(ValueError, "dedicated fixture"):
            cec.capture(self.root, 10, "_TempMission.ini", self.game, qa.check_status)
        self.assertFalse(self.folder.exists())

    def test_missing_cleanup_cannot_pass(self):
        data = self.capture()
        data["cleanup"]["restored"] = False
        qa.save(self.folder / "observations.json", data)
        with self.assertRaisesRegex(ValueError, "Incomplete CEC"):
            cec.verify(self.root, 10)


class MatrixTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.directory = Path(temp.name).resolve()
        self.game = self.directory / "game"
        self.game.mkdir()
        self.original = self.game / "existing.ini"
        self.original.write_bytes(b"initial")
        self.added = self.game / "new.ini"
        self.pending = self.directory / "pending.json"
        for p in (patch.object(batch, "PENDING", self.pending), patch.object(batch, "processes", return_value=[])):
            p.start()
            self.addCleanup(p.stop)

    def stage(self):
        batch.snapshot(self.directory, {self.original: None, self.added: None})
        self.pending.write_bytes(b"pending")
        self.original.write_bytes(b"staged")
        self.added.write_bytes(b"new")

    def test_recover_interrupted_restore(self):
        self.stage()
        self.original.write_bytes(b"initial")
        batch.restore(self.directory, self.game)
        self.assertEqual(self.original.read_bytes(), b"initial")
        self.assertFalse(self.added.exists())
        self.assertFalse(self.pending.exists())

    def test_damaged_backup_retains_pending(self):
        self.stage()
        (self.directory / "backup/0").write_bytes(b"damaged")
        with self.assertRaisesRegex(ValueError, "Damaged"):
            batch.restore(self.directory, self.game)
        self.assertTrue(self.pending.exists())
        self.assertEqual(self.original.read_bytes(), b"staged")

    def test_busy_game_keeps_backups(self):
        self.stage()
        batch.processes.return_value = {15}
        with self.assertRaisesRegex(ValueError, "running"):
            batch.restore(self.directory, self.game)
        self.assertTrue(self.pending.exists())

    def test_profile_isolation(self):
        names = sorted(batch.DEPENDENCIES | {batch.RCS, "Unrelated"})
        original = "[LoadOrder]\n" + "".join(f"Mod{i}Directory={n},True,0\n" for i, n in enumerate(names, 1))
        original += "[Other]\nUnchanged=1\n"
        for profile, owners in qa.check()["profiles"].items():
            order, cfg = batch.profile_files(original, owners)
            self.assertTrue(order.endswith("[Other]\nUnchanged=1\n"))
            self.assertIn("Unrelated,False,0", order)
            self.assertEqual("SP_DynamicRCS,True" in order, profile == "baseline")
            self.assertEqual(order.count("SPEAR-QA-Baseline-"), 3 if profile == "baseline" else 0)
            self.assertEqual(cfg.count("Enabled = true"), len(owners["standalone"] + owners["builtin"]))

    def test_failure_closes_owned_game(self):
        batch.processes.side_effect = [set(), {11}, {11}, {11}, set()]
        with patch.object(batch, "mcp", side_effect=self.launch) as call, patch.object(
                qa, "bridge", return_value=dict(processId=11, sceneState="MainMenu")):
            with self.assertRaisesRegex(ValueError, "case failed"):
                with batch.session("server", self.game, set()):
                    raise ValueError("case failed")
            self.assertEqual(call.call_args.args[2], "close_game")

    def launch(self, server, game, command, **kwargs):
        if command == "launch_game":
            (game / "BepInEx").mkdir()
            (game / "BepInEx/LogOutput.log").write_bytes(b"fresh")
        return dict(processId=11, sceneState="MainMenu")

    def test_foreign_mission_is_preserved(self):
        batch.processes.side_effect = [set(), {11}, {11}, {11}]
        with patch.object(batch, "mcp", side_effect=self.launch) as call, patch.object(
                qa, "bridge", return_value=dict(processId=11, currentMissionPath="other.ini")):
            with self.assertRaisesRegex(ValueError, "Session changed"):
                with batch.session("server", self.game, set()):
                    pass
            self.assertEqual(call.call_count, 1)
