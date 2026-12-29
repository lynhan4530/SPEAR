#nullable disable
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai
{
    internal struct PendingSemiAutoThreat
    {
        public int ShipId;
        public int TargetId;
        public ObjectBase Ship;
        public ObjectBase Target;
        public string AmmoDisplayName;
        public double LastSeenTime;
    }

    internal struct HotkeyBinding
    {
        public KeyCode Key;
        public bool RequireCtrl;
        public bool RequireShift;
        public bool RequireAlt;
        public string DisplayText;

        public bool IsPressedDown()
        {
            if (Key == KeyCode.None || !Input.GetKeyDown(Key))
                return false;

            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            return ctrl == RequireCtrl && shift == RequireShift && alt == RequireAlt;
        }

        public static HotkeyBinding Parse(string spec)
        {
            var binding = new HotkeyBinding
            {
                Key = KeyCode.A,
                RequireCtrl = true,
                RequireShift = true,
                RequireAlt = false,
                DisplayText = "Ctrl+Shift+A"
            };

            if (string.IsNullOrWhiteSpace(spec))
                return binding;

            string[] parts = spec.Split('+');
            bool ctrl = false;
            bool shift = false;
            bool alt = false;
            KeyCode key = KeyCode.None;

            for (int i = 0; i < parts.Length; i++)
            {
                string token = parts[i].Trim();
                if (token.Length == 0) continue;
                if (string.Equals(token, "Ctrl", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token, "Control", StringComparison.OrdinalIgnoreCase))
                    ctrl = true;
                else if (string.Equals(token, "Shift", StringComparison.OrdinalIgnoreCase))
                    shift = true;
                else if (string.Equals(token, "Alt", StringComparison.OrdinalIgnoreCase))
                    alt = true;
                else if (Enum.TryParse(token, ignoreCase: true, out KeyCode parsed))
                    key = parsed;
            }

            if (key == KeyCode.None)
                return binding;

            return new HotkeyBinding
            {
                Key = key,
                RequireCtrl = ctrl,
                RequireShift = shift,
                RequireAlt = alt,
                DisplayText = spec.Trim()
            };
        }
    }

    internal struct AuthorizedClearanceEntry
    {
        public ObjectBase Ship;
        public ObjectBase Target;
    }

    /// <summary>
    /// Tracks persistent TAO Semi-Auto target clearances ((shipId, targetId)), pending ready threats,
    /// rate-limited tactical alerts, and configurable hotkey binding (default Ctrl+Shift+A).
    /// Zero allocations on steady-state checks.
    /// </summary>
    internal static class AiAwsRuntimeState
    {
        private static readonly Dictionary<long, AuthorizedClearanceEntry> AuthorizedTargets = new Dictionary<long, AuthorizedClearanceEntry>(64);
        private static readonly Dictionary<long, PendingSemiAutoThreat> PendingThreats = new Dictionary<long, PendingSemiAutoThreat>(64);
        private static readonly Dictionary<long, double> LastAlertTimes = new Dictionary<long, double>(64);
        private static readonly List<long> PruneKeysScratch = new List<long>(32);

        private static ConfigEntry<string> _hotkeyConfig;
        private static HotkeyBinding _hotkey = HotkeyBinding.Parse("Ctrl+Shift+A");
        private static double _lastPruneTime = -1.0;

        internal static string HotkeyDisplay => _hotkey.DisplayText;

        internal static void BindConfig(ConfigFile config)
        {
            if (config == null)
                return;

            _hotkeyConfig = config.Bind(
                "AI",
                "SemiAutoAuthorizeKey",
                "Ctrl+Shift+A",
                "Hotkey to authorize all currently pending ready Semi-Auto AAW SAM threats on the selected ship (or its formation, or the player taskforce if none selected).");
            _hotkey = HotkeyBinding.Parse(_hotkeyConfig.Value);
            _hotkeyConfig.SettingChanged += OnHotkeyConfigChanged;
        }

        private static void OnHotkeyConfigChanged(object sender, EventArgs e)
        {
            if (_hotkeyConfig != null)
                _hotkey = HotkeyBinding.Parse(_hotkeyConfig.Value);
        }

        internal static void UnbindConfig()
        {
            if (_hotkeyConfig != null)
            {
                _hotkeyConfig.SettingChanged -= OnHotkeyConfigChanged;
                _hotkeyConfig = null;
            }
        }

        internal static void Reset()
        {
            AuthorizedTargets.Clear();
            PendingThreats.Clear();
            LastAlertTimes.Clear();
            PruneKeysScratch.Clear();
            _lastPruneTime = -1.0;
        }

        internal static bool HasTaoClearance(int shipId, int targetId)
        {
            return AuthorizedTargets.ContainsKey(AiAwsMath.MakeTargetClearanceKey(shipId, targetId));
        }

        internal static void RecordPendingAndAlert(
            ObjectBase ship,
            ObjectBase target,
            string ammoDisplayName)
        {
            if (ship == null || target == null || ship.IsDestroyed || target.IsDestroyed)
                return;

            long key = AiAwsMath.MakeTargetClearanceKey(ship.UniqueID, target.UniqueID);
            if (AuthorizedTargets.ContainsKey(key))
                return;

            double now = GameTime.missionElapsedTime;
            PendingThreats[key] = new PendingSemiAutoThreat
            {
                ShipId = ship.UniqueID,
                TargetId = target.UniqueID,
                Ship = ship,
                Target = target,
                AmmoDisplayName = ammoDisplayName ?? "SAM",
                LastSeenTime = now
            };

            if (!ship.IsPlayerObject)
                return;

            if (!LastAlertTimes.TryGetValue(key, out double lastAlert) ||
                now - lastAlert >= AiAwsMath.SemiAutoAlertCooldownSec)
            {
                LastAlertTimes[key] = now;
                string shipName = string.IsNullOrEmpty(ship.DisplayNameFull) ? "Ship" : ship.DisplayNameFull;
                string targetName = string.IsNullOrEmpty(target.DisplayNameFull) ? "Air Contact" : target.DisplayNameFull;
                string msg = $"{shipName}: Ready to engage {targetName} with {ammoDisplayName ?? "SAM"} (Semi-Auto — {_hotkey.DisplayText} to authorize)";
                TryRaiseAlert(ship, msg);
            }
        }

        internal static void Tick(double now)
        {
            if (_hotkey.IsPressedDown() && Globals._playerTaskforce != null)
            {
                AuthorizeFromCurrentSelection(now);
            }

            if (now - _lastPruneTime >= 1.0 || now < _lastPruneTime)
            {
                _lastPruneTime = now;
                PruneStale(now);
            }
        }

        internal static int AuthorizeFromCurrentSelection(double now)
        {
            Taskforce playerTf = Globals._playerTaskforce;
            if (playerTf == null)
                return 0;

            ObjectBase selected = ResolveSelectedPlayerUnit();
            UnitFormation targetFormation = selected?.Formation;

            int granted = 0;
            ObjectBase alertAnchor = selected;
            PruneKeysScratch.Clear();

            foreach (KeyValuePair<long, PendingSemiAutoThreat> kv in PendingThreats)
            {
                PendingSemiAutoThreat p = kv.Value;
                if (p.Ship == null || p.Target == null || p.Ship.IsDestroyed || p.Target.IsDestroyed)
                {
                    PruneKeysScratch.Add(kv.Key);
                    continue;
                }

                if (!p.Ship.IsPlayerObject || now - p.LastSeenTime > 12.0)
                    continue;

                bool inScope;
                if (targetFormation != null)
                    inScope = ReferenceEquals(p.Ship.Formation, targetFormation);
                else if (selected != null && (selected is Vessel || selected is LandUnit))
                    inScope = ReferenceEquals(p.Ship, selected);
                else
                    inScope = ReferenceEquals(p.Ship._taskforce, playerTf);

                if (!inScope)
                    continue;

                if (!AuthorizedTargets.ContainsKey(kv.Key))
                {
                    AuthorizedTargets[kv.Key] = new AuthorizedClearanceEntry
                    {
                        Ship = p.Ship,
                        Target = p.Target
                    };
                    granted++;
                    if (alertAnchor == null)
                        alertAnchor = p.Ship;
                }
                PruneKeysScratch.Add(kv.Key);
            }

            for (int i = 0; i < PruneKeysScratch.Count; i++)
                PendingThreats.Remove(PruneKeysScratch[i]);
            PruneKeysScratch.Clear();

            if (granted > 0)
            {
                string scopeLabel = targetFormation != null
                    ? (string.IsNullOrEmpty(targetFormation.Name) ? "formation" : targetFormation.Name)
                    : (selected != null && (selected is Vessel || selected is LandUnit)
                        ? (string.IsNullOrEmpty(selected.DisplayNameFull) ? "ship" : selected.DisplayNameFull)
                        : "taskforce");
                TryRaiseAlert(alertAnchor, $"TAO Authorized: {granted} pending Semi-Auto SAM engagement(s) cleared on {scopeLabel}.");
            }

            return granted;
        }

        private static void PruneStale(double now)
        {
            if (PendingThreats.Count > 0)
            {
                PruneKeysScratch.Clear();
                foreach (KeyValuePair<long, PendingSemiAutoThreat> kv in PendingThreats)
                {
                    PendingSemiAutoThreat p = kv.Value;
                    bool dead = p.Ship == null || p.Target == null || p.Ship.IsDestroyed || p.Target.IsDestroyed;
                    bool stale = now - p.LastSeenTime > 15.0;
                    bool trackLost = !dead && p.Ship._taskforce != null && !AiObservationHelper.TryGetPlottedPosition(p.Ship, p.Target, out _);
                    if (dead || stale || trackLost)
                        PruneKeysScratch.Add(kv.Key);
                }
                for (int i = 0; i < PruneKeysScratch.Count; i++)
                {
                    long k = PruneKeysScratch[i];
                    PendingThreats.Remove(k);
                }
                PruneKeysScratch.Clear();
            }

            if (AuthorizedTargets.Count > 0)
            {
                PruneKeysScratch.Clear();
                foreach (KeyValuePair<long, AuthorizedClearanceEntry> kv in AuthorizedTargets)
                {
                    AuthorizedClearanceEntry entry = kv.Value;
                    ObjectBase ship = entry.Ship;
                    ObjectBase target = entry.Target;
                    bool dead = ship == null || target == null || ship.IsDestroyed || target.IsDestroyed;
                    bool trackLost = !dead && ship._taskforce != null &&
                                     !AiObservationHelper.TryGetPlottedPosition(ship, target, out _) &&
                                     !(target is Missile m && AiObservationHelper.IsMissileObservable(ship, m));
                    if (dead || trackLost)
                        PruneKeysScratch.Add(kv.Key);
                }
                for (int i = 0; i < PruneKeysScratch.Count; i++)
                {
                    long k = PruneKeysScratch[i];
                    AuthorizedTargets.Remove(k);
                    LastAlertTimes.Remove(k);
                }
                PruneKeysScratch.Clear();
            }
        }

        private static ObjectBase ResolveSelectedPlayerUnit()
        {
            var mgvm = Globals._mainGameViewModel;
            var sel = mgvm?.SelectedObject?.Value;
            ObjectBase unit = sel as ObjectBase ?? (sel as Vehicle)?.Object;
            if (unit != null && unit.IsPlayerObject && !unit.IsDestroyed)
                return unit;
            return null;
        }

        private static void TryRaiseAlert(ObjectBase anchor, string message)
        {
            try
            {
                if (anchor != null)
                    Globals._mainGameViewModel?.RaiseAlert(anchor, message);
            }
            catch
            {
                // Alert UI unavailable in headless/transition frames.
            }
        }
    }

    internal sealed class AiAwsHotkeyBehaviour : MonoBehaviour
    {
        private void Update()
        {
            if (!AiPlugin.IsActive)
                return;

            AiAwsRuntimeState.Tick(GameTime.missionElapsedTime);
        }
    }
}
