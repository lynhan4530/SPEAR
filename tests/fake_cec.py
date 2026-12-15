"""Offline bridge contract for the CEC 03 runner. No game or network calls."""
from pathlib import Path

import cec_qa as c


class FakeCec:
    def __init__(self):
        self.ids = dict(zip((c.CARRIER, c.NEAR, c.FAR, c.HALF, c.SUB, c.TARGET, c.JAMMER), range(1, 8)))
        self.now = self.wall = 20.0
        self.power = {}
        self.damaged = set()
        self.cleaned = self.jamming = False
        self.trace = None
        self.pid = 10

    def monotonic(self):
        return self.wall

    def sleep(self, seconds):
        self.wall += seconds

    def view(self, unit):
        names = {c.CARRIER: ["SPS-48", "SPS-49", "SPN-43", "SPS-67", "MK-95", "MK-95"],
                 c.SUB: [], c.HALF: ["SPS-37", "SPS-48"]}.get(unit, ["A", "B", "C"])
        rows = [dict(index=i, name=name, on=self.power.get(self.ids[unit], False),
                     air=i < 3, grade="Light" if (unit, i) in self.damaged else "No", destroyed=False)
                for i, name in enumerate(names)]
        total = min(3, len(rows))
        count = sum(row["grade"] == "No" for row in rows[:total])
        configured = "Tier3" if unit == c.HALF else "Tier2"
        factor = count / total if total else 1
        role, delay = {1: ("ReceiveOnly", 12), 2: ("Tier3", 4), 0: ("Offline", 0),
                       3: ("Tier2", 0)}[count] if count != total else (configured, 0)
        labels = ["SPEAR simulation · Air-search availability Unknown"]
        if total:
            labels = [f"SPEAR simulation · Air-search availability {factor:.1%} ({count}/{total})",
                      f"Configured {configured} → Effective {role.replace('ReceiveOnly', 'Receive-Only')}",
                      f"Peer resistance / range ×{factor:.3g} · Track refresh +{delay}s"]
        return dict(id=self.ids[unit], time=self.now, known=bool(total), intact=count, total=total,
                    configured=configured, factor=factor, role=role, delay=delay, radars=rows,
                    selected=True, overlay=True, labels=labels)

    def pair(self, action):
        rx, tx = (c.FAR if action == "far" else c.NEAR), c.CARRIER
        if action == "reverse":
            rx, tx = tx, rx
        count = self.view(c.CARRIER)["intact"]
        nm = 110 if action == "far" else 13
        max_nm = 250.0 * count / 3.0
        reach = count > 0 and nm <= max_nm
        allowed = count > 1 or (count == 1 and tx == c.NEAR)
        source_on = self.power.get(self.ids[tx], False)
        visible = source_on and allowed and reach and not self.trace
        return dict(receiver=self.ids[rx], sender=self.ids[tx], target=self.ids[c.TARGET], time=self.now,
                    local=False, source=source_on, consort=self.ids[tx] if visible else -1,
                    interaction="Tier3_TrackRelay" if allowed else "Incompatible",
                    nm=nm, unlimited=False,
                    maxNm=max_nm, inReach=reach)

    def __call__(self, command, **p):
        if command == "get_game_status":
            return dict(processId=self.pid, sceneState="InMission", currentMissionPath=c.MISSION,
                        isPaused=True, unitCount=7, missionElapsedTime=self.now)
        if command == "wait_mission_seconds":
            assert p["timeScale"] == 1 and p["pauseAfter"] and not p["allowPhysicsApprox"]
            self.now += p["seconds"]
            return dict(isPaused=True, timedOut=False)
        if command == "set_sensor_state":
            self.power[p["unitId"]] = p["enabled"]
            return {}
        if command == "take_game_screenshot":
            Path(p["outputPath"]).write_bytes(b"test")
            return {}
        if command == "order_jam":
            self.jamming = not p["stop"]
            return dict(stopped=p["stop"])
        assert command == "spear_cec" and p["pid"] == self.pid
        action = p["action"]
        if action == "begin":
            return dict(units=[dict(key=k, id=i) for k, i in self.ids.items()], mission=c.MISSION)
        if action == "read":
            return self.view(p["unit"])
        if action in ("damage", "repair"):
            unit, index = p["unit"], p["index"]
            assert p["unitId"] == self.ids[unit] and self.view(unit)["radars"][index]["name"] == p["sensor"]
            (self.damaged.add if action == "damage" else self.damaged.remove)((unit, index))
            return dict(index=index, grade=self.view(unit)["radars"][index]["grade"])
        if action in ("near", "far", "reverse"):
            return self.pair(action)
        if action == "trace":
            pair = self.pair("near" if p["unit"] == c.NEAR else "reverse")
            self.trace = self.now, pair["sender"], self.view(c.CARRIER)["delay"]
            return {key: pair[key] for key in ("receiver", "sender", "target")}
        if action == "finish":
            start, sender, delay = self.trace
            self.trace = None
            return dict(samples=[dict(time=start + i/8, local=False, source=True,
                                      delay=delay, total=3, intact=2 if delay == 4 else 1,
                                      consort=sender if i/8 >= delay else -1)
                                 for i in range(int((self.now - start)*8) + 1)])
        if action == "card":
            return dict(card="Simulated CEC offline", title=f"SPEAR simulation {self.view(c.CARRIER)['factor']:.1%}")
        if action == "loads":
            load = 2 if not self.damaged else 3
            return dict(time=self.now, active=self.jamming, immune=False, tier="test", distance=10,
                        mask=1, carrierId=1, peerId=2, jammerId=7,
                        carrier=dict(raw=2, scaled=load), peer=dict(raw=1, scaled=1), worst=load)
        if action == "cleanup":
            self.cleaned = True
            self.damaged.clear()
            return dict(restored=True)
        raise AssertionError(action)
