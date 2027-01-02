#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;
using UnityEngine.Rendering;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// Procedural zero-GC steel RAST/Beartrap/ASIST haul-down cable and deck-matched
    /// pitch/roll winching inside HelicopterLanding, plus Amber marginal sea-state
    /// quiescent deck-lull waiting for unassisted helicopters.
    /// Immediately releases and hides pooled cables on exit, abort, destroy,
    /// CarrierMishaps wave-off/detach, quick-load, scene unload, or shutdown.
    /// </summary>
    [HarmonyPatch]
    internal static class RastHaulDownVisualPatch
    {
        private const int MaxPool = 8;
        private const float CableWidthUnity = 0.018f;
        private const float PitchRollMatchDegPerSec = 18f;
        private const float LateralCenterGain = 3.0f;
        private const float AmberHoverMinHeightUnity = 0.08f;
        private const float AmberHoverMaxHeightUnity = 0.25f;
        private const float AmberMaxLullWaitSec = 20f;

        private sealed class CableSlot
        {
            public GameObject Root;
            public LineRenderer Line;
            public HelicopterLanding Owner;
            public Transform DeckTransform;
            public Vector3 RecoveryLocalPos;
            public bool InUse;
        }

        private static readonly AccessTools.FieldRef<HelicopterLanding, Vector3> RefCurrentPosition =
            CreateFieldRef<HelicopterLanding, Vector3>("_currentPosition");
        private static readonly AccessTools.FieldRef<HelicopterLanding, Vector3> RefEndPosition =
            CreateFieldRef<HelicopterLanding, Vector3>("_endPosition");
        private static readonly AccessTools.FieldRef<HelicopterLanding, bool> RefHasLanded =
            CreateFieldRef<HelicopterLanding, bool>("hasLanded");
        private static readonly AccessTools.FieldRef<HelicopterLanding, Helicopter> RefHelicopter =
            CreateFieldRef<HelicopterLanding, Helicopter>("_helicopter");

        private static readonly CableSlot[] _pool = new CableSlot[MaxPool];
        private static readonly Dictionary<int, double> _amberHoverStartTimes = new Dictionary<int, double>(16);
        private static Material _cableMaterial;
        private static bool _poolInitialized;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string fieldName)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), fieldName);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            for (int i = 0; i < MaxPool; i++)
            {
                CableSlot slot = _pool[i];
                if (slot != null)
                {
                    slot.InUse = false;
                    slot.Owner = null;
                    slot.DeckTransform = null;
                    if (slot.Root != null)
                        UnityEngine.Object.Destroy(slot.Root);
                    _pool[i] = null;
                }
            }
            if (_cableMaterial != null)
            {
                UnityEngine.Object.Destroy(_cableMaterial);
                _cableMaterial = null;
            }
            _poolInitialized = false;
            _amberHoverStartTimes.Clear();
        }

        private static void EnsurePool()
        {
            if (_poolInitialized)
                return;

            _poolInitialized = true;
            if (_cableMaterial == null)
            {
                Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    _cableMaterial = new Material(shader)
                    {
                        color = new Color(0.18f, 0.20f, 0.22f, 1f),
                        hideFlags = HideFlags.HideAndDontSave
                    };
                }
            }

            for (int i = 0; i < MaxPool; i++)
            {
                var go = new GameObject($"SpearAirOps_RastCable_{i}");
                go.hideFlags = HideFlags.HideAndDontSave;
                go.SetActive(false);

                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.positionCount = 2;
                lr.startWidth = CableWidthUnity;
                lr.endWidth = CableWidthUnity;
                lr.numCapVertices = 2;
                lr.shadowCastingMode = ShadowCastingMode.Off;
                lr.receiveShadows = false;
                if (_cableMaterial != null)
                    lr.sharedMaterial = _cableMaterial;
                lr.startColor = new Color(0.22f, 0.24f, 0.26f, 1f);
                lr.endColor = new Color(0.15f, 0.17f, 0.19f, 1f);

                _pool[i] = new CableSlot
                {
                    Root = go,
                    Line = lr,
                    InUse = false
                };
            }
        }

        private static CableSlot FindSlot(HelicopterLanding owner)
        {
            if (owner == null)
                return null;
            for (int i = 0; i < MaxPool; i++)
            {
                CableSlot slot = _pool[i];
                if (slot != null && slot.InUse && ReferenceEquals(slot.Owner, owner))
                    return slot;
            }
            return null;
        }

        private static CableSlot AcquireSlot(HelicopterLanding owner, Transform deckTransform, Vector3 recoveryLocalPos)
        {
            if (owner == null || deckTransform == null)
                return null;

            CableSlot existing = FindSlot(owner);
            if (existing != null)
                return existing;

            EnsurePool();
            for (int i = 0; i < MaxPool; i++)
            {
                CableSlot slot = _pool[i];
                if (slot == null || slot.InUse || slot.Root == null || slot.Line == null)
                    continue;

                slot.InUse = true;
                slot.Owner = owner;
                slot.DeckTransform = deckTransform;
                slot.RecoveryLocalPos = recoveryLocalPos;

                slot.Root.transform.SetParent(deckTransform, worldPositionStays: false);
                slot.Root.transform.localPosition = Vector3.zero;
                slot.Root.transform.localRotation = Quaternion.identity;
                slot.Root.transform.localScale = Vector3.one;
                slot.Root.SetActive(true);
                return slot;
            }

            return null;
        }

        private static void ReleaseSlot(CableSlot slot)
        {
            if (slot == null)
                return;

            slot.InUse = false;
            slot.Owner = null;
            slot.DeckTransform = null;
            if (slot.Root != null)
            {
                slot.Root.SetActive(false);
                slot.Root.transform.SetParent(null, worldPositionStays: false);
            }
        }

        private static void ReleaseByOwner(HelicopterLanding owner)
        {
            CableSlot slot = FindSlot(owner);
            if (slot != null)
                ReleaseSlot(slot);
        }

        private static bool IsRastCablePair(FlightDeck deck, Helicopter helo)
        {
            if (!AirOpsPlugin.EnableRastHaulDownAnimation || deck == null || helo == null)
                return false;
            if (deck._baseObject == null || deck._baseObject is LandUnit)
                return false;

            bool compat = AirOpsDeckGateService.IsHeloRastCompatible(
                deck, helo._obp?._objectIniName, helo._hp?._assistedLandingSeaStates, out AirOpsRastSystemKind sys);
            if (!compat)
                return false;

            // Harpoon-Grid uses a flush deck-lock pin with no winch cable.
            return sys == AirOpsRastSystemKind.Rast ||
                   sys == AirOpsRastSystemKind.Beartrap ||
                   sys == AirOpsRastSystemKind.Asist;
        }

        private static Vector3 GetHeloBellyLocalPos(Helicopter helo)
        {
            float pivotY = helo._obp != null ? helo._obp._onGroundPivot.y : 0f;
            Vector3 p = helo.transform.localPosition;
            p.y += pivotY;
            return p;
        }

        [HarmonyPatch(typeof(HelicopterLanding), nameof(HelicopterLanding.onEnter))]
        [HarmonyPostfix]
        private static void OnEnterPostfix(HelicopterLanding __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefHelicopter == null)
                return;

            FlightDeckTask task = __instance._flightDeckTask;
            FlightDeck deck = task?._flightDeck;
            Helicopter helo = RefHelicopter(__instance);
            if (helo != null)
                _amberHoverStartTimes.Remove(helo.GetInstanceID());

            if (deck?._baseObject == null || helo == null || task._recoveryPoint == null)
                return;

            if (!IsRastCablePair(deck, helo))
                return;

            Vector3 recPos = task._recoveryPoint._position;
            CableSlot slot = AcquireSlot(__instance, deck._baseObject.transform, recPos);
            if (slot != null && slot.Line != null)
            {
                slot.Line.SetPosition(0, recPos);
                slot.Line.SetPosition(1, GetHeloBellyLocalPos(helo));
            }
        }

        [HarmonyPatch(typeof(HelicopterLanding), nameof(HelicopterLanding.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool OnFixedUpdatePrefix(HelicopterLanding __instance, out bool __state)
        {
            __state = false;
            if (!AirOpsPlugin.IsActive || __instance == null || RefHelicopter == null || RefHasLanded == null ||
                RefCurrentPosition == null || RefEndPosition == null)
            {
                return true;
            }

            CableSlot slot = FindSlot(__instance);
            FlightDeckTask task = __instance._flightDeckTask;
            FlightDeck deck = task?._flightDeck;
            Helicopter helo = RefHelicopter(__instance);
            Transform deckTransform = deck?._baseObject != null ? deck._baseObject.transform : null;

            // Immediate safe detach on abort, exit, destroy, or CarrierMishaps wave-off/reparent.
            if (__instance._isFinished || task == null || task._isCancelled ||
                helo == null || helo.IsDestroyed || deckTransform == null ||
                helo.transform.parent != deckTransform)
            {
                if (slot != null)
                    ReleaseSlot(slot);
                if (helo != null)
                    _amberHoverStartTimes.Remove(helo.GetInstanceID());
                return true;
            }

            bool hasLanded = RefHasLanded(__instance);
            __state = hasLanded;

            if (hasLanded)
            {
                if (slot != null)
                    ReleaseSlot(slot);
                _amberHoverStartTimes.Remove(helo.GetInstanceID());
                return true;
            }

            // Case A: Active RAST/Beartrap/ASIST haul-down cable winching.
            if (slot != null)
            {
                if (!AirOpsPlugin.EnableRastHaulDownAnimation)
                {
                    ReleaseSlot(slot);
                    return true;
                }

                if (slot.Line != null)
                {
                    slot.Line.SetPosition(0, slot.RecoveryLocalPos);
                    slot.Line.SetPosition(1, GetHeloBellyLocalPos(helo));
                }

                // Stabilize lateral centering early onto trap centerline and smoothly match deck pitch/roll.
                float dt = GameTime.fixedDeltaTime;
                if (dt > 0f && float.IsFinite(dt))
                {
                    ref Vector3 curPos = ref RefCurrentPosition(__instance);
                    Vector3 endPos = RefEndPosition(__instance);
                    float centerStep = Math.Min(1f, LateralCenterGain * dt);
                    curPos.x += (endPos.x - curPos.x) * centerStep;
                    curPos.z += (endPos.z - curPos.z) * centerStep;

                    Vector3 localAngles = helo.transform.localEulerAngles;
                    localAngles.x = Mathf.MoveTowardsAngle(localAngles.x, 0f, PitchRollMatchDegPerSec * dt);
                    localAngles.z = Mathf.MoveTowardsAngle(localAngles.z, 0f, PitchRollMatchDegPerSec * dt);
                    helo.transform.localEulerAngles = localAngles;
                }

                return true;
            }

            // Case B: Unassisted helicopter in Amber marginal seas waits for a quiescent deck-motion window.
            if (AirOpsPlugin.EnableDeckPhysicsGates && AirOpsPlugin.EnableSeaStateAndRastLimits &&
                deck._baseObject != null && !(deck._baseObject is LandUnit))
            {
                AirOpsDeckGateService.ReadEnvironment(out int seaState, out _, out _, out _);
                AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
                AirOpsRastSystemKind shipRast = AirOpsDeckGateService.GetShipRastSystem(deck, out _);
                bool rastOk = AirOpsDeckGateService.IsHeloRastCompatible(
                    deck, helo._obp?._objectIniName, helo._hp?._assistedLandingSeaStates, out _);
                int iniMax = helo._hp != null
                    ? Math.Min(deck._maxLandingSeaState, helo._hp._maxLandingSeaState)
                    : deck._maxLandingSeaState;
                CrewSkillTier crewTier = CrewAdapter.GetSkillTier(deck._baseObject);

                AirOpsSeaStateResult ssRes = AirOpsSeaStateAndRastMath.EvaluateSeaState(
                    profile.DeckKind, profile.DisplacementTons, isHelicopter: true, seaState,
                    iniMax, deck._recoveryAssistMaxLandingSeaState, shipRast, rastOk, crewTier);

                if (ssRes.Tier == AirOpsSeaStateTier.Amber && !rastOk)
                {
                    Vector3 curPos = RefCurrentPosition(__instance);
                    Vector3 endPos = RefEndPosition(__instance);
                    float heightAboveDeck = curPos.y - endPos.y;
                    if (heightAboveDeck >= AmberHoverMinHeightUnity && heightAboveDeck <= AmberHoverMaxHeightUnity)
                    {
                        int heloId = helo.GetInstanceID();
                        double now = GameTime.missionElapsedTime;
                        if (!_amberHoverStartTimes.TryGetValue(heloId, out double startTime) || now < startTime)
                        {
                            startTime = now;
                            _amberHoverStartTimes[heloId] = startTime;
                        }

                        float elapsedWait = (float)(now - startTime);
                        float shipPitch = Utils.WrapAngle(deckTransform.localEulerAngles.x);
                        float shipRoll = Utils.WrapAngle(deckTransform.localEulerAngles.z);
                        if (!AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(
                                shipPitch, shipRoll, elapsedWait, AmberMaxLullWaitSec, crewTier))
                        {
                            // Hold station directly above trap spot while waiting for quiescent lull window.
                            float dt = GameTime.fixedDeltaTime;
                            if (dt > 0f && float.IsFinite(dt))
                            {
                                ref Vector3 posRef = ref RefCurrentPosition(__instance);
                                float step = Math.Min(1f, 2.0f * dt);
                                posRef.x += (endPos.x - posRef.x) * step;
                                posRef.z += (endPos.z - posRef.z) * step;
                                helo.transform.localPosition = posRef;

                                Vector3 hoverAngles = helo.transform.localEulerAngles;
                                hoverAngles.x = Mathf.MoveTowardsAngle(hoverAngles.x, 0f, 8f * dt);
                                hoverAngles.z = Mathf.MoveTowardsAngle(hoverAngles.z, 0f, 8f * dt);
                                helo.transform.localEulerAngles = hoverAngles;
                            }
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        [HarmonyPatch(typeof(HelicopterLanding), nameof(HelicopterLanding.onFixedUpdate))]
        [HarmonyPostfix]
        private static void OnFixedUpdatePostfix(HelicopterLanding __instance, bool __state)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefHasLanded == null || RefHelicopter == null)
                return;

            bool nowHasLanded = RefHasLanded(__instance);
            CableSlot slot = FindSlot(__instance);
            Helicopter helo = RefHelicopter(__instance);
            if (!__state && nowHasLanded)
            {
                if (helo != null)
                    _amberHoverStartTimes.Remove(helo.GetInstanceID());

                if (slot != null)
                {
                    // Clean deck-matched clamp snap on touchdown; centerline hold for hangar traverse.
                    FlightDeckTask task = __instance._flightDeckTask;
                    if (helo != null && !helo.IsDestroyed && task?._recoveryPoint != null)
                    {
                        helo.setTaxiPositionAndRotation(task._recoveryPoint._position, task._recoveryPoint._rotation);
                        Vector3 localAngles = helo.transform.localEulerAngles;
                        localAngles.x = 0f;
                        localAngles.z = 0f;
                        helo.transform.localEulerAngles = localAngles;
                    }
                    ReleaseSlot(slot);
                }
            }
            else if (!nowHasLanded && slot != null && slot.Line != null && helo != null && !helo.IsDestroyed)
            {
                // Refresh upper endpoint post-step so cable stays locked to belly with zero 1-tick lag.
                slot.Line.SetPosition(1, GetHeloBellyLocalPos(helo));
            }
        }

        [HarmonyPatch(typeof(HelicopterLanding), nameof(HelicopterLanding.onExit))]
        [HarmonyPostfix]
        private static void OnExitPostfix(HelicopterLanding __instance)
        {
            if (__instance == null)
                return;

            ReleaseByOwner(__instance);
            if (RefHelicopter != null)
            {
                Helicopter helo = RefHelicopter(__instance);
                if (helo != null)
                    _amberHoverStartTimes.Remove(helo.GetInstanceID());
            }
        }
    }
}
