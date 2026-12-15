"""CEC 03 only. Drive the temporary SeaPowerAgyMCP bridge, then replay stored evidence."""
import json
import math
import re
import time

CARRIER = "Nimitz"
NEAR = "Ticonderoga"
FAR = "Yorktown"
HALF = "Belknap"
SUB = "Baton Rouge"
TARGET = "Tu-22M2"
JAMMER = "Tu-16P"
MISSION = "SPEAR-CEC-03.ini"
CASES = (
    "Intact baseline", "Power independence", "Excluded systems", "Unknown",
    "Single loss", "Four-second refresh", "Near and far reach", "Receive-only and 12 s",
    "Exactly half", "Offline", "Recovery", "EW resistance",
)


def save(path, data):
    path.write_text(json.dumps(data, indent=2, allow_nan=False), encoding="utf-8")


def capture(directory, pid, mission, bridge, check_status):
    if mission != MISSION:
        raise ValueError("CEC 03 needs its dedicated fixture")
    folder = directory / "cec03"
    folder.mkdir()
    data = {"pid": pid, "mission": mission}

    def status():
        current = bridge("get_game_status")
        check_status(current, pid, mission)
        return current["missionElapsedTime"]

    def probe(action, **kwargs):
        return bridge("spear_cec", pid=pid, action=action, **kwargs)

    def wait(seconds):
        status()
        result = bridge("wait_mission_seconds", seconds=seconds, timeScale=1, pauseAfter=True,
                        maxRealSeconds=12, allowPhysicsApprox=False)
        if result["timedOut"] or not result["isPaused"]:
            raise ValueError("CEC 03 mission wait failed")
        return status()

    def power(unit, enabled):
        status()
        bridge("set_sensor_state", unitId=ids[unit], sensorType="AirSearch", enabled=enabled)
        wait(1)

    def snapshot(key, unit=CARRIER, ew=False):
        status()
        shot = str(folder / (key + ".png"))
        bridge("take_game_screenshot", outputPath=shot, selectUnit=unit, openEwTab=ew)
        if ew:
            time.sleep(.6)
            bridge("take_game_screenshot", outputPath=shot)
            data[key + "Text"] = probe("card")
        data[key] = probe("read", unit=unit)
        save(folder / "observations.json", data)

    def change(sensor, damage=True, unit=CARRIER):
        # An index distinguishes duplicate rows such as MK-95. Keep the same index for repair.
        radar = next((r for r in data["baseline" if unit == CARRIER else "dlg"]["radars"]
                      if r["name"] == sensor), None)
        if radar is None:
            raise ValueError(f"{unit} missing fixture system {sensor}")
        result = probe("damage" if damage else "repair", unit=unit, unitId=ids[unit],
                       sensor=sensor, index=radar["index"])
        data.setdefault("changes", []).append(dict(unit=unit, sensor=sensor, **result))

    def trace(key, receiver, seconds):
        record = probe("trace", unit=receiver)
        data[key] = record
        try:
            record["pauseStart"] = wait(2)
            if seconds == 4:
                start = time.monotonic()
                time.sleep(5)
                record["wallPause"] = time.monotonic() - start
            record["pauseEnd"] = status()
            record["pausedPair"] = probe("near" if receiver == NEAR else "reverse")
            remaining = seconds - 2 + .5
            while remaining > 0:
                step = min(5, remaining)
                wait(step)
                remaining -= step
        finally:
            record.update(probe("finish"))
        snapshot(key + "After", receiver)

    def jam(stop):
        status()
        return bridge("order_jam", sourceUnitId=ids[JAMMER], targetUnitId=ids[CARRIER], stop=stop)

    status()
    begun = jamming = False
    try:
        session = probe("begin")
        begun = True
        ids = {u["key"]: u["id"] for u in session["units"]}
        data["ids"] = ids
        if (session["mission"] != mission or len(set(ids.values())) != 7
                or ids.keys() != {CARRIER, NEAR, FAR, HALF, SUB, TARGET, JAMMER}):
            raise ValueError("Unexpected CEC roster")
        power(NEAR, False)
        power(FAR, False)
        power(HALF, False)
        power(CARRIER, True)
        snapshot("baseline")
        snapshot("off", NEAR)
        power(NEAR, True)
        snapshot("on", NEAR)
        power(NEAR, False)
        snapshot("offAgain", NEAR)
        for sensor, key in (("SPS-67", "surface"), ("MK-95", "control")):
            change(sensor)
            snapshot(key)
            change(sensor, False)
            snapshot(key + "Restored")
        snapshot("unknown", SUB)
        data["healthyNear"] = probe("near")
        data["healthyFar"] = probe("far")
        change("SPN-43")
        snapshot("partial")
        data["heldNear"] = probe("near")
        data["near"] = probe("near")
        data["far"] = probe("far")
        snapshot("farView", FAR)
        change("SPN-43", False)
        power(CARRIER, False)
        probe("near")
        change("SPN-43")
        power(CARRIER, True)
        wait(2)
        snapshot("fourBefore", NEAR)
        trace("four", NEAR, 4)

        change("SPS-49")
        snapshot("receive")
        data["outgoing"] = probe("near")
        # Change direction before entering the timed band. No timer reset or backdating.
        change("SPS-49", False)
        snapshot("reverseSetup")
        power(CARRIER, False)
        power(NEAR, True)
        change("SPS-49")
        snapshot("twelveBefore")
        trace("twelve", CARRIER, 12)
        data["incoming"] = probe("reverse")
        snapshot("dlg", HALF)
        change("SPS-37", unit=HALF)
        snapshot("half", HALF)
        change("SPS-37", False, HALF)
        snapshot("dlgRestored", HALF)
        change("SPS-48")
        snapshot("offline", ew=True)
        data["offlineOut"] = probe("near")
        data["offlineIn"] = probe("reverse")
        for sensor, key in (("SPS-48", "one"), ("SPS-49", "two"), ("SPN-43", "three")):
            change(sensor, False)
            snapshot(key)
        data["recovered"] = probe("reverse")
        power(NEAR, False)
        power(CARRIER, True)
        jamming = True
        data["jam"] = jam(False)
        wait(2)
        snapshot("ewFull", ew=True)
        data["fullLoad"] = probe("loads")
        change("SPN-43")
        snapshot("ewReduced", ew=True)
        data["reducedLoad"] = probe("loads")
        change("SPN-43", False)
        snapshot("ewRestored")
    except Exception as exc:
        data["captureError"] = str(exc)
        raise
    finally:
        try:
            if begun:
                try:
                    if jamming:
                        data["stopJam"] = jam(True)
                finally:
                    data["cleanup"] = probe("cleanup")
                    data["finalTime"] = status()
        finally:
            save(folder / "observations.json", data)
            write_results(folder, data)


