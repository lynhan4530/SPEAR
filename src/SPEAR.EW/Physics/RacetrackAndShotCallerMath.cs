#nullable disable
using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    public static class RacetrackAndShotCallerMath
    {
        public const float NmiToUnity = 27.559496f;
        public const float UnityToNmi = 1.0f / NmiToUnity;
        public const float FeetToUnityY = 0.00453571f;
        public const float UnityYToFeet = 220.47266f;
        private const float DegToRad = 0.0174532925f;
        private const float RadToDeg = 57.29578f;

        public static void GetPresetDimensionsNm(RacetrackSizePreset preset, out float legNm, out float widthNm)
        {
            switch (preset)
            {
                case RacetrackSizePreset.Tight:
                    legNm = 12.0f;
                    widthNm = 4.0f;
                    break;
                case RacetrackSizePreset.Wide:
                    legNm = 35.0f;
                    widthNm = 8.0f;
                    break;
                case RacetrackSizePreset.Standard:
                default:
                    legNm = 20.0f;
                    widthNm = 5.0f;
                    break;
            }
        }

        public static void ComputeSmartAxisAndColdNormal(
            float anchorX,
            float anchorZ,
            bool hasThreat,
            float threatX,
            float threatZ,
            bool isFollowAnchor,
            float followCourseDeg,
            float approachHeadingDeg,
            RacetrackOrientationMode orientMode,
            float manualAxisDeg,
            float aimX,
            float aimZ,
            out float legDirX,
            out float legDirZ,
            out float coldNormalX,
            out float coldNormalZ)
        {
            float appRad = approachHeadingDeg * DegToRad;
            float appFwdX = (float)Math.Sin(appRad);
            float appFwdZ = (float)Math.Cos(appRad);

            float threatDirX = appFwdX;
            float threatDirZ = appFwdZ;

            if (orientMode == RacetrackOrientationMode.AimPoint)
            {
                float dx = aimX - anchorX;
                float dz = aimZ - anchorZ;
                float lenSq = dx * dx + dz * dz;
                if (lenSq > 1e-4f)
                {
                    float inv = 1.0f / (float)Math.Sqrt(lenSq);
                    threatDirX = dx * inv;
                    threatDirZ = dz * inv;
                }
                coldNormalX = -threatDirX;
                coldNormalZ = -threatDirZ;
                legDirX = -coldNormalZ;
                legDirZ = coldNormalX;
                return;
            }

            if (hasThreat)
            {
                float dx = threatX - anchorX;
                float dz = threatZ - anchorZ;
                float lenSq = dx * dx + dz * dz;
                if (lenSq > 1e-4f)
                {
                    float inv = 1.0f / (float)Math.Sqrt(lenSq);
                    threatDirX = dx * inv;
                    threatDirZ = dz * inv;
                }
            }
            else if (isFollowAnchor)
            {
                float cRad = followCourseDeg * DegToRad;
                threatDirX = (float)Math.Sin(cRad);
                threatDirZ = (float)Math.Cos(cRad);
            }

            if (orientMode == RacetrackOrientationMode.ManualAngle)
            {
                float mRad = manualAxisDeg * DegToRad;
                legDirX = (float)Math.Sin(mRad);
                legDirZ = (float)Math.Cos(mRad);

                // Pick perpendicular pointing away from threat/forward
                float n1X = legDirZ;
                float n1Z = -legDirX;
                float dot = n1X * threatDirX + n1Z * threatDirZ;
                if (dot > 0f)
                {
                    coldNormalX = -n1X;
                    coldNormalZ = -n1Z;
                }
                else
                {
                    coldNormalX = n1X;
                    coldNormalZ = n1Z;
                }
                return;
            }

            // Auto: broadside (90 deg) to threat, or perpendicular to carrier course / approach heading
            coldNormalX = -threatDirX;
            coldNormalZ = -threatDirZ;
            legDirX = -coldNormalZ;
            legDirZ = coldNormalX;
        }

        public static void ComputeRacetrackCornersUnity(
            float anchorX,
            float anchorZ,
            float legDirX,
            float legDirZ,
            float coldNormalX,
            float coldNormalZ,
            float legNm,
            float widthNm,
            bool coldTurn,
            out RacetrackCornerPoints corners)
        {
            float halfL = 0.5f * legNm * NmiToUnity;
            float widthU = widthNm * NmiToUnity;
            float nHot = coldTurn ? 0.0f : -0.5f * widthU;
            float nCold = coldTurn ? widthU : 0.5f * widthU;

            float wp1X = anchorX - halfL * legDirX + nHot * coldNormalX;
            float wp1Z = anchorZ - halfL * legDirZ + nHot * coldNormalZ;

            float wp2X = anchorX + halfL * legDirX + nHot * coldNormalX;
            float wp2Z = anchorZ + halfL * legDirZ + nHot * coldNormalZ;

            float wp3X = anchorX + halfL * legDirX + nCold * coldNormalX;
            float wp3Z = anchorZ + halfL * legDirZ + nCold * coldNormalZ;

            float wp4X = anchorX - halfL * legDirX + nCold * coldNormalX;
            float wp4Z = anchorZ - halfL * legDirZ + nCold * coldNormalZ;

            float hdg = (float)Math.Atan2(legDirX, legDirZ) * RadToDeg;
            if (hdg < 0f) hdg += 360f;

            corners = new RacetrackCornerPoints(
                wp1X, wp1Z,
                wp2X, wp2Z,
                wp3X, wp3Z,
                wp4X, wp4Z,
                hdg,
                legNm,
                widthNm);
        }

        public static void ComputeFormationSlotAllocation(
            int memberIndex,
            int memberCount,
            RacetrackPattern pattern,
            bool staggerAltitude,
            float baseAltFeet,
            float altStepFeet,
            float minAltFeet,
            float maxAltFeet,
            out RacetrackSlotAssignment slot)
        {
            int count = memberCount < 1 ? 1 : memberCount;
            int idx = memberIndex < 0 ? 0 : (memberIndex >= count ? count - 1 : memberIndex);

            int elementCount;
            int elementIndex;
            int elementSize;
            bool isPairedFollower;
            int elementLeaderIndex;

            if (count <= 4)
            {
                elementCount = count;
                elementIndex = idx;
                elementSize = 1;
                isPairedFollower = false;
                elementLeaderIndex = idx;
            }
            else
            {
                elementCount = (count + 1) / 2;
                elementIndex = idx / 2;
                isPairedFollower = (idx % 2) == 1;
                elementLeaderIndex = elementIndex * 2;
                bool isLastOdd = (elementIndex == elementCount - 1) && ((count % 2) == 1);
                elementSize = isLastOdd ? 1 : 2;
            }

            bool clockwise = true;
            float phase01 = (float)elementIndex / elementCount;
            int startCornerIndex;

            if (pattern == RacetrackPattern.CounterRotate && elementCount >= 2)
            {
                bool isOddEl = (elementIndex % 2) == 1;
                clockwise = !isOddEl;
                int bucketCount = isOddEl ? (elementCount / 2) : ((elementCount + 1) / 2);
                int bucketIdx = elementIndex / 2;
                float bucketPhase = bucketCount > 0 ? (float)bucketIdx / bucketCount : 0f;
                phase01 = bucketPhase;
                if (clockwise)
                {
                    startCornerIndex = ((int)(bucketPhase * 4f)) % 4;
                }
                else
                {
                    // Offset CCW start corner by 2 corners (opposite leg) so CW and CCW don't turn simultaneously
                    startCornerIndex = (2 + (int)(bucketPhase * 4f)) % 4;
                }
            }
            else
            {
                startCornerIndex = ((int)(phase01 * 4f)) % 4;
            }

            float rawAlt = baseAltFeet;
            if (staggerAltitude && elementIndex > 0)
            {
                int tier = (elementIndex + 1) / 2;
                float sign = (elementIndex % 2) == 1 ? 1.0f : -1.0f;
                rawAlt = baseAltFeet + sign * tier * altStepFeet;
            }

            float safeMin = minAltFeet < 1500f ? 1500f : minAltFeet;
            float safeMax = maxAltFeet > safeMin ? maxAltFeet : safeMin;
            float clampedAlt = rawAlt < safeMin ? safeMin : (rawAlt > safeMax ? safeMax : rawAlt);

            slot = new RacetrackSlotAssignment(
                elementIndex,
                elementCount,
                elementSize,
                isPairedFollower,
                elementLeaderIndex,
                clockwise,
                startCornerIndex,
                clampedAlt,
                phase01);
        }

        public static void ComputeFollowCarrierOffsetUnity(
            RacetrackFleetStation station,
            float fwdX,
            float fwdZ,
            float customRelX,
            float customRelZ,
            out float offX,
            out float offZ)
        {
            float defaultDist = station == RacetrackFleetStation.Ahead ? 26.0f : 22.0f;
            float rightX = fwdZ;
            float rightZ = -fwdX;

            switch (station)
            {
                case RacetrackFleetStation.Ahead:
                    offX = fwdX * (defaultDist * NmiToUnity);
                    offZ = fwdZ * (defaultDist * NmiToUnity);
                    break;
                case RacetrackFleetStation.Port:
                    offX = (fwdX * 8.0f - rightX * 22.0f) * NmiToUnity;
                    offZ = (fwdZ * 8.0f - rightZ * 22.0f) * NmiToUnity;
                    break;
                case RacetrackFleetStation.Starboard:
                    offX = (fwdX * 8.0f + rightX * 22.0f) * NmiToUnity;
                    offZ = (fwdZ * 8.0f + rightZ * 22.0f) * NmiToUnity;
                    break;
                case RacetrackFleetStation.CustomLastWaypoint:
                default:
                    // customRelX is starboard (+right), customRelZ is ahead (+fwd) in carrier-local frame.
                    offX = rightX * customRelX + fwdX * customRelZ;
                    offZ = rightZ * customRelX + fwdZ * customRelZ;
                    break;
            }
        }

        public static void ComputeFollowCarrierOffsetUnity(
            RacetrackFleetStation station,
            float distanceNm,
            float fwdX,
            float fwdZ,
            float customRelX,
            float customRelZ,
            out float offX,
            out float offZ)
        {
            float d = distanceNm < 8.0f ? 8.0f : (distanceNm > 150.0f ? 150.0f : distanceNm);
            float rightX = fwdZ;
            float rightZ = -fwdX;

            switch (station)
            {
                case RacetrackFleetStation.Ahead:
                    offX = fwdX * (d * NmiToUnity);
                    offZ = fwdZ * (d * NmiToUnity);
                    break;
                case RacetrackFleetStation.Port:
                    // Slight forward bias (~35%) so flank stations ride comfortably ahead of the carrier beam.
                    offX = (fwdX * (d * 0.35f) - rightX * d) * NmiToUnity;
                    offZ = (fwdZ * (d * 0.35f) - rightZ * d) * NmiToUnity;
                    break;
                case RacetrackFleetStation.Starboard:
                    offX = (fwdX * (d * 0.35f) + rightX * d) * NmiToUnity;
                    offZ = (fwdZ * (d * 0.35f) + rightZ * d) * NmiToUnity;
                    break;
                case RacetrackFleetStation.CustomLastWaypoint:
                default:
                    offX = rightX * customRelX + fwdX * customRelZ;
                    offZ = rightZ * customRelX + fwdZ * customRelZ;
                    break;
            }
        }

        public static void ComputeStandoffAnchorFromTargetUnity(
            float targetX,
            float targetZ,
            float refX,
            float refZ,
            float fallbackBearingFromTargetDeg,
            float standoffNm,
            out float anchorX,
            out float anchorZ)
        {
            float clampedNm = standoffNm < 15.0f ? 15.0f : (standoffNm > 180.0f ? 180.0f : standoffNm);
            float distUnity = clampedNm * NmiToUnity;

            float dx = refX - targetX;
            float dz = refZ - targetZ;
            float lenSq = dx * dx + dz * dz;

            float dirX;
            float dirZ;
            if (lenSq > 1e-4f)
            {
                float inv = 1.0f / (float)Math.Sqrt(lenSq);
                dirX = dx * inv;
                dirZ = dz * inv;
            }
            else
            {
                float rad = fallbackBearingFromTargetDeg * DegToRad;
                dirX = (float)Math.Sin(rad);
                dirZ = (float)Math.Cos(rad);
            }

            anchorX = targetX + dirX * distUnity;
            anchorZ = targetZ + dirZ * distUnity;
        }

        public static void ComputeEnemyAiStandoffDecision(
            float distToClosestShipNm,
            float jammerMaxRangeNm,
            float threatSamWezEstNm,
            out bool shiftBack,
            out bool shiftForward,
            out float desiredStandoffNm,
            out RacetrackSizePreset aiPreset)
        {
            float safeFloor = threatSamWezEstNm + 6.0f;
            if (safeFloor < 22.0f) safeFloor = 22.0f;
            float safeCeil = jammerMaxRangeNm * 0.85f;
            if (safeCeil < safeFloor) safeCeil = safeFloor;

            float nominal = jammerMaxRangeNm * 0.55f;
            desiredStandoffNm = nominal < safeFloor ? safeFloor : (nominal > safeCeil ? safeCeil : nominal);

            shiftBack = distToClosestShipNm < (desiredStandoffNm - 8.0f);
            shiftForward = distToClosestShipNm > (jammerMaxRangeNm * 0.90f);
            aiPreset = (jammerMaxRangeNm < 45.0f || desiredStandoffNm < 28.0f)
                ? RacetrackSizePreset.Tight
                : RacetrackSizePreset.Standard;
        }

        public static void EvaluateShipShotCallerAssignment(
            float shipDistFromCentroidNm,
            float maxGroupDistFromCentroidNm,
            bool isOuterMostShip,
            float nearestConsortDistNm,
            bool forwardConeCrossesFriendly,
            bool consortHasActiveSBandRadar,
            bool consortHasActiveXBandRadar,
            bool jammerSupportsSBand,
            bool jammerSupportsXBand,
            out ShotCallerRole role,
            out JammerFocusBand recommendedBand,
            out ShotCallerBacklobeStatus backlobeStatus,
            out float assignmentPenalty)
        {
            const float closeBacklobeRadiusNm = 3.5f;
            assignmentPenalty = forwardConeCrossesFriendly ? 50.0f : 0.0f;

            if (isOuterMostShip && nearestConsortDistNm > closeBacklobeRadiusNm)
            {
                role = ShotCallerRole.OuterPicket;
                recommendedBand = jammerSupportsSBand ? JammerFocusBand.AirSearch : JammerFocusBand.Auto;
                backlobeStatus = ShotCallerBacklobeStatus.Clear;
                return;
            }

            if (nearestConsortDistNm <= closeBacklobeRadiusNm && consortHasActiveSBandRadar)
            {
                role = ShotCallerRole.CloseEscort;
                if (jammerSupportsXBand && !consortHasActiveXBandRadar)
                {
                    recommendedBand = JammerFocusBand.FireControl;
                    backlobeStatus = ShotCallerBacklobeStatus.BacklobeSafe;
                    assignmentPenalty += 5.0f;
                }
                else
                {
                    recommendedBand = jammerSupportsXBand ? JammerFocusBand.FireControl : JammerFocusBand.Auto;
                    backlobeStatus = ShotCallerBacklobeStatus.TightFormationWarning;
                    assignmentPenalty += 25.0f;
                }
                return;
            }

            if (isOuterMostShip || (maxGroupDistFromCentroidNm > 1.0f && shipDistFromCentroidNm >= maxGroupDistFromCentroidNm * 0.75f))
            {
                role = ShotCallerRole.OuterPicket;
                recommendedBand = JammerFocusBand.AirSearch;
                backlobeStatus = ShotCallerBacklobeStatus.Clear;
            }
            else
            {
                role = ShotCallerRole.CloseEscort;
                recommendedBand = JammerFocusBand.Auto;
                backlobeStatus = ShotCallerBacklobeStatus.Clear;
            }
        }

        public static JammerFocusBand SelectSingleThreatBandSplit(
            int consortSlotIndex,
            bool hasInboundRfMissiles,
            JammerFocusBand leadBand)
        {
            if (hasInboundRfMissiles && consortSlotIndex >= 2)
                return JammerFocusBand.MissileSeekers;

            if (leadBand == JammerFocusBand.AirSearch)
                return JammerFocusBand.FireControl;

            if (consortSlotIndex == 1)
                return JammerFocusBand.AirSearch;

            return hasInboundRfMissiles ? JammerFocusBand.MissileSeekers : JammerFocusBand.FireControl;
        }

        public static bool ShouldRecaptureAnchorFromWaypoint(bool hasLiveCenter, int wpCount, bool frontWpIsEwRt)
        {
            if (wpCount != 1)
                return false;

            // Never recapture a cold-leg or autogenerated EwRT_* waypoint as the orbit center.
            if (frontWpIsEwRt)
                return false;

            // Only recapture from a single explicit player waypoint.
            return true;
        }

        public static bool ShouldRecaptureAnchorFromPosition(bool hasLiveCenter)
        {
            return !hasLiveCenter;
        }

        public static bool TryParseRacetrackCornerIndex(string wpName, out int cornerIdx)
        {
            cornerIdx = 0;
            if (string.IsNullOrEmpty(wpName) || wpName.Length != 8)
                return false;

            if (wpName[0] != 'E' || wpName[1] != 'w' || wpName[2] != 'R' || wpName[3] != 'T' ||
                wpName[4] != '_' || wpName[5] != 'W' || wpName[6] != 'P')
                return false;

            char c = wpName[7];
            if (c < '1' || c > '4')
                return false;

            cornerIdx = c - '1';
            return true;
        }

        public static RacetrackApplyAction ResolveApplyStartAction(
            RacetrackAnchorMode anchorMode,
            bool isGroupActive,
            bool hasLiveCenter,
            bool hasAimPoint,
            bool hasCarrierAnchor)
        {
            if (isGroupActive)
                return RacetrackApplyAction.RefreshActive;

            if (anchorMode == RacetrackAnchorMode.FollowCarrier)
            {
                return hasCarrierAnchor
                    ? RacetrackApplyAction.StartAtFollowCarrier
                    : (hasLiveCenter ? RacetrackApplyAction.StartAtExistingCenter : RacetrackApplyAction.CaptureCurrentAndStart);
            }

            if (anchorMode == RacetrackAnchorMode.Standoff)
            {
                return hasAimPoint
                    ? RacetrackApplyAction.StartAtStandoff
                    : RacetrackApplyAction.EnterStandoffMapPick;
            }

            return hasLiveCenter
                ? RacetrackApplyAction.StartAtExistingCenter
                : RacetrackApplyAction.CaptureCurrentAndStart;
        }
    }
}
