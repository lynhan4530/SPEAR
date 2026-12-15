using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SeaPowerTestBridge
{
    // Only built into the disposable development bridge. All calls run on Unity's main thread.
    internal sealed class CecProbe
    {
        public string Action { get; set; }
        public string Unit { get; set; }
        public string Sensor { get; set; }
        public int Index { get; set; }
        public int Pid { get; set; }
        public int UnitId { get; set; }
        public CecProbe() {}

        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance |
            BindingFlags.Public | BindingFlags.NonPublic;
        private const string Mission = "SPEAR-CEC-03.ini";
        private static readonly Dictionary<string, string> Roster = new Dictionary<string, string>
        {
            ["Nimitz"] = "usn_cvn_nimitz", ["Ticonderoga"] = "usn_cg_ticonderoga",
            ["Yorktown"] = "usn_cg_ticonderoga", ["Belknap"] = "usn_cg_belknap_72",
            ["Baton Rouge"] = "usn_ssn_los_angeles", ["Tu-22M2"] = "wp_tu-22m2",
            ["Tu-16P"] = "wp_tu-16p"
        };

        private static bool InFixture => string.Equals(Path.GetFileName(Globals.currentMissionFilePath),
            Mission, StringComparison.OrdinalIgnoreCase);

        // Resolve lazily. The bridge also runs in profiles with SPEAR disabled.
        private static class Api
        {
            // Mono may otherwise resolve all these fields when it first compiles Tick,
            // before the game has loaded any StreamingAssets plugins.
            static Api() { }

            internal static readonly Assembly Game = AppDomain.CurrentDomain.GetAssemblies()
                .Single(a => a.GetName().Name == "SPEAR.Game");
            internal static readonly Type Sim = Game.GetType("SPEAR.CEC.CecModuleSimulation", true);
            internal static readonly Type Cec = Game.GetType("SPEAR.CEC.CecCapability", true);
            internal static readonly Type Ui = Game.GetType("SPEAR.CEC.CecDebugOverlay", true);
            internal static readonly Type Ew = Game.GetType("DynamicEwMod.State.EwDatalinkManager", true);
            internal static readonly MethodInfo See = Cec.GetMethod("CooperatorSeesTarget", Flags);
            internal static readonly MethodInfo Best = Cec.GetMethod("FindBestTrackingCooperator", Flags);
        }

        private static object Member(object value, string name)
        {
            var type = value.GetType();
            var field = type.GetField(name, Flags);
            if (field != null) return field.GetValue(value);
            var property = type.GetProperty(name, Flags) ?? throw new MissingMemberException(type.Name, name);
            return property.GetValue(value);
        }

        private static object Call(Type type, string name, params object[] args) =>
            type.GetMethods(Flags).Single(m => m.Name == name && m.GetParameters().Length == args.Length)
                .Invoke(null, args);

        private static ObjectBase Resolve(string key)
        {
            string type = Roster[key];
            var unit = CoreEngineHandlers.FindUnitOrThrow(null, key, "CEC 03");
            if (unit.IsDestroyed || !string.Equals(unit._obp?._objectIniName, type, StringComparison.OrdinalIgnoreCase)
                || unit.IsPlayerObject == key.StartsWith("Tu-", StringComparison.Ordinal))
                throw new InvalidOperationException("Wrong CEC 03 unit: " + key);
            return unit;
        }

        private static bool Sees(ObjectBase unit, ObjectBase target) =>
            (bool)Api.See.Invoke(null, new object[] { unit, target });

        private static ObjectBase Best(ObjectBase unit, ObjectBase target) =>
            (ObjectBase)Api.Best.Invoke(null, new object[] { unit, target, true });

        // Observe the actual IMGUI strings only at the CEC simulation call site.
        private static Harmony observer;
        private static readonly List<string> Labels = new List<string>();
        private static int drawnFrame = -1, drawnUnit = -1;

        private static IEnumerable<CodeInstruction> ObserveLabels(IEnumerable<CodeInstruction> instructions)
        {
            var label = AccessTools.Method(typeof(GUILayout), "Label", new[] { typeof(string), typeof(GUILayoutOption[]) });
            foreach (var code in instructions)
            {
                if (code.Calls(label))
                {
                    code.opcode = OpCodes.Call;
                    code.operand = AccessTools.Method(typeof(CecProbe), nameof(RecordLabel));
                }
                yield return code;
            }
        }

        private static void RecordLabel(string text, GUILayoutOption[] options)
        {
            GUILayout.Label(text, options);
            if (Event.current.type != EventType.Repaint || owner == null) return;
            if (text.Contains("SPEAR simulation"))
            {
                Labels.Clear();
                drawnFrame = Time.frameCount;
                drawnUnit = Singleton<RenderPosition>.Instance.getSelectedObject()?.UniqueID ?? -1;
            }
            Labels.Add(text);
        }

        private static object State(ObjectBase unit)
        {
            object state = Call(Api.Sim, "GetState", unit);
            var tier = Member(Call(Api.Cec, "GetPlatformProfile", unit), "CecTier");
            var role = state.GetType().GetMethod("Role", Flags).Invoke(state, new[] { tier });
            var sensors = unit._obp._sensorSystems;
            var rows = new List<object>();
            for (int i = 0; i < sensors.Count; i++)
            {
                if (!(sensors[i] is SensorSystemRadar radar)) continue;
                rows.Add(new {
                    index = i, name = radar._systemName, on = radar.IsOn.Value,
                    air = unit._obp._airSearchRadars?.Contains(radar) == true,
                    grade = radar.CurrentDamageType.ToString(), integrity = radar.CurrentIntegrityPercent,
                    destroyed = radar.IsDestroyed, inoperable = radar.Inoperable.Value
                });
            }
            return new {
                id = unit.UniqueID, name = unit.DisplayNameShort, time = GameTime.missionElapsedTime,
                known = Member(state, "Known"), intact = Member(state, "Intact"), total = Member(state, "Total"),
                configured = tier.ToString(), role = role.ToString(), factor = Member(state, "Factor"),
                delay = Member(state, "Delay"), radars = rows,
                labels = drawnUnit == unit.UniqueID && Time.frameCount - drawnFrame <= 2
                    ? Labels.ToArray() : Array.Empty<string>(),
                selected = Singleton<RenderPosition>.Instance.getSelectedObject() == unit,
                overlay = Api.Ui.GetField("IsOpen", Flags).GetValue(null)
            };
        }

        private static object Pair(ObjectBase receiver, ObjectBase sender)
        {
            var distance = (float)Call(Api.Cec, "HorizontalDistance", receiver.transform.position, sender.transform.position);
            var reach = (float)Call(Api.Cec, "GetDatalinkMaxReachNm", receiver, sender);
            var target = Resolve("Tu-22M2");
            var best = Best(receiver, target);
            return new {
                receiver = receiver.UniqueID, sender = sender.UniqueID, target = target.UniqueID,
                time = GameTime.missionElapsedTime, local = Sees(receiver, target), source = Sees(sender, target),
                consort = best == null ? -1 : best.UniqueID,
                interaction = Call(Api.Cec, "EvaluateInteraction", receiver, sender).ToString(),
                nm = distance * 0.036285132f, unlimited = float.IsPositiveInfinity(reach),
                maxNm = float.IsPositiveInfinity(reach) ? (float?)null : reach,
                inReach = Call(Api.Cec, "ArePlatformsInDatalinkReach", receiver, sender, distance)
            };
        }

        private static readonly Dictionary<ObjectBase, bool> Auto = new Dictionary<ObjectBase, bool>();
        private static readonly HashSet<SensorSystemRadar> Changed = new HashSet<SensorSystemRadar>();
        private static bool? previousOverlay;
        private static ObjectBase owner;

        private object Change(ObjectBase unit)
        {
            bool allowed = Unit == "Nimitz" && (Sensor == "SPS-48" || Sensor == "SPS-49" ||
                Sensor == "SPN-43" || Sensor == "MK-95" || Sensor == "SPS-67") ||
                Unit == "Belknap" && Sensor == "SPS-37";
            if (!allowed || unit.UniqueID != UnitId || Index < 0 || Index >= unit._obp._sensorSystems.Count ||
                !(unit._obp._sensorSystems[Index] is SensorSystemRadar radar) || radar._systemName != Sensor)
                throw new InvalidOperationException("Wrong CEC 03 radar or instance");
            if (Action == "damage")
            {
                if (!Changed.Contains(radar))
                {
                    if (radar.CurrentDamageType != DamageValues.DamageType.No || radar.CurrentIntegrityPercent < 99.99f)
                        throw new InvalidOperationException("Expected intact system");
                    if (!Auto.ContainsKey(unit)) Auto.Add(unit, unit.Compartments.AutoDC);
                    unit.Compartments.AutoDC = false;
                    Changed.Add(radar);
                    radar.AddDamage(radar.CurrentIntegrity * 0.2f);
                }
            }
            else if (Changed.Contains(radar))
            {
                radar.DebugRepair();
                if (!Restored(radar)) throw new InvalidOperationException("Repair unsuccessful: " + Sensor);
                Changed.Remove(radar);
            }
            else throw new InvalidOperationException("Cannot repair an untouched system");
            // Read the simulation in the next request, after the frame cache expires.
            return new { index = Index, grade = radar.CurrentDamageType.ToString(), frame = Time.frameCount };
        }

        private static bool Restored(SensorSystemRadar system) =>
            system.CurrentDamageType == DamageValues.DamageType.No && !system.IsDestroyed &&
            !system.Inoperable.Value && system.CurrentIntegrityPercent >= 99.99f;

        private static ObjectBase rx, tx, contact;
        private static readonly List<object> Samples = new List<object>();
        private static double last;
        private static string traceError;

        internal static void Tick()
        {
            if (ReferenceEquals(rx, null)) return;
            SampleTrace();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void SampleTrace()
        {
            try
            {
                if (!InFixture || rx == null || tx == null || contact == null || owner == null ||
                    GameTime.missionElapsedTime < last || Samples.Count >= 8192)
                    throw new InvalidOperationException("Trace interrupted");
                double now = GameTime.missionElapsedTime;
                if (now == last) return;
                var best = Best(rx, contact);
                var state = Call(Api.Sim, "GetState", owner);
                Samples.Add(new {
                    time = now, source = Sees(tx, contact), local = Sees(rx, contact),
                    delay = Member(state, "Delay"), intact = Member(state, "Intact"), total = Member(state, "Total"),
                    consort = best == null ? -1 : best.UniqueID
                });
                last = now;
            }
            catch (Exception ex)
            {
                traceError = ex.GetBaseException().Message;
                rx = tx = contact = null;
            }
        }

        private static void Clear()
        {
            observer?.UnpatchSelf();
            observer = null;
            Labels.Clear();
            rx = tx = contact = owner = null;
            Samples.Clear();
            Changed.Clear();
            Auto.Clear();
            previousOverlay = null;
        }

        private static object EwText(ObjectBase unit)
        {
            var type = Api.Game.GetType("DynamicEwMod.UI.EwUnitStatusTabPatch", true);
            object hosts = type.GetField("_hosts", Flags).GetValue(null);
            object[] args = { Globals._mainGameViewModel.UnitStatus, null };
            if (!(bool)hosts.GetType().GetMethod("TryGetValue").Invoke(hosts, args)) return null;
            object panel = Member(args[1], "Panel");
            if (panel == null || !ReferenceEquals(Member(panel, "_unit"), unit)) return null;
            return new {
                card = Member(Member(panel, "_spectrumDatalinkText"), "Text"),
                title = Member(Member(panel, "_dlTipTitleText"), "Text")
            };
        }

        private static object EwLoads(ObjectBase a, ObjectBase b)
        {
            var jammer = Resolve("Tu-16P");
            var active = jammer._obp._ecmSystems
                .Any(s => s.Jams.Value && s._associatedTarget == a && s.IsOn.Value);
            object[] profileArgs = { a, b, null };
            var profile = Call(Api.Ew, "ResolvePeerLinkProfile", profileArgs);
            var tier = Member(profile, "Tier");
            var mask = Call(Api.Ew, "GetBandMaskForDatalinkFlags", profileArgs[2], tier);
            float distance = Vector3.Distance(a.transform.position, b.transform.position);
            var math = Api.Game.GetType("DynamicEwMod.Physics.EwPhysicsMath", true);
            float km = distance * (float)((double)math.GetField("UnityToMeters", Flags).GetValue(null) / 1000.0);
            object Endpoint(ObjectBase unit, ObjectBase other)
            {
                var raw = Call(Api.Ew, "ComputeReceiverBandJamLoad", unit.transform.position,
                    other.transform.position, unit._taskforce, profile, km, mask);
                var state = Call(Api.Sim, "GetState", unit);
                return new { raw, scaled = state.GetType().GetMethod("PeerLoad", Flags).Invoke(state, new[] { raw }) };
            }
            Call(Api.Ew, "ResetPeerCache");
            return new {
                time = GameTime.missionElapsedTime, active, immune = Member(profile, "IsSatcom"),
                carrierId = a.UniqueID, peerId = b.UniqueID, jammerId = jammer.UniqueID, mask,
                tier = tier.ToString(), distance, carrier = Endpoint(a, b), peer = Endpoint(b, a),
                worst = Call(Api.Ew, "EvaluatePeerJamLoad", a, b, distance, null)
            };
        }

        internal object Run()
        {
            if (!InFixture || !GameTime.IsPaused() || Pid != System.Diagnostics.Process.GetCurrentProcess().Id)
                throw new InvalidOperationException("Expected paused CEC 03 in the requested process");
            var carrier = Resolve("Nimitz");
            if (Action == "begin")
            {
                if (!ReferenceEquals(owner, null) && owner != carrier) Clear();
                foreach (string key in Roster.Keys) Resolve(key);
                if (owner != null) throw new InvalidOperationException("CEC 03 already in progress");
                observer = new Harmony("spear.qa.cec03.labels");
                observer.Patch(Api.Ui.GetMethod("DrawModuleSimulation", Flags),
                    transpiler: new HarmonyMethod(typeof(CecProbe), nameof(ObserveLabels)));
                owner = carrier;
                previousOverlay ??= (bool)Api.Ui.GetField("IsOpen", Flags).GetValue(null);
                Api.Ui.GetField("IsOpen", Flags).SetValue(null, true);
                return new { mission = Mission, units = Roster.Keys.Select(key =>
                    new { key, id = Resolve(key).UniqueID }).ToArray() };
            }
            if (owner == null || owner != carrier) throw new InvalidOperationException("CEC 03 session changed");
            switch (Action)
            {
                case "read": return State(Resolve(Unit));
                case "damage":
                case "repair": return Change(Resolve(Unit));
                case "near": return Pair(Resolve("Ticonderoga"), carrier);
                case "far": return Pair(Resolve("Yorktown"), carrier);
                case "reverse": return Pair(carrier, Resolve("Ticonderoga"));
                case "card": return EwText(carrier);
                case "loads": return EwLoads(carrier, Resolve("Ticonderoga"));
                case "trace":
                    if (Unit != "Nimitz" && Unit != "Ticonderoga") throw new ArgumentException("Bad receiver");
                    rx = Resolve(Unit);
                    tx = Unit == "Nimitz" ? Resolve("Ticonderoga") : carrier;
                    contact = Resolve("Tu-22M2");
                    Samples.Clear();
                    traceError = null;
                    last = -1;
                    Tick();
                    return new { receiver = rx?.UniqueID, sender = tx?.UniqueID, target = contact?.UniqueID };
                case "finish":
                    Tick();
                    rx = tx = contact = null;
                    return new { samples = Samples.ToArray(), error = traceError };
                case "cleanup":
                    bool restored = true;
                    try
                    {
                        foreach (var sensor in Changed)
                        {
                            sensor.DebugRepair();
                            restored &= Restored(sensor);
                        }
                    }
                    finally
                    {
                        foreach (var entry in Auto)
                        {
                            entry.Key.Compartments.AutoDC = entry.Value;
                            restored &= entry.Key.Compartments.AutoDC == entry.Value;
                        }
                        Api.Ui.GetField("IsOpen", Flags).SetValue(null, previousOverlay.Value);
                        Clear();
                    }
                    return new { restored };
                default: throw new ArgumentException("Unknown CEC 03 action");
            }
        }
    }
}