class MissingEvidence(ValueError):
    pass


def expect(ok, reason):
    if not ok:
        raise ValueError(reason)


def evidence(ok, reason):
    if not ok:
        raise MissingEvidence(reason)


def close(a, b):
    return math.isclose(a, b, rel_tol=1e-4, abs_tol=1e-7)


def check_trace(record, seconds, sender, receiver, target):
    evidence(not record.get("error"), record.get("error"))
    evidence((record["sender"], record["receiver"], record["target"]) == (sender, receiver, target),
             "Wrong track identity")
    samples = record["samples"]
    evidence(len(samples) >= 3, "Missing time series")
    start = samples[0]["time"]
    paused = record["pauseStart"]
    evidence(1.9 <= paused - start <= 2.3, "Missed pause checkpoint")
    if seconds == 4:
        evidence(record["wallPause"] >= 5, "Pause too short")
    expect(close(paused - record["pauseEnd"], 0), "Mission clock advanced during pause")
    pair = record["pausedPair"]
    evidence((pair["sender"], pair["receiver"], pair["target"]) == (sender, receiver, target)
             and pair["source"] and not pair["local"] and pair["inReach"] and pair["time"] == paused,
             "Invalid paused pair")
    evidence(pair["consort"] in (-1, sender), "Different consort during pause")
    expect(pair["interaction"] == "Tier3_TrackRelay", "Unexpected interaction during delay")
    expect(pair["consort"] == -1, "Track visible while paused before deadline")
    due = start + seconds
    previous = start
    first = None
    for sample in samples:
        now = sample["time"]
        evidence(0 <= now - previous <= .25, "Trace gap or backwards time")
        evidence(sample["source"] and not sample["local"], "Source lost or local sight present")
        expect((sample["intact"], sample["total"], sample["delay"]) ==
               (2 if seconds == 4 else 1, 3, seconds), "Band changed during trace")
        evidence(sample["consort"] in (-1, sender), "Different consort")
        if sample["consort"] == sender and first is None:
            first = now
        expect((sample["consort"] == sender) == (now >= due),
               f"At +{now-start:.3f}s expected visibility {now >= due}, got consort {sample['consort']}")
        previous = now
    evidence(previous >= due and first is not None, "No sample at or after deadline")
    detail = f"First visible +{first-start:.3f}s, {len(samples)} samples"
    if seconds == 4:
        detail += f", mission clock held at +{paused-start:.3f}s for {record['wallPause']:.2f} real seconds"
    return detail


