#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using SPEAR.AirOps.Patches;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps
{
    internal sealed class AllocatedWingPlan
    {
        public ObjectBase PrimaryBase;
        public AirOpsPackageElementKind ElementKind;
        public AirStrike.Type StrikeType;
        public bool HasDualEwArmCapability;
        public bool RequiresTanker;
        public float PlannedStandoffNm;
        public float PlannedCruiseKt;
        public float PlannedSpotSec;
        public readonly List<AirOpsPreAssignedLaunch> Launches = new List<AirOpsPreAssignedLaunch>(4);
    }

    internal sealed class PackageAllocationResult
    {
        public bool Success;
        public bool NeedsTanker;
        public int AllocatedEwCount;
        public int AllocatedSeadCount;
        public float DualHattedSeadCredit;
        public int AllocatedStrikerCount;
        public int AllocatedEscortCount;
        public float SwingEscortCreditUsed;
        public string FailureReason = string.Empty;
        public readonly List<AllocatedWingPlan> MainWings = new List<AllocatedWingPlan>(4);
        public readonly List<AllocatedWingPlan> JamWings = new List<AllocatedWingPlan>(2);
        public readonly List<AllocatedWingPlan> SeadWings = new List<AllocatedWingPlan>(2);
        public readonly List<AirOpsPreAssignedLaunch> EscortLaunches = new List<AirOpsPreAssignedLaunch>(4);

        public void Clear()
        {
            Success = false;
            NeedsTanker = false;
            AllocatedEwCount = 0;
            AllocatedSeadCount = 0;
            DualHattedSeadCredit = 0f;
            AllocatedStrikerCount = 0;
            AllocatedEscortCount = 0;
            SwingEscortCreditUsed = 0f;
            FailureReason = string.Empty;
            MainWings.Clear();
            JamWings.Clear();
            SeadWings.Clear();
            EscortLaunches.Clear();
        }
    }

    /// <summary>
    /// Fresh per-pass, zero-permanent-lock capability-driven package allocator (Option A).
    /// Builds a scratch snapshot of every operational base's shared _currentAmmo,
    /// _accountableAmmunition, DeckParking, VTOL launch support, and per-Squadron counts;
    /// reserves the 50 nmi umbrella CAP + Alert-5 airframes AND missiles first; then runs
    /// opportunity-cost scoring and atomic dry-run across Tanker, EW+SEAD (dual-hatted ARM
    /// weighted), MainStrike (heterogeneous sibling wings), and Escort (swing-role BVR <= 50%).
    /// </summary>
    internal static class AirOpsPackageAllocator
    {
        private sealed class DeckInventoryScratch
        {
            public ObjectBase Base;
            public FlightDeck Deck;
            public float DistNm;
            public float CurrentAmmoPoints;
            public readonly Dictionary<string, int> AccountableAmmo =
                new Dictionary<string, int>(16, StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<Squadron, int> SquadronRemaining =
                new Dictionary<Squadron, int>(8);
            public readonly Dictionary<VehicleTypeOnBoard, int> VtobRemaining =
                new Dictionary<VehicleTypeOnBoard, int>(8);
            public bool IsAmphibiousWithoutStandoff;
            public bool CanLaunchFixedWing;
            public int CapProvidersRemaining;
            public int StrikeProvidersRemaining;
            public int SeadProvidersRemaining;
            public int EwProvidersRemaining;
            public int TankerProvidersRemaining;
            public bool HasDeckParking;

            public void Clear()
            {
                Base = null;
                Deck = null;
                DistNm = 0f;
                CurrentAmmoPoints = 0f;
                AccountableAmmo.Clear();
                SquadronRemaining.Clear();
                VtobRemaining.Clear();
                IsAmphibiousWithoutStandoff = false;
                CanLaunchFixedWing = false;
                CapProvidersRemaining = 0;
                StrikeProvidersRemaining = 0;
                SeadProvidersRemaining = 0;
                EwProvidersRemaining = 0;
                TankerProvidersRemaining = 0;
                HasDeckParking = false;
            }
        }

        private struct CandidateSlot
        {
            public int BaseScratchIndex;
            public VehicleTypeOnBoard Vtob;
            public Squadron Squadron;
            public Loadout Loadout;
            public LoadoutReachProfile Profile;
            public AirOpsReachResult Reach;
            public AirWingRoleFlags RoleFlags;
            public float CruiseKt;
            public float SpotSec;
            public bool IsDedicatedTanker;
            public bool IsDedicatedFighter;
            public bool IsBuddyTanker;
            public bool IsDualEwArm;
            public float DualHattedSeadCredit;
            public float SwingEscortCredit;
        }

        private static readonly List<DeckInventoryScratch> _deckPool = new List<DeckInventoryScratch>(8);
        private static readonly List<DeckInventoryScratch> _activeDecks = new List<DeckInventoryScratch>(8);
        private static readonly List<CandidateSlot> _candidates = new List<CandidateSlot>(128);
        private static readonly List<int> _chosenScratchIndices = new List<int>(32);

        private static readonly int[] _capAvailBuf = new int[16];
        private static readonly int[] _capCostBuf = new int[16];
        private static readonly string[] _capKeyBuf = new string[16];

        internal static void Reset()
        {
            for (int i = 0; i < _deckPool.Count; i++)
                _deckPool[i].Clear();
            _activeDecks.Clear();
            _candidates.Clear();
            _chosenScratchIndices.Clear();
        }

        private static DeckInventoryScratch RentDeckScratch(int index)
        {
            while (_deckPool.Count <= index)
                _deckPool.Add(new DeckInventoryScratch());
            DeckInventoryScratch s = _deckPool[index];
            s.Clear();
            return s;
        }

        /// <summary>
        /// Checks whether a returning/cooling aircraft's deck has enough unreserved post-CAP
        /// ammo to rearm at least one domain-compatible strike loadout.
        /// </summary>
        internal static bool CanDeckRearmAnyStrikeLoadout(
            ObjectBase airbase,
            FlightDeck deck,
            VehicleTypeOnBoard vtob,
            AirOpsTargetDomain domain,
            bool isDark)
        {
            if (airbase == null || deck == null || vtob?.Loadouts == null)
                return false;

            float unreservedPts = deck._currentAmmo;
            bool hasCapReserve = false;
            if (CapAndAlertPatch.TrySelectBestCapLoadoutForReservation(deck, isDark, out _, out Loadout capLd) &&
                capLd != null)
            {
                int capCount = CapAndAlertPatch.GetEffectiveLocalAlert5Quota(airbase, 6, 4);
                if (capCount > 0)
                {
                    hasCapReserve = true;
                    unreservedPts = Math.Max(0f, unreservedPts - capLd._ammoPoints * capCount);
                }
            }

            for (int l = 0; l < vtob.Loadouts.Count; l++)
            {
                Loadout ld = vtob.Loadouts[l];
                if (ld == null)
                    continue;

                if (ld._ammoPoints > 0f && unreservedPts + 1e-4f < ld._ammoPoints)
                    continue;

                bool acctOk = true;
                if (ld._accountableAmmunition != null && deck._accountableAmmunition != null)
                {
                    foreach (KeyValuePair<string, int> kv in ld._accountableAmmunition)
                    {
                        if (kv.Value <= 0)
                            continue;
                        if (!deck._accountableAmmunition.TryGetValue(kv.Key, out int avail))
                        {
                            acctOk = false;
                            break;
                        }
                        int reserved = 0;
                        if (hasCapReserve && capLd?._accountableAmmunition != null &&
                            capLd._accountableAmmunition.TryGetValue(kv.Key, out int capCost))
                        {
                            reserved = capCost * CapAndAlertPatch.GetEffectiveLocalAlert5Quota(airbase, 6, 4);
                        }
                        if (avail - reserved < kv.Value)
                        {
                            acctOk = false;
                            break;
                        }
                    }
                }
                if (!acctOk)
                    continue;

                if (!AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(
                    airbase, vtob, ld, allowHelicopter: false, isDark, targetTerrainAltM: 0f, out LoadoutReachProfile prof))
                {
                    continue;
                }
                if (!prof.IsDeckLaunchSupported || !prof.IsWeatherFeasible)
                    continue;

                bool domainMatch = domain == AirOpsTargetDomain.Naval
                    ? (prof.AntiShipMissileCount > 0 || prof.HasBombs || prof.HasCluster || prof.HasSragm)
                    : (prof.LandAttackMissileCount > 0 || prof.HasBombs || prof.HasCluster || prof.HasRockets || prof.HasSragm || prof.HasAgm);
                if (domainMatch)
                    return true;
            }
            return false;
        }

        internal static bool TryAllocatePackage(
            Taskforce tf,
            List<ObjectBase> operationalBases,
            Vector3 targetPos,
            AirOpsTargetDomain domain,
            AirOpsSamThreatTier samTier,
            float maxSamRangeNm,
            AirOpsStrikeKind strikeKind,
            int desiredStrikerCount,
            int desiredEwCount,
            float desiredSeadWeight,
            float desiredEscortCredit,
            bool isDark,
            float timingsMult,
            PackageAllocationResult result)
        {
            result.Clear();
            if (tf == null || operationalBases == null || operationalBases.Count == 0)
            {
                result.FailureReason = "No operational bases";
                return false;
            }

            BuildSnapshotAndReserveDefense(tf, operationalBases, targetPos, domain, samTier, maxSamRangeNm, isDark, timingsMult);
            if (_candidates.Count == 0)
            {
                result.FailureReason = "No feasible capability candidates after defense reserve";
                return false;
            }

            // First try with full requested support; if dry-run fails, trim optional support safely.
            int ewReq = Math.Max(0, desiredEwCount);
            float seadReq = Math.Max(0f, desiredSeadWeight);
            float escortReq = Math.Max(0f, desiredEscortCredit);

            if (RunDryRunPass(strikeKind, desiredStrikerCount, ewReq, seadReq, escortReq, samTier, maxSamRangeNm, domain, result))
                return true;

            // Safe support trim retry (4 -> 2 SEAD on Medium, 2 -> 1 EW if still viable).
            int trimmedEw = ewReq >= 2 ? ewReq - 1 : ewReq;
            float trimmedSead = (samTier == AirOpsSamThreatTier.MediumAreaSam && seadReq > 2f) ? 2f : seadReq;
            if (trimmedEw != ewReq || Math.Abs(trimmedSead - seadReq) > 0.01f)
            {
                BuildSnapshotAndReserveDefense(tf, operationalBases, targetPos, domain, samTier, maxSamRangeNm, isDark, timingsMult);
                if (RunDryRunPass(strikeKind, desiredStrikerCount, trimmedEw, trimmedSead, escortReq, samTier, maxSamRangeNm, domain, result))
                    return true;
            }

            if (string.IsNullOrEmpty(result.FailureReason))
                result.FailureReason = "Atomic dry-run shortfall (ammo, squadron, VTOL, or support)";
            return false;
        }

        private static void BuildSnapshotAndReserveDefense(
            Taskforce tf,
            List<ObjectBase> operationalBases,
            Vector3 targetPos,
            AirOpsTargetDomain domain,
            AirOpsSamThreatTier samTier,
            float maxSamRangeNm,
            bool isDark,
            float timingsMult)
        {
            _activeDecks.Clear();
            _candidates.Clear();

            float safeEwOrbitNm = Math.Max(50f, maxSamRangeNm + 15f);

            for (int b = 0; b < operationalBases.Count; b++)
            {
                ObjectBase ab = operationalBases[b];
                FlightDeck deck = ab?._obp?._flightDeck;
                if (ab == null || ab.IsDestroyed || deck?._vehiclesOnBoard == null)
                    continue;

                DeckInventoryScratch ds = RentDeckScratch(_activeDecks.Count);
                ds.Base = ab;
                ds.Deck = deck;
                ds.DistNm = Vector3.Distance(ab.transform.position, targetPos) * AirOpsReachMath.NmiPerUnity;
                ds.CurrentAmmoPoints = Math.Max(0f, deck._currentAmmo);
                AirOpsDeckGateSnapshot gateSnap = AirOpsDeckGateService.Evaluate(deck);
                ds.CanLaunchFixedWing = gateSnap.CanLaunchFixedWing;
                ds.HasDeckParking = deck.DeckParking != null;

                if (deck._accountableAmmunition != null)
                {
                    foreach (KeyValuePair<string, int> kv in deck._accountableAmmunition)
                        ds.AccountableAmmo[kv.Key] = Math.Max(0, kv.Value);
                }

                // Sea Power tags LHA/VSTOL decks (usn_lha_tarawa, rn_cvs_invincible, rn_cv_centaur) as Role=Landing,CVS.
                bool isAmphib = ab.HasRole(ObjectBaseParameters.UnitRoles.Landing) &&
                                !ab.HasRole(ObjectBaseParameters.UnitRoles.Carrier) &&
                                !ab.HasRole(ObjectBaseParameters.UnitRoles.CVL);
                bool hasStandoff = false;

                int localTotalFighters = 0;
                int localDeckFighters = 0;

                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                        vtob._type == VehicleType.Helicopter || vtob.Numbers < 1)
                    {
                        continue;
                    }

                    ds.VtobRemaining[vtob] = vtob.Numbers;
                    if (vtob.Squadrons != null)
                    {
                        for (int s = 0; s < vtob.Squadrons.Count; s++)
                        {
                            Squadron sq = vtob.Squadrons[s];
                            if (sq != null && sq.Numbers > 0)
                                ds.SquadronRemaining[sq] = sq.Numbers;
                        }
                    }

                    if (vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Fighter))
                    {
                        localDeckFighters += vtob.Numbers;
                        localTotalFighters += vtob.Numbers;
                    }

                    if (isAmphib && !hasStandoff && vtob.Loadouts != null)
                    {
                        for (int l = 0; l < vtob.Loadouts.Count; l++)
                        {
                            Loadout ld = vtob.Loadouts[l];
                            if (ld == null || ld.Available.Value < 1)
                                continue;
                            if (AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(
                                ab, vtob, ld, allowHelicopter: false, isDark, 0f, out LoadoutReachProfile p) &&
                                p.IsAmphibiousCapableStandoff)
                            {
                                hasStandoff = true;
                                break;
                            }
                        }
                    }
                }

                ds.IsAmphibiousWithoutStandoff = isAmphib && !hasStandoff;

                // Defense-first reservation: deduct shared 50 nmi umbrella CAP + Alert-5
                // airframes AND missiles BEFORE allocating any strike/support element.
                if (ab.Formation?.Stations != null)
                {
                    for (int st = 0; st < ab.Formation.Stations.Count; st++)
                    {
                        Station station = ab.Formation.Stations[st];
                        if (station?.UnitObject != null && !station.UnitObject.IsDestroyed &&
                            (station.Role == StationRole.CAP || station.Role == StationRole.Intercept))
                        {
                            localTotalFighters++;
                        }
                    }
                }

                int reserveCount = CapAndAlertPatch.GetEffectiveLocalAlert5Quota(ab, localTotalFighters, localDeckFighters);
                if (reserveCount > 0 &&
                    CapAndAlertPatch.TrySelectBestCapLoadoutForReservation(deck, isDark, out VehicleTypeOnBoard capVtob, out Loadout capLd) &&
                    capVtob != null && capLd != null)
                {
                    int actualReserved = Math.Min(reserveCount, GetRemainingVtob(ds, capVtob));
                    if (actualReserved > 0)
                    {
                        int acctLen = BuildAmmoBuffers(ds, capLd);
                        while (actualReserved > 0 &&
                               !AirWingAllocatorMath.CanDeductAmmo(ds.CurrentAmmoPoints, capLd._ammoPoints, actualReserved, _capAvailBuf, _capCostBuf))
                        {
                            actualReserved--;
                        }
                        if (actualReserved > 0)
                        {
                            DeductAmmoIntoScratch(ds, capLd, actualReserved, acctLen);
                            DecrementVtob(ds, capVtob, actualReserved);
                        }
                    }
                }

                int baseIdx = _activeDecks.Count;
                _activeDecks.Add(ds);

                // Skip non-standoff LHA/LHD against Medium/Heavy area-SAM clusters per-base so
                // an accompanying CVN inside the same taskforce is never blocked.
                if (ds.IsAmphibiousWithoutStandoff &&
                    !AirWingAllocatorMath.IsAmphibiousTargetAllowed(
                        true, domain == AirOpsTargetDomain.Land, samTier, ds.DistNm,
                        AirWingAllocatorMath.AmphibiousArgSelfDefenseCapNm,
                        ds.DistNm <= AirWingAllocatorMath.AmphibiousArgSelfDefenseCapNm))
                {
                    continue;
                }

                string nation = ab._obp?._nation ?? string.Empty;
                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                        vtob._type == VehicleType.Helicopter || vtob.Loadouts == null || vtob.Squadrons == null)
                    {
                        continue;
                    }
                    if (GetRemainingVtob(ds, vtob) < 1)
                        continue;

                    bool hasFighterRole = vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Fighter);
                    bool isDedicatedTanker = vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Tanker);

                    for (int l = 0; l < vtob.Loadouts.Count; l++)
                    {
                        Loadout ld = vtob.Loadouts[l];
                        if (ld == null || ld.Available.Value < 1)
                            continue;
                        if (!AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(
                            ab, vtob, ld, allowHelicopter: false, isDark, targetTerrainAltM: 0f, out LoadoutReachProfile prof))
                        {
                            continue;
                        }
                        if (!prof.IsDeckLaunchSupported || !prof.IsWeatherFeasible)
                            continue;
                        if (AirOpsPlugin.EnableDeckPhysicsGates &&
                            !AirOpsDeckGateService.EvaluateLoadoutLaunch(deck, vtob, ld, out _, out _, out _))
                        {
                            continue;
                        }

                        bool isTankerLoadout = AerialRefuelingCapability.ForAircraft(vtob._fileName, ld.Name).CanTank;
                        bool isBuddyTanker = isTankerLoadout && !isDedicatedTanker;
                        bool canJam = prof.HasJammer;
                        bool hasArm = prof.ArmCount > 0;
                        bool isDualEwArm = canJam && hasArm;

                        AirWingRoleFlags flags = AirWingRoleFlags.None;
                        if (isTankerLoadout)
                            flags |= AirWingRoleFlags.Tanker;
                        if (canJam)
                            flags |= AirWingRoleFlags.EwJam;
                        if (hasArm)
                            flags |= AirWingRoleFlags.Sead;

                        // Buddy-tanker loadouts carry zero strike credit.
                        if (!isBuddyTanker && !isTankerLoadout)
                        {
                            if (domain == AirOpsTargetDomain.Naval)
                            {
                                if (prof.AntiShipMissileCount > 0)
                                    flags |= AirWingRoleFlags.AntiShip;
                                if (prof.HasBombs || prof.HasCluster || prof.HasSragm)
                                    flags |= AirWingRoleFlags.GroundPound;
                            }
                            else
                            {
                                if (prof.LandAttackMissileCount > 0)
                                    flags |= AirWingRoleFlags.LandAttack;
                                if (prof.HasBombs || prof.HasCluster || prof.HasRockets || prof.HasSragm || prof.HasAgm)
                                    flags |= AirWingRoleFlags.GroundPound;
                            }
                        }

                        if (hasFighterRole && AirOpsCapAndAlertMath.IsCapEligibleRoleAndLoadout(true, ld.Name, allowMultiRoleFallback: true) &&
                            ld._loadoutCapabilities.HasAAM)
                        {
                            if (!isDark || LoadoutSummary.HasNightCapableSensors(ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini, ld.Name, airTargets: true))
                            {
                                flags |= AirWingRoleFlags.CapAlert;
                                if (ld._loadoutCapabilities._hasMRAAM || ld._loadoutCapabilities._hasLRAAM ||
                                    prof.MaxAamRangeNm >= AirWingAllocatorMath.BvrEscortMinRangeNm)
                                {
                                    flags |= AirWingRoleFlags.Escort;
                                }
                            }
                        }

                        if (flags == AirWingRoleFlags.None)
                            continue;

                        float standoffNm = domain == AirOpsTargetDomain.Naval
                            ? prof.MaxAntiShipMissileRangeNm
                            : prof.MaxLandAttackMissileRangeNm;
                        float wepMinAltFt = domain == AirOpsTargetDomain.Naval
                            ? prof.AntiShipMinLaunchAltFt
                            : prof.LandAttackMinLaunchAltFt;
                        float wepMaxAltFt = domain == AirOpsTargetDomain.Naval
                            ? prof.AntiShipMaxLaunchAltFt
                            : prof.LandAttackMaxLaunchAltFt;
                        float wepTypicalAltFt = domain == AirOpsTargetDomain.Naval
                            ? prof.AntiShipTypicalFiringAltFt
                            : prof.LandAttackTypicalFiringAltFt;
                        AirOpsStrikeKind evalKind = (flags & (AirWingRoleFlags.AntiShip | AirWingRoleFlags.LandAttack)) != 0
                            ? AirOpsStrikeKind.Missile
                            : ((flags & AirWingRoleFlags.Sead) != 0 ? AirOpsStrikeKind.Sead : AirOpsStrikeKind.Bomb);
                        if ((flags & AirWingRoleFlags.Sead) != 0 && standoffNm <= 0f)
                        {
                            standoffNm = prof.MaxArmRangeNm;
                            wepMinAltFt = prof.MaxArmMinLaunchAltFt;
                            wepMaxAltFt = prof.MaxArmMaxLaunchAltFt;
                            wepTypicalAltFt = prof.MaxArmTypicalFiringAltFt;
                        }

                        float lowAltLegNm = AirOpsFuelAndReachHelper.EstimateMissionLowAltLegNm(
                            evalKind, standoffNm, wepMinAltFt, wepMaxAltFt, wepTypicalAltFt, ds.DistNm, maxSamRangeNm);
                        float effRadiusNm = AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(
                            prof.OrganicCombatRadiusNm, ds.DistNm, lowAltLegNm);
                        float effBurnPerNm = AirOpsReachMath.ComputeProfileAdjustedFuelBurnKgPerNm(
                            prof.CruiseFuelKgPerNm, ds.DistNm, lowAltLegNm);

                        bool airborneTanker = false;
                        bool embarkedTanker = false;
                        float offloadKg = 0f;
                        float usableNm = AirOpsReachMath.ComputeUsableCombatRadiusNm(effRadiusNm);
                        if (prof.CanReceiveRefuel && ds.DistNm > usableNm + standoffNm)
                        {
                            AirOpsFuelAndReachHelper.FindCompatibleTankerSupport(
                                tf, prof.ReceiverEquipment,
                                out airborneTanker, out embarkedTanker, out offloadKg,
                                out _, out _, out _, out _);
                        }

                        float effOneWayNm = prof.OrganicCombatRadiusNm > 0f
                            ? prof.OneWayOrganicReachNm * (effRadiusNm / prof.OrganicCombatRadiusNm)
                            : prof.OneWayOrganicReachNm;

                        AirOpsReachResult reach = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
                            ds.DistNm, effRadiusNm, standoffNm,
                            prof.CanReceiveRefuel, airborneTanker, embarkedTanker, offloadKg,
                            effBurnPerNm, packageCount: 2, oneWayOrganicReachNm: effOneWayNm));

                        float dualSeadCredit = isDualEwArm
                            ? AirWingAllocatorMath.ComputeDualHattedSeadCredit(
                                true, prof.ArmCount, prof.MaxArmRangeNm, samTier, maxSamRangeNm, safeEwOrbitNm)
                            : 0f;
                        bool isDedicatedFighter = hasFighterRole && !ld._loadoutCapabilities.CanStrike;
                        float swingEscort = AirWingAllocatorMath.ComputeSwingRoleEscortCredit(
                            prof.MaxAamRangeNm, isDedicatedFighter, isBuddyTanker);

                        if ((flags & AirWingRoleFlags.CapAlert) != 0) ds.CapProvidersRemaining++;
                        if ((flags & (AirWingRoleFlags.AntiShip | AirWingRoleFlags.LandAttack | AirWingRoleFlags.GroundPound)) != 0) ds.StrikeProvidersRemaining++;
                        if ((flags & AirWingRoleFlags.Sead) != 0) ds.SeadProvidersRemaining++;
                        if ((flags & AirWingRoleFlags.EwJam) != 0) ds.EwProvidersRemaining++;
                        if ((flags & AirWingRoleFlags.Tanker) != 0) ds.TankerProvidersRemaining++;

                        float cruiseKt = AirOpsAtoCoordinator.EstimateCruiseSpeedKtPublic(vtob, ld, nation, deck);
                        float spotSec = AirOpsAtoCoordinator.EstimateDeckSpotAndAssembleSecPublic(deck, vtob, ld, timingsMult);

                        for (int s = 0; s < vtob.Squadrons.Count; s++)
                        {
                            Squadron sq = vtob.Squadrons[s];
                            if (sq == null || GetRemainingSquadron(ds, sq) < 1)
                                continue;

                            if (ds.HasDeckParking &&
                                deck.DeckParking.AvailableCount(vtob, sq, ld.Name, authored: false) < 1)
                            {
                                continue;
                            }

                            _candidates.Add(new CandidateSlot
                            {
                                BaseScratchIndex = baseIdx,
                                Vtob = vtob,
                                Squadron = sq,
                                Loadout = ld,
                                Profile = prof,
                                Reach = reach,
                                RoleFlags = flags,
                                CruiseKt = cruiseKt,
                                SpotSec = spotSec,
                                IsDedicatedTanker = isDedicatedTanker,
                                IsDedicatedFighter = isDedicatedFighter,
                                IsBuddyTanker = isBuddyTanker,
                                IsDualEwArm = isDualEwArm,
                                DualHattedSeadCredit = dualSeadCredit,
                                SwingEscortCredit = swingEscort
                            });
                        }
                    }
                }
            }
        }

        private static bool RunDryRunPass(
            AirOpsStrikeKind strikeKind,
            int desiredStrikerCount,
            int desiredEwCount,
            float desiredSeadWeight,
            float desiredEscortCredit,
            AirOpsSamThreatTier samTier,
            float maxSamRangeNm,
            AirOpsTargetDomain domain,
            PackageAllocationResult result)
        {
            result.Clear();
            _chosenScratchIndices.Clear();

            // 1. EW (Jam) — prioritize dedicated EW first, or dual-hatted EW+ARM when available.
            int ewAllocated = 0;
            float seadWeightRemaining = desiredSeadWeight;
            while (ewAllocated < desiredEwCount)
            {
                int bestIdx = PickBestCandidate(
                    AirWingRoleFlags.EwJam, needEw: desiredEwCount - ewAllocated,
                    needSead: seadWeightRemaining, needStrike: desiredStrikerCount, needEscort: desiredEscortCredit,
                    preferStandoff: true, samTier, maxSamRangeNm);
                if (bestIdx < 0)
                    break;

                CandidateSlot slot = _candidates[bestIdx];
                if (!TryCommitOne(in slot))
                    break;

                ewAllocated++;
                result.AllocatedEwCount++;
                if (slot.Reach.RequiresTanker)
                    result.NeedsTanker = true;

                if (slot.IsDualEwArm && slot.DualHattedSeadCredit > 0f)
                {
                    result.DualHattedSeadCredit += slot.DualHattedSeadCredit;
                    seadWeightRemaining = Math.Max(0f, seadWeightRemaining - slot.DualHattedSeadCredit);
                }

                AddToWingGroup(result.JamWings, in slot, AirOpsPackageElementKind.Jam, AirStrike.Type.Jam, maxSamRangeNm, slot.IsDualEwArm);
            }

            if (desiredEwCount > 0 && ewAllocated < 1)
            {
                result.FailureReason = "Insufficient EW/Jam aircraft or ammo";
                return false;
            }

            // 2. SEAD — allocate remaining required SEAD weight from ARM-capable loadouts.
            while (seadWeightRemaining > 0.01f)
            {
                int bestIdx = PickBestCandidate(
                    AirWingRoleFlags.Sead, needEw: 0,
                    needSead: seadWeightRemaining, needStrike: desiredStrikerCount, needEscort: desiredEscortCredit,
                    preferStandoff: true, samTier, maxSamRangeNm);
                if (bestIdx < 0)
                    break;

                CandidateSlot slot = _candidates[bestIdx];
                if (!TryCommitOne(in slot))
                    break;

                float credit = 1.0f;
                seadWeightRemaining = Math.Max(0f, seadWeightRemaining - credit);
                result.AllocatedSeadCount++;
                if (slot.Reach.RequiresTanker)
                    result.NeedsTanker = true;

                AddToWingGroup(result.SeadWings, in slot, AirOpsPackageElementKind.Sead, AirStrike.Type.SEAD, slot.Profile.MaxArmRangeNm, false);
            }

            if (desiredSeadWeight >= 1f && (result.AllocatedSeadCount + result.DualHattedSeadCredit) < 0.99f &&
                strikeKind != AirOpsStrikeKind.Sead && samTier >= AirOpsSamThreatTier.HeavyAreaSam)
            {
                result.FailureReason = "Insufficient SEAD suppression weight vs HeavyAreaSam";
                return false;
            }

            // 3. MainStrike — group heterogeneous (base, vtob, loadout) into linked sibling wings.
            AirWingRoleFlags primaryStrikeFlag = strikeKind switch
            {
                AirOpsStrikeKind.Sead => AirWingRoleFlags.Sead,
                AirOpsStrikeKind.Missile => domain == AirOpsTargetDomain.Naval ? AirWingRoleFlags.AntiShip : AirWingRoleFlags.LandAttack,
                _ => AirWingRoleFlags.GroundPound
            };
            AirStrike.Type mainStrikeType = strikeKind switch
            {
                AirOpsStrikeKind.Sead => AirStrike.Type.SEAD,
                AirOpsStrikeKind.Missile => AirStrike.Type.Missile,
                _ => AirStrike.Type.Bomb
            };

            float rawSwingEscortCredit = 0f;
            int minViableStrikers = desiredStrikerCount >= 2 ? 2 : 1;
            int targetStrikers = Math.Max(minViableStrikers, desiredStrikerCount);

            while (result.AllocatedStrikerCount < targetStrikers)
            {
                int bestIdx = PickBestCandidate(
                    primaryStrikeFlag, needEw: 0,
                    needSead: 0f, needStrike: targetStrikers - result.AllocatedStrikerCount, needEscort: desiredEscortCredit,
                    preferStandoff: strikeKind == AirOpsStrikeKind.Missile, samTier, maxSamRangeNm);
                if (bestIdx < 0)
                    break;

                CandidateSlot slot = _candidates[bestIdx];
                if (!TryCommitOne(in slot))
                    break;

                result.AllocatedStrikerCount++;
                if (slot.Reach.RequiresTanker)
                    result.NeedsTanker = true;

                if (!slot.IsDedicatedFighter && slot.SwingEscortCredit > 0f)
                    rawSwingEscortCredit += slot.SwingEscortCredit;

                float wepRangeNm = strikeKind == AirOpsStrikeKind.Sead
                    ? slot.Profile.MaxArmRangeNm
                    : (domain == AirOpsTargetDomain.Naval ? slot.Profile.MaxAntiShipMissileRangeNm : slot.Profile.MaxLandAttackMissileRangeNm);
                AddToWingGroup(result.MainWings, in slot, AirOpsPackageElementKind.MainStrike, mainStrikeType, wepRangeNm, false);
            }

            if (result.AllocatedStrikerCount < minViableStrikers)
            {
                result.FailureReason = $"Insufficient viable strikers ({result.AllocatedStrikerCount}/{minViableStrikers})";
                return false;
            }

            // 4. Escort — dedicated BVR fighters first, then swing-role BVR self-escort capped at 50%.
            float dedicatedEscortCredit = 0f;
            while (dedicatedEscortCredit < desiredEscortCredit)
            {
                int bestIdx = PickBestCandidate(
                    AirWingRoleFlags.Escort, needEw: 0, needSead: 0f, needStrike: 0,
                    needEscort: desiredEscortCredit - dedicatedEscortCredit, preferStandoff: true, samTier, maxSamRangeNm);
                if (bestIdx < 0)
                    break;

                CandidateSlot slot = _candidates[bestIdx];
                if (!TryCommitOne(in slot))
                    break;

                dedicatedEscortCredit += 1.0f;
                result.AllocatedEscortCount++;
                if (slot.Reach.RequiresTanker)
                    result.NeedsTanker = true;

                DeckInventoryScratch ds = _activeDecks[slot.BaseScratchIndex];
                AppendPreAssignedLaunch(result.EscortLaunches, ds.Base.UniqueID, slot.Vtob._fileName, slot.Squadron._name, slot.Loadout.Name, isEscort: true);
            }

            result.SwingEscortCreditUsed = AirWingAllocatorMath.ComputeCappedSwingEscortCredit(
                desiredEscortCredit, dedicatedEscortCredit, rawSwingEscortCredit);

            result.Success = true;
            return true;
        }

        private static int PickBestCandidate(
            AirWingRoleFlags requiredFlag,
            int needEw,
            float needSead,
            int needStrike,
            float needEscort,
            bool preferStandoff,
            AirOpsSamThreatTier samTier,
            float maxSamRangeNm)
        {
            int bestIdx = -1;
            float bestScore = float.NegativeInfinity;

            for (int i = 0; i < _candidates.Count; i++)
            {
                CandidateSlot slot = _candidates[i];
                if ((slot.RoleFlags & requiredFlag) == 0 || !slot.Reach.IsReachable)
                    continue;
                // Never allocate severely outranged ARMs (e.g., 21.5 nm AGM-45 vs 50 nm SA-N-6) as SEAD:
                // SeadAndEscortPatch holds them outside WEZ where they cannot fire.
                if (requiredFlag == AirWingRoleFlags.Sead && maxSamRangeNm > 0f &&
                    slot.Profile.MaxArmRangeNm < maxSamRangeNm * AirOpsStrikePlanMath.MinArmStandoffRatioForHeavySam)
                {
                    continue;
                }
                if (!CanCommitOne(in slot))
                    continue;

                DeckInventoryScratch ds = _activeDecks[slot.BaseScratchIndex];

                // Compute base role fit (zero hardcoded airframe names).
                float fit = 100f;
                if (!slot.Reach.RequiresTanker)
                    fit += 15f;
                if (preferStandoff)
                    fit += Math.Min(60f, Math.Max(slot.Profile.MaxAntiShipMissileRangeNm, Math.Max(slot.Profile.MaxLandAttackMissileRangeNm, slot.Profile.MaxArmRangeNm)) * 0.4f);
                // Against area-SAM threats, maximize AShM / standoff / ARM salvo density per aircraft
                // (e.g., 4x Harpoon AntiShipHeavy over 2x Harpoon AntiShip) so salvos saturate SAM channels.
                fit += AirWingAllocatorMath.ComputeSalvoWeightBonus(
                    requiredFlag,
                    slot.Profile.AntiShipMissileCount,
                    slot.Profile.LandAttackMissileCount,
                    slot.Profile.ArmCount,
                    samTier);
                if (requiredFlag == AirWingRoleFlags.AntiShip && slot.Profile.HasDedicatedAntiShipMissile)
                    fit += 25f; // Prefer dedicated AShMs (e.g., JSM) over dual-mode land-attack variants (e.g., JSM LAND) on naval targets.
                if (requiredFlag == AirWingRoleFlags.EwJam && !slot.IsDualEwArm)
                    fit += 20f; // Prefer dedicated EW slightly when dual-hatted ARM is scarce elsewhere.
                if (requiredFlag == AirWingRoleFlags.Escort && slot.IsDedicatedFighter)
                    fit += 25f;
                if (requiredFlag == AirWingRoleFlags.Tanker && slot.IsDedicatedTanker)
                    fit += 40f;
                fit -= Math.Min(15f, slot.SpotSec * 0.01f);

                // Opportunity-cost penalty against stealing scarce providers of other needed roles.
                float score = fit;
                if (requiredFlag != AirWingRoleFlags.CapAlert && (slot.RoleFlags & AirWingRoleFlags.CapAlert) != 0)
                    score = AirWingAllocatorMath.ComputeOpportunityCostScore(score, ds.CapProvidersRemaining, 1, ds.CapProvidersRemaining <= 1);
                if (requiredFlag != AirWingRoleFlags.EwJam && needEw > 0 && (slot.RoleFlags & AirWingRoleFlags.EwJam) != 0)
                    score = AirWingAllocatorMath.ComputeOpportunityCostScore(score, ds.EwProvidersRemaining, needEw, ds.EwProvidersRemaining <= 1);
                if (requiredFlag != AirWingRoleFlags.Sead && needSead > 0f && (slot.RoleFlags & AirWingRoleFlags.Sead) != 0)
                    score = AirWingAllocatorMath.ComputeOpportunityCostScore(score, ds.SeadProvidersRemaining, (int)Math.Ceiling(needSead), ds.SeadProvidersRemaining <= 1);
                if ((requiredFlag & (AirWingRoleFlags.AntiShip | AirWingRoleFlags.LandAttack | AirWingRoleFlags.GroundPound)) == 0 &&
                    needStrike > 0 && (slot.RoleFlags & (AirWingRoleFlags.AntiShip | AirWingRoleFlags.LandAttack | AirWingRoleFlags.GroundPound)) != 0)
                {
                    score = AirWingAllocatorMath.ComputeOpportunityCostScore(score, ds.StrikeProvidersRemaining, needStrike, ds.StrikeProvidersRemaining <= 1);
                }
                if (requiredFlag != AirWingRoleFlags.Escort && needEscort > 0f && (slot.RoleFlags & AirWingRoleFlags.Escort) != 0)
                    score = AirWingAllocatorMath.ComputeOpportunityCostScore(score, EscortFlagCount(ds), (int)Math.Ceiling(needEscort), ds.CapProvidersRemaining <= 1);

                if (bestIdx < 0 || score > bestScore)
                {
                    bestIdx = i;
                    bestScore = score;
                }
            }

            return bestIdx;
        }

        private static int EscortFlagCount(DeckInventoryScratch ds)
        {
            return ds.CapProvidersRemaining;
        }

        private static bool CanCommitOne(in CandidateSlot slot)
        {
            DeckInventoryScratch ds = _activeDecks[slot.BaseScratchIndex];
            if (GetRemainingVtob(ds, slot.Vtob) < 1 || GetRemainingSquadron(ds, slot.Squadron) < 1)
                return false;

            int acctLen = BuildAmmoBuffers(ds, slot.Loadout);
            return AirWingAllocatorMath.CanDeductAmmo(
                ds.CurrentAmmoPoints, slot.Loadout._ammoPoints, 1, _capAvailBuf, _capCostBuf);
        }

        private static bool TryCommitOne(in CandidateSlot slot)
        {
            if (!CanCommitOne(in slot))
                return false;

            DeckInventoryScratch ds = _activeDecks[slot.BaseScratchIndex];
            int acctLen = BuildAmmoBuffers(ds, slot.Loadout);
            DeductAmmoIntoScratch(ds, slot.Loadout, 1, acctLen);
            DecrementVtob(ds, slot.Vtob, 1);
            DecrementSquadron(ds, slot.Squadron, 1);
            return true;
        }

        private static int BuildAmmoBuffers(DeckInventoryScratch ds, Loadout ld)
        {
            int count = 0;
            if (ld?._accountableAmmunition == null)
                return 0;

            foreach (KeyValuePair<string, int> kv in ld._accountableAmmunition)
            {
                if (count >= _capAvailBuf.Length)
                    break;
                _capKeyBuf[count] = kv.Key;
                _capCostBuf[count] = Math.Max(0, kv.Value);
                _capAvailBuf[count] = ds.AccountableAmmo.TryGetValue(kv.Key, out int avail) ? avail : 0;
                count++;
            }

            for (int i = count; i < _capCostBuf.Length; i++)
            {
                _capCostBuf[i] = 0;
                _capAvailBuf[i] = 0;
            }
            return count;
        }

        private static void DeductAmmoIntoScratch(DeckInventoryScratch ds, Loadout ld, int count, int acctLen)
        {
            float pts = ds.CurrentAmmoPoints;
            AirWingAllocatorMath.DeductAmmo(ref pts, ld._ammoPoints, count, _capAvailBuf, _capCostBuf);
            ds.CurrentAmmoPoints = pts;
            for (int i = 0; i < acctLen; i++)
            {
                if (!string.IsNullOrEmpty(_capKeyBuf[i]))
                    ds.AccountableAmmo[_capKeyBuf[i]] = _capAvailBuf[i];
            }
        }

        private static int GetRemainingVtob(DeckInventoryScratch ds, VehicleTypeOnBoard vtob)
        {
            return ds.VtobRemaining.TryGetValue(vtob, out int n) ? n : 0;
        }

        private static void DecrementVtob(DeckInventoryScratch ds, VehicleTypeOnBoard vtob, int count)
        {
            int cur = GetRemainingVtob(ds, vtob);
            ds.VtobRemaining[vtob] = Math.Max(0, cur - count);
        }

        private static int GetRemainingSquadron(DeckInventoryScratch ds, Squadron sq)
        {
            return ds.SquadronRemaining.TryGetValue(sq, out int n) ? n : 0;
        }

        private static void DecrementSquadron(DeckInventoryScratch ds, Squadron sq, int count)
        {
            int cur = GetRemainingSquadron(ds, sq);
            ds.SquadronRemaining[sq] = Math.Max(0, cur - count);
        }

        private static void AddToWingGroup(
            List<AllocatedWingPlan> wings,
            in CandidateSlot slot,
            AirOpsPackageElementKind kind,
            AirStrike.Type strikeType,
            float plannedStandoffNm,
            bool hasDualEwArm)
        {
            DeckInventoryScratch ds = _activeDecks[slot.BaseScratchIndex];
            AllocatedWingPlan wing = null;
            for (int i = 0; i < wings.Count; i++)
            {
                AllocatedWingPlan w = wings[i];
                if (ReferenceEquals(w.PrimaryBase, ds.Base) &&
                    w.Launches.Count > 0 &&
                    string.Equals(w.Launches[0].VtobFileName, slot.Vtob._fileName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(w.Launches[0].LoadoutName, slot.Loadout.Name, StringComparison.OrdinalIgnoreCase))
                {
                    wing = w;
                    break;
                }
            }

            if (wing == null)
            {
                wing = new AllocatedWingPlan
                {
                    PrimaryBase = ds.Base,
                    ElementKind = kind,
                    StrikeType = strikeType,
                    HasDualEwArmCapability = hasDualEwArm,
                    RequiresTanker = slot.Reach.RequiresTanker,
                    PlannedStandoffNm = plannedStandoffNm,
                    PlannedCruiseKt = slot.CruiseKt,
                    PlannedSpotSec = slot.SpotSec
                };
                wings.Add(wing);
            }
            else if (hasDualEwArm)
            {
                wing.HasDualEwArmCapability = true;
            }

            AppendPreAssignedLaunch(wing.Launches, ds.Base.UniqueID, slot.Vtob._fileName, slot.Squadron._name, slot.Loadout.Name, isEscort: false);
        }

        private static void AppendPreAssignedLaunch(
            List<AirOpsPreAssignedLaunch> list,
            int airbaseUid,
            string vtobFileName,
            string squadronName,
            string loadoutName,
            bool isEscort)
        {
            for (int i = 0; i < list.Count; i++)
            {
                AirOpsPreAssignedLaunch existing = list[i];
                if (existing.AirbaseUid == airbaseUid &&
                    existing.IsEscort == isEscort &&
                    string.Equals(existing.VtobFileName, vtobFileName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(existing.SquadronName, squadronName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(existing.LoadoutName, loadoutName, StringComparison.OrdinalIgnoreCase))
                {
                    existing.Count++;
                    list[i] = existing;
                    return;
                }
            }

            list.Add(new AirOpsPreAssignedLaunch
            {
                AirbaseUid = airbaseUid,
                VtobFileName = vtobFileName,
                SquadronName = squadronName,
                LoadoutName = loadoutName,
                Count = 1,
                IsEscort = isEscort,
                IsHelicopter = false
            });
        }
    }
}