def check_load(a, b, ids):
    for snapshot in (a, b):
        evidence((snapshot["carrierId"], snapshot["peerId"], snapshot["jammerId"]) ==
                 (ids[CARRIER], ids[NEAR], ids[JAMMER]), "Incorrect EW participants")
    evidence(a["active"] and b["active"] and not a["immune"] and not b["immune"],
             "Active non-immune EW comparison unavailable")
    evidence(a["time"] == b["time"] and a["tier"] == b["tier"] and a["mask"] == b["mask"]
             and close(a["distance"], b["distance"]),
             "Different comparison conditions")
    for endpoint in ("carrier", "peer"):
        evidence(close(a[endpoint]["raw"], b[endpoint]["raw"]), "Raw EW input changed")
        expect(close(a[endpoint]["raw"], a[endpoint]["scaled"]), "Incorrect baseline")
    baseline = a["carrier"]["scaled"]
    evidence(baseline > 0, "Zero Nimitz load")
    expect(close(b["carrier"]["scaled"], baseline * 1.5), "Nimitz resistance multiplier")
    expect(close(b["peer"]["scaled"], a["peer"]["scaled"]), "Peer was also scaled")
    for snapshot in (a, b):
        expect(close(snapshot["worst"], max(snapshot["peer"]["scaled"], snapshot["carrier"]["scaled"])),
               "Live pair result differs from endpoint maximum")
    return f"Nimitz {baseline:.6g} to {b['carrier']['scaled']:.6g}, peer {a['peer']['scaled']:.6g}"


def check_case(number, data, folder):
    ids = data["ids"]

    def view(key, unit=CARRIER):
        state = data[key]
        evidence((folder / (key + ".png")).stat().st_size > 0, f"Empty screenshot {key}")
        evidence(state["id"] == ids[unit] and state["selected"] and state["overlay"],
                 f"{key} selection or overlay unavailable")
        evidence(state["labels"], f"Missing rendered labels for {key}")
        return state

    def summary(key):
        state = data[key]
        return (f"{state['intact']}/{state['total']} ({state['factor']:.1%}), "
                f"{state['configured']} to {state['role']}, +{state['delay']}s")

    def band(key, intact, total, role, delay, unit=CARRIER, configured="Tier2"):
        state = view(key, unit)
        air = [r for r in state["radars"] if r["air"]]
        damaged = [r for r in air if r["grade"] != "No" or r["destroyed"]]
        evidence(len(air) == total and len(air) - len(damaged) == intact, f"{key} native counts differ")
        evidence(all(r["grade"] == "Light" and not r["destroyed"] for r in damaged),
                 f"{key} unexpected native damage grade")
        expect(state["known"] and (state["intact"], state["total"]) == (intact, total)
               and close(state["factor"], intact / total), f"{key} availability")
        evidence(state["configured"] == configured, f"{key} configured tier drift")
        expect(state["role"] == role and state["delay"] == delay, f"{key} role or delay")
        text = " ".join(state["labels"]).replace(",", ".")
        label = "Receive-Only" if role == "ReceiveOnly" else role
        expect("SPEAR simulation" in text and f"({intact}/{total})" in text and
               f"Configured {configured} → Effective {label}" in text, f"{key} simulation label")
        expect(re.search(rf"{re.escape(f'{100*intact/total:.1f}')}\s*%", text), f"{key} displayed percentage")
        if intact:
            factor = f"{intact/total:.3f}".rstrip("0").rstrip(".")
            expect(f"Peer resistance / range ×{factor} " in text and f"Track refresh +{delay}s" in text,
                   f"{key} displayed multiplier or delay")
        return air

    def pair(key, rx, tx):
        result = data[key]
        evidence((result["receiver"], result["sender"], result["target"]) == (ids[rx], ids[tx], ids[TARGET]),
                 f"{key} wrong pair")
        return result

    if number == 1:
        rows = band("baseline", 3, 3, "Tier2", 0)
        evidence({r["name"] for r in rows} == {"SPS-48", "SPS-49", "SPN-43"}, "Unexpected carrier roster")
        return summary("baseline")
    elif number == 2:
        for key, powered in (("off", False), ("on", True), ("offAgain", False)):
            rows = band(key, 3, 3, "Tier2", 0, NEAR)
            evidence(all(r["on"] == powered for r in rows), f"Power change missing at {key}")
        return "Off, on, off held " + summary("offAgain")
    elif number == 3:
        for key, sensor in (("surface", "SPS-67"), ("control", "MK-95")):
            band(key, 3, 3, "Tier2", 0)
            damage = [r for r in data[key]["radars"] if r["grade"] != "No"]
            evidence(len(damage) == 1 and damage[0]["name"] == sensor and not damage[0]["air"]
                     and damage[0]["grade"] == "Light" and not damage[0]["destroyed"],
                     f"Missing isolated damage on {sensor}")
            band(key + "Restored", 3, 3, "Tier2", 0)
            evidence(all(r["grade"] == "No" for r in data[key + "Restored"]["radars"]), "Repair missing")
        return "Both exclusion controls individually damaged and repaired, " + summary("controlRestored")
    elif number == 4:
        state = view("unknown", SUB)
        evidence(not any(r["air"] for r in state["radars"]), "Unexpected air-search entry")
        expect(not state["known"] and state["total"] == 0 and state["factor"] == 1 and state["delay"] == 0
               and "availability Unknown" in " ".join(state["labels"]), "Unknown fallback")
        return "No qualifying entries, Unknown, factor 1 and +0s"
    elif number in (5, 6, 7):
        rows = band("partial", 2, 3, "Tier3", 4)
        evidence([r["name"] for r in rows if r["grade"] != "No"] == ["SPN-43"]
                 and all(r["on"] for r in rows if r["name"] != "SPN-43"), "Wrong 2/3 setup")
        if number == 5:
            return summary("partial")
        if number == 6:
            view("fourBefore", NEAR)
            view("fourAfter", NEAR)
            held = pair("heldNear", NEAR, CARRIER)
            evidence(held["source"] and not held["local"] and held["inReach"], "Missing held-track control")
            expect(held["consort"] == ids[CARRIER], "Already-held track dropped on 3/3 -> 2/3 transition")
            evidence(data["fourBefore"]["time"] == data["four"]["samples"][0]["time"],
                     "Missed initial 4 s transition")
            return check_trace(data["four"], 4, ids[CARRIER], ids[NEAR], ids[TARGET])
        if number == 7:
            view("farView", FAR)
            for key, unit, inside in (("near", NEAR, True), ("far", FAR, False)):
                full = pair("healthy" + key.title(), unit, CARRIER)
                reduced = pair(key, unit, CARRIER)
                if full["unlimited"]:
                    evidence((reduced["nm"] < 100) == inside and reduced["source"], "Bad range fixture")
                    expect(full["inReach"] and not reduced["unlimited"]
                           and close(reduced["maxNm"], 100) and reduced["inReach"] == inside,
                           f"{key} incorrect range")
                else:
                    evidence((reduced["nm"] < 100) == inside and reduced["source"], "Bad range fixture")
                    expected_reduced = full["maxNm"] * (2.0 / 3.0)
                    expect(close(full["maxNm"], 250) and full["inReach"] and not reduced["unlimited"]
                           and close(reduced["maxNm"], expected_reduced)
                           and reduced["inReach"] == (reduced["nm"] <= expected_reduced),
                           f"{key} incorrect range")
            baseline_label = "Unlimited" if data["healthyNear"]["unlimited"] else f"{data['healthyNear']['maxNm']:.2f} nmi"
            return (f"{baseline_label} to {data['near']['maxNm']:.2f} nmi, "
                    f"{data['near']['nm']:.1f} ({'in' if data['near']['inReach'] else 'out'}), "
                    f"{data['far']['nm']:.1f} ({'in' if data['far']['inReach'] else 'out'})")
    elif number == 8:
        band("receive", 1, 3, "ReceiveOnly", 12)
        out = pair("outgoing", NEAR, CARRIER)
        evidence(out["source"] and not out["local"], "Missing outbound source control")
        expect(out["interaction"] == "Incompatible" and out["consort"] != ids[CARRIER], "Shared outbound")
        band("reverseSetup", 2, 3, "Tier3", 4)
        band("twelveBefore", 1, 3, "ReceiveOnly", 12)
        evidence(data["twelveBefore"]["time"] == data["twelve"]["samples"][0]["time"],
                 "Missed initial 12 s transition")
        band("twelveAfter", 1, 3, "ReceiveOnly", 12)
        inc = pair("incoming", CARRIER, NEAR)
        expect(inc["inReach"] and inc["consort"] == ids[NEAR], "Missing incoming track")
        timing = check_trace(data["twelve"], 12, ids[NEAR], ids[CARRIER], ids[TARGET])
        return f"Outbound blocked, {summary('receive')}. {timing}"
    elif number == 9:
        band("dlg", 2, 2, "Tier3", 0, HALF, "Tier3")
        rows = band("half", 1, 2, "ReceiveOnly", 12, HALF, "Tier3")
        evidence([r["name"] for r in rows if r["grade"] != "No"] == ["SPS-37"], "Wrong 1/2 setup")
        band("dlgRestored", 2, 2, "Tier3", 0, HALF, "Tier3")
        return summary("half")
    elif number == 10:
        band("offline", 0, 3, "Offline", 0)
        for result in (pair("offlineIn", CARRIER, NEAR), pair("offlineOut", NEAR, CARRIER)):
            expect(result["interaction"] == "Incompatible" and not result["inReach"]
                   and result["consort"] != result["sender"], "Offline peer still participates")
        expect("Simulated CEC offline" in data["offlineText"]["card"], "EW outage text")
        return "0/3, both directions blocked, simulated outage shown in EW"
    elif number == 11:
        band("offline", 0, 3, "Offline", 0)
        for key, count, role, delay in (("one", 1, "ReceiveOnly", 12), ("two", 2, "Tier3", 4),
                                        ("three", 3, "Tier2", 0)):
            rows = band(key, count, 3, role, delay)
            evidence(all(not r["on"] for r in rows), "Power changed during recovery")
            evidence({r["name"] for r in rows if r["grade"] == "No"} ==
                     set(("SPS-48", "SPS-49", "SPN-43")[:count]), "Wrong repair sequence")
        result = pair("recovered", CARRIER, NEAR)
        evidence(result["source"] and not result["local"] and result["time"] == data["three"]["time"],
                 "Missing immediate recovery control")
        expect(result["consort"] == ids[NEAR] and result["inReach"]
               and (result["unlimited"] or close(result["maxNm"], data["healthyNear"]["maxNm"])),
               "Track or reach did not recover")
        return "1/3 (+12s), 2/3 (+4s), 3/3 (+0s) with immediate track and restored range"
    elif number == 12:
        band("ewFull", 3, 3, "Tier2", 0)
        band("ewReduced", 2, 3, "Tier3", 4)
        band("ewRestored", 3, 3, "Tier2", 0)
        for key, value in (("ewFullText", "100.0"), ("ewReducedText", "66.7")):
            title = data[key]["title"].replace(",", ".")
            expect("SPEAR simulation" in title and value in title, "Incorrect EW tooltip")
        evidence(data["ewFull"]["time"] == data["fullLoad"]["time"] and
                 data["ewReduced"]["time"] == data["reducedLoad"]["time"], "EW readings out of sync")
        return check_load(data["fullLoad"], data["reducedLoad"], ids)
    raise ValueError(f"Unknown CEC test {number}")


def write_results(folder, data):
    results = {}
    for n, name in enumerate(CASES, 1):
        try:
            detail = check_case(n, data, folder)
            verdict = "PASS"
        except (MissingEvidence, KeyError, TypeError, IndexError, OSError) as exc:
            verdict, detail = "INCONCLUSIVE", str(exc)
        except ValueError as exc:
            verdict, detail = "FAIL", str(exc)
        results[f"TC-{n:02}"] = dict(name=name, verdict=verdict, detail=detail)
    save(folder / "results.json", results)
    return results


def verify(directory, pid):
    folder = directory / "cec03"
    data = json.loads((folder / "observations.json").read_text(encoding="utf-8"))
    results = write_results(folder, data)
    failures = []
    for key, row in results.items():
        print(f"{key} {row['verdict']} {row['detail']}")
        if row["verdict"] != "PASS":
            failures.append(key)
    expect(not data.get("captureError") and data.get("cleanup", {}).get("restored")
           and data.get("stopJam", {}).get("stopped") and "finalTime" in data
           and data["mission"] == MISSION and data["pid"] == pid,
           "Incomplete CEC capture or cleanup")
    expect(not failures, "CEC 03 failed or incomplete: " + ", ".join(failures))
    return results
