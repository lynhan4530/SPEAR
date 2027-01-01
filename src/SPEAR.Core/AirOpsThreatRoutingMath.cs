using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Represents a known hostile SAM threat envelope in a local tangent-plane NM frame
    /// relative to an arbitrary reference origin (typically the strike origin or target).
    /// </summary>
    public readonly struct ThreatBubble2D
    {
        public readonly float XNm;
        public readonly float ZNm;
        public readonly float RadiusNm;

        public ThreatBubble2D(float xNm, float zNm, float radiusNm)
        {
            XNm = xNm;
            ZNm = zNm;
            RadiusNm = radiusNm;
        }
    }

    public enum TotPacingCommand
    {
        Loiter = 0,
        HoldIp = 1,
        Cruise = 2,
        Fast = 3,
        Max = 4
    }

    /// <summary>
    /// Pure zero-GC geometry and pacing math for lateral known-SAM threat-bubble avoidance,
    /// standoff release/turn-away corridors, airborne IP holds, TOT speed pacing,
    /// penetrating-striker radar EMCON gating, and CVBG umbrella clustering.
    /// Strict Fog-of-War: callers must supply plotted tracks and static catalog SAM ranges only.
    /// </summary>
    public static class AirOpsThreatRoutingMath
    {
        public const float DefaultThreatMarginNm = 15f;
        public const float DetourClearanceBufferNm = 1.5f;
        public const float MaxDetourWaypoints = 4;
        public const float DefaultStandoffBufferNm = 5f;
        public const float DefaultRetreatLegNm = 25f;
        public const float DefaultRadarSearchMinRangeNm = 25f;
        public const float ValidTrackMaxErrorNm = 20f;
        public const float MaxUmbrellaClusterRadiusNm = 120f;
        public const float MaxUmbrellaMergeRangeNm = 100f;

        /// <summary>
        /// Option A CVBG screen + HVU clustering: merges two hostile ships into one strike package
        /// when they sit within <paramref name="closeClusterNm"/> OR when either ship's static known
        /// SAM umbrella covers the other ship's plotted position (capped at
        /// <see cref="MaxUmbrellaMergeRangeNm"/> so ultra-long-range SAM/ABM systems never swallow
        /// distant point-defense corvettes or mainland radars into one mega-cluster).
        /// </summary>
        public static bool ShouldMergeIntoSameUmbrellaCluster(
            float separationNm,
            float samRangeANm,
            float samRangeBNm,
            float closeClusterNm = AirOpsStrikePlanMath.MaxClusterRadiusNm)
        {
            if (!IsFinite(separationNm) || separationNm < 0f)
                return false;

            float close = IsFinite(closeClusterNm) && closeClusterNm > 0f
                ? closeClusterNm
                : AirOpsStrikePlanMath.MaxClusterRadiusNm;
            if (separationNm <= close)
                return true;

            float a = SanitizeNonNegative(samRangeANm);
            float b = SanitizeNonNegative(samRangeBNm);
            float umbrella = Math.Min(MaxUmbrellaMergeRangeNm, Math.Max(a, b));
            return umbrella > 0f && separationNm <= umbrella;
        }

        public static float ComputeUmbrellaClusterRadiusNm(float maxSiblingDistanceNm, int clusterSize)
        {
            if (clusterSize <= 1 || !IsFinite(maxSiblingDistanceNm) || maxSiblingDistanceNm <= 0f)
                return AirOpsStrikePlanMath.MinClusterRadiusNm;

            float padded = maxSiblingDistanceNm + 3.0f;
            return Math.Clamp(padded, AirOpsStrikePlanMath.MinClusterRadiusNm, MaxUmbrellaClusterRadiusNm);
        }

        /// <summary>
        /// Returns true when segment A -> B comes strictly closer than <paramref name="radiusNm"/>
        /// to bubble center (cx, cz).
        /// </summary>
        public static bool SegmentIntersectsBubble(
            float ax, float az,
            float bx, float bz,
            float cx, float cz,
            float radiusNm,
            out float closestT,
            out float closestDistNm)
        {
            closestT = 0f;
            closestDistNm = float.PositiveInfinity;

            if (!IsFinite(ax) || !IsFinite(az) || !IsFinite(bx) || !IsFinite(bz) ||
                !IsFinite(cx) || !IsFinite(cz) || !IsFinite(radiusNm) || radiusNm <= 0f)
            {
                return false;
            }

            float dx = bx - ax;
            float dz = bz - az;
            float lenSq = dx * dx + dz * dz;
            if (lenSq <= 1e-6f)
            {
                float ex = ax - cx;
                float ez = az - cz;
                closestDistNm = (float)Math.Sqrt(ex * ex + ez * ez);
                closestT = 0f;
                return closestDistNm < radiusNm;
            }

            float t = ((cx - ax) * dx + (cz - az) * dz) / lenSq;
            t = Math.Clamp(t, 0f, 1f);
            float px = ax + dx * t;
            float pz = az + dz * t;
            float rx = px - cx;
            float rz = pz - cz;
            closestT = t;
            closestDistNm = (float)Math.Sqrt(rx * rx + rz * rz);
            return closestDistNm < radiusNm;
        }

        /// <summary>
        /// Computes the near-side approach bearing (pointing FROM target BACK toward launch base),
        /// offset by <paramref name="bearingOffsetDeg"/>. Fixes vanilla AirStrike.cs:446 which
        /// mistakenly offset from the base-to-target heading and placed WP_Transition_End on the
        /// far/opposite side of the target.
        /// </summary>
        public static float ComputeNearSideApproachBearingDeg(
            float targetToBaseHeadingDeg,
            float bearingOffsetDeg)
        {
            float baseBrg = IsFinite(targetToBaseHeadingDeg) ? targetToBaseHeadingDeg : 0f;
            float off = IsFinite(bearingOffsetDeg) ? bearingOffsetDeg : 0f;
            return Wrap360(baseBrg + off);
        }

        /// <summary>
        /// Anchors a Type.Jam standoff corridor on the jammer's own launch/current side
        /// (<paramref name="jammerAnchorBearingDeg"/>). Aligns with a sibling main-wing bearing
        /// only when that wing sits in the same hemisphere (|DeltaAngle| &lt;= 90 deg), never
        /// dragging the jammer across the enemy fleet toward a distant opposite-side airbase.
        /// </summary>
        public static float ResolveJammerCorridorBearingDeg(
            float jammerAnchorBearingDeg,
            float candidateMainWingBearingDeg,
            bool hasCandidateMainWing,
            float maxHemisphereOffsetDeg = 90f)
        {
            float anchor = Wrap360(IsFinite(jammerAnchorBearingDeg) ? jammerAnchorBearingDeg : 0f);
            if (!hasCandidateMainWing || !IsFinite(candidateMainWingBearingDeg))
                return anchor;

            float maxOffset = IsFinite(maxHemisphereOffsetDeg) && maxHemisphereOffsetDeg > 0f
                ? maxHemisphereOffsetDeg
                : 90f;
            float diff = Math.Abs(DeltaAngleDeg(candidateMainWingBearingDeg, anchor));
            return diff <= maxOffset ? Wrap360(candidateMainWingBearingDeg) : anchor;
        }

        /// <summary>
        /// Computes a Type.Jam standoff distance from target (at least 50 nmi and outside the
        /// known SAM covering the target + margin). If the jammer is already within its standoff
        /// band outside all known SAM envelopes, signals <paramref name="holdCurrentPosition"/>.
        /// </summary>
        public static float ComputeJammerStandoffDistanceNm(
            float currentDistToTargetNm,
            float targetAreaSamNm,
            float minClearanceFromAnySamNm,
            bool hasKnownSam,
            out bool holdCurrentPosition,
            float marginNm = DefaultThreatMarginNm,
            float minStandoffNm = 50f,
            float holdBandNm = 20f)
        {
            float safeMargin = IsFinite(marginNm) && marginNm >= 0f ? marginNm : DefaultThreatMarginNm;
            float safeMin = IsFinite(minStandoffNm) && minStandoffNm > 0f ? minStandoffNm : 50f;
            float safeBand = IsFinite(holdBandNm) && holdBandNm >= 0f ? holdBandNm : 20f;
            float sam = SanitizeNonNegative(targetAreaSamNm);
            float requiredStandoff = Math.Max(safeMin, sam + safeMargin);

            float currDist = SanitizeNonNegative(currentDistToTargetNm);
            bool outsideAllSams = !hasKnownSam || !IsFinite(minClearanceFromAnySamNm) || minClearanceFromAnySamNm >= safeMargin;
            if (currDist >= requiredStandoff && currDist <= requiredStandoff + safeBand && outsideAllSams)
            {
                holdCurrentPosition = true;
                return currDist;
            }

            holdCurrentPosition = false;
            return requiredStandoff;
        }

        /// <summary>
        /// Gate for known SAM-bubble &amp; target-coverage scans: only classified, live, hostile
        /// Vessels or LandUnits can emit shipboard/land SAM envelopes — never Aircraft (whose AAMs
        /// would otherwise trigger fake SAM bubbles or premature 200 ft dives far from the fleet).
        /// </summary>
        public static bool ShouldIncludeSamBubbleCandidate(
            bool isVessel,
            bool isLandUnit,
            bool isDestroyed,
            bool isDormant,
            bool isClassified,
            bool isHostile)
        {
            return (isVessel || isLandUnit) && !isDestroyed && !isDormant && isClassified && isHostile;
        }

        /// <summary>
        /// Compares two candidate support (Jam/SEAD) bases so closer / same-side bases that share
        /// the supported main striker's approach axis sort ahead of distant opposite-side bases
        /// (e.g., carrier Ko-45E EW NE of target ahead of distant land airbase Tu-16P SW of target).
        /// Returns &lt; 0 if A should be preferred over B, &gt; 0 if B preferred over A.
        /// </summary>
        public static int CompareSupportBasePriority(
            float distANm, float targetToBaseABearingDeg,
            float distBNm, float targetToBaseBBearingDeg,
            float preferredTargetToStrikerBearingDeg,
            bool hasPreferredBearing)
        {
            float dA = IsFinite(distANm) && distANm >= 0f ? distANm : float.MaxValue;
            float dB = IsFinite(distBNm) && distBNm >= 0f ? distBNm : float.MaxValue;

            // Strongly prefer bases within +/-70 deg of the supported striker's approach axis
            // when a preferred axis exists; otherwise prefer the closer base.
            if (hasPreferredBearing && IsFinite(preferredTargetToStrikerBearingDeg))
            {
                float angA = IsFinite(targetToBaseABearingDeg)
                    ? Math.Abs(DeltaAngleDeg(targetToBaseABearingDeg, preferredTargetToStrikerBearingDeg))
                    : 180f;
                float angB = IsFinite(targetToBaseBBearingDeg)
                    ? Math.Abs(DeltaAngleDeg(targetToBaseBBearingDeg, preferredTargetToStrikerBearingDeg))
                    : 180f;
                bool sameSideA = angA <= 75f;
                bool sameSideB = angB <= 75f;
                if (sameSideA != sameSideB)
                    return sameSideA ? -1 : 1;
            }

            if (Math.Abs(dA - dB) > 1f)
                return dA < dB ? -1 : 1;

            if (hasPreferredBearing && IsFinite(preferredTargetToStrikerBearingDeg))
            {
                float angA = IsFinite(targetToBaseABearingDeg)
                    ? Math.Abs(DeltaAngleDeg(targetToBaseABearingDeg, preferredTargetToStrikerBearingDeg))
                    : 180f;
                float angB = IsFinite(targetToBaseBBearingDeg)
                    ? Math.Abs(DeltaAngleDeg(targetToBaseBBearingDeg, preferredTargetToStrikerBearingDeg))
                    : 180f;
                if (Math.Abs(angA - angB) > 1f)
                    return angA < angB ? -1 : 1;
            }

            return 0;
        }

        private static float DeltaAngleDeg(float a, float b)
        {
            float d = (a - b) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        /// <summary>
        /// Computes 0-2 clean sweeping intermediate lateral detour waypoints (excluding start A and
        /// goal B) that route monotonically around the merged outer enclosing hull of any blocking
        /// known SAM bubbles inflated by <paramref name="marginNm"/>.
        /// Zero allocations (stackalloc only, thread-safe).
        /// When <paramref name="allowGoalInsideBubble"/> is true, bubbles containing goal B are
        /// excluded so penetrating strikers fly a direct near-side approach without hairpin loops.
        /// </summary>
        public static int ComputeDetourWaypointsNm(
            float startX, float startZ,
            float goalX, float goalZ,
            ThreatBubble2D[] bubbles,
            int bubbleCount,
            float marginNm,
            bool allowGoalInsideBubble,
            float[] outWpX,
            float[] outWpZ,
            int maxWaypoints)
        {
            if (bubbles == null || bubbleCount <= 0 || outWpX == null || outWpZ == null || maxWaypoints <= 0)
                return 0;

            if (!IsFinite(startX) || !IsFinite(startZ) || !IsFinite(goalX) || !IsFinite(goalZ))
                return 0;

            float segX = goalX - startX;
            float segZ = goalZ - startZ;
            float segLen = (float)Math.Sqrt(segX * segX + segZ * segZ);
            if (segLen <= 1e-4f)
                return 0;

            float safeMargin = IsFinite(marginNm) && marginNm >= 0f ? marginNm : DefaultThreatMarginNm;
            int rawCount = Math.Min(bubbleCount, Math.Min(bubbles.Length, 32));
            int limit = Math.Min(2, Math.Min(maxWaypoints, Math.Min(outWpX.Length, outWpZ.Length)));

            // 1. Collect active blocking bubbles (excluding bubbles containing goal when penetrating).
            Span<float> hx = stackalloc float[32];
            Span<float> hz = stackalloc float[32];
            Span<float> hr = stackalloc float[32];
            int hullCount = 0;

            for (int i = 0; i < rawCount; i++)
            {
                ThreatBubble2D b = bubbles[i];
                if (!IsFinite(b.XNm) || !IsFinite(b.ZNm) || !IsFinite(b.RadiusNm) || b.RadiusNm <= 0f)
                    continue;

                float effR = b.RadiusNm + safeMargin;
                if (allowGoalInsideBubble)
                {
                    float gdx = goalX - b.XNm;
                    float gdz = goalZ - b.ZNm;
                    if (gdx * gdx + gdz * gdz < effR * effR)
                        continue;
                }

                // Skip bubbles that do not intersect the direct segment A -> B.
                if (!SegmentIntersectsBubble(startX, startZ, goalX, goalZ, b.XNm, b.ZNm, effR, out _, out _))
                    continue;

                hx[hullCount] = b.XNm;
                hz[hullCount] = b.ZNm;
                hr[hullCount] = effR;
                hullCount++;
            }

            // Straight path is already clear of all non-goal SAM bubbles.
            if (hullCount == 0)
                return 0;

            // 2. Transitively collapse any overlapping/near-overlapping blocking bubbles into their
            //    exact minimal enclosing circle so overlapping screen circles never cause zigzag loops.
            //    Also pull in any other non-goal bubble overlapping a growing hull (unless it would swallow goal).
            const float MergeGapNm = 10f;
            bool mergedAny = true;
            while (mergedAny && hullCount > 1)
            {
                mergedAny = false;
                for (int i = 0; i < hullCount && !mergedAny; i++)
                {
                    for (int j = i + 1; j < hullCount; j++)
                    {
                        float d = Distance(hx[i], hz[i], hx[j], hz[j]);
                        if (d > hr[i] + hr[j] + MergeGapNm)
                            continue;

                        MergeTwoCircles(
                            hx[i], hz[i], hr[i],
                            hx[j], hz[j], hr[j],
                            out float mx, out float mz, out float mr);

                        hx[i] = mx;
                        hz[i] = mz;
                        hr[i] = mr;
                        hullCount--;
                        hx[j] = hx[hullCount];
                        hz[j] = hz[hullCount];
                        hr[j] = hr[hullCount];
                        mergedAny = true;
                        break;
                    }
                }
            }

            // Pick the single combined blocking hull nearest along A -> B.
            int primaryIdx = 0;
            float bestT = float.MaxValue;
            for (int i = 0; i < hullCount; i++)
            {
                if (SegmentIntersectsBubble(startX, startZ, goalX, goalZ, hx[i], hz[i], hr[i], out float t, out _))
                {
                    if (t < bestT)
                    {
                        bestT = t;
                        primaryIdx = i;
                    }
                }
            }

            float cx = hx[primaryIdx];
            float cz = hz[primaryIdx];
            float rBlock = hr[primaryIdx];
            float detR = rBlock + DetourClearanceBufferNm + Math.Max(2f, rBlock * 0.04f);

            float dirX = segX / segLen;
            float dirZ = segZ / segLen;
            float perpX = -dirZ;
            float perpZ = dirX;

            // If start itself is already inside the blocking hull (e.g. skimming the +15 nmi margin),
            // pick the shorter forward lateral exit shoulder outside the hull (never behind start).
            float startDist = Distance(startX, startZ, cx, cz);
            if (startDist < rBlock)
            {
                float proj = (startX - cx) * perpX + (startZ - cz) * perpZ;
                float side = proj >= 0f ? 1f : -1f;
                float wpX = cx + (perpX * side * 0.94f + dirX * 0.34f) * detR;
                float wpZ = cz + (perpZ * side * 0.94f + dirZ * 0.34f) * detR;
                if (IsMonotonicForward(startX, startZ, goalX, goalZ, wpX, wpZ))
                {
                    outWpX[0] = wpX;
                    outWpZ[0] = wpZ;
                    return 1;
                }
                wpX = cx + perpX * (side * detR);
                wpZ = cz + perpZ * (side * detR);
                if (IsMonotonicForward(startX, startZ, goalX, goalZ, wpX, wpZ))
                {
                    outWpX[0] = wpX;
                    outWpZ[0] = wpZ;
                    return 1;
                }
                return 0;
            }

            // 3. Evaluate both consistent sweeping sides (+1 left, -1 right) around the outer hull.
            //    Try a single clean apex waypoint first; if either leg still clips the hull, expand to
            //    2 clean forward shoulder waypoints on that SAME consistent side.
            float bestCost = float.MaxValue;
            int bestCount = 0;
            float bestX0 = 0f, bestZ0 = 0f, bestX1 = 0f, bestZ1 = 0f;

            for (int sideIdx = 0; sideIdx < 2; sideIdx++)
            {
                float side = sideIdx == 0 ? 1f : -1f;
                float apexX = cx + perpX * (side * detR);
                float apexZ = cz + perpZ * (side * detR);

                bool apexForward = IsMonotonicForward(startX, startZ, goalX, goalZ, apexX, apexZ);
                bool apexClear = apexForward &&
                                 !SegmentIntersectsBubble(startX, startZ, apexX, apexZ, cx, cz, rBlock, out _, out _) &&
                                 !SegmentIntersectsBubble(apexX, apexZ, goalX, goalZ, cx, cz, rBlock, out _, out _);

                if (apexClear)
                {
                    float cost = Distance(startX, startZ, apexX, apexZ) + Distance(apexX, apexZ, goalX, goalZ);
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestCount = 1;
                        bestX0 = apexX;
                        bestZ0 = apexZ;
                    }
                    continue;
                }

                // Need 2 sweeping shoulder waypoints along the same side of the outer hull.
                if (limit >= 2)
                {
                    // Entry shoulder (-28 deg backward along arc) and exit shoulder (+28 deg forward).
                    const float cosA = 0.8829476f; // cos(28°)
                    const float sinA = 0.4694716f; // sin(28°)
                    float s1X = cx + (perpX * side * cosA - dirX * sinA) * detR;
                    float s1Z = cz + (perpZ * side * cosA - dirZ * sinA) * detR;
                    float s2X = cx + (perpX * side * cosA + dirX * sinA) * detR;
                    float s2Z = cz + (perpZ * side * cosA + dirZ * sinA) * detR;

                    bool monotonic = IsMonotonicForward(startX, startZ, goalX, goalZ, s1X, s1Z) &&
                                     IsMonotonicForward(s1X, s1Z, goalX, goalZ, s2X, s2Z) &&
                                     Distance(s1X, s1Z, goalX, goalZ) >= Distance(s2X, s2Z, goalX, goalZ);
                    if (!monotonic)
                        continue;

                    bool clips = SegmentIntersectsBubble(startX, startZ, s1X, s1Z, cx, cz, rBlock, out _, out _) ||
                                 SegmentIntersectsBubble(s1X, s1Z, s2X, s2Z, cx, cz, rBlock, out _, out _) ||
                                 SegmentIntersectsBubble(s2X, s2Z, goalX, goalZ, cx, cz, rBlock, out _, out _);

                    float cost = Distance(startX, startZ, s1X, s1Z) +
                                 Distance(s1X, s1Z, s2X, s2Z) +
                                 Distance(s2X, s2Z, goalX, goalZ) +
                                 (clips ? 500f : 0f);
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestCount = 2;
                        bestX0 = s1X;
                        bestZ0 = s1Z;
                        bestX1 = s2X;
                        bestZ1 = s2Z;
                    }
                }
                else if (apexForward)
                {
                    float cost = Distance(startX, startZ, apexX, apexZ) + Distance(apexX, apexZ, goalX, goalZ) + 500f;
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestCount = 1;
                        bestX0 = apexX;
                        bestZ0 = apexZ;
                    }
                }
            }

            if (bestCount >= 1)
            {
                outWpX[0] = bestX0;
                outWpZ[0] = bestZ0;
            }
            if (bestCount >= 2)
            {
                outWpX[1] = bestX1;
                outWpZ[1] = bestZ1;
            }
            return bestCount;
        }

        private static bool IsMonotonicForward(
            float fromX, float fromZ,
            float goalX, float goalZ,
            float wpX, float wpZ)
        {
            float toGoalX = goalX - fromX;
            float toGoalZ = goalZ - fromZ;
            float toWpX = wpX - fromX;
            float toWpZ = wpZ - fromZ;
            float dot = toWpX * toGoalX + toWpZ * toGoalZ;
            if (dot <= 0f)
                return false;

            float wpDistToGoal = Distance(wpX, wpZ, goalX, goalZ);
            float origDist = Distance(fromX, fromZ, goalX, goalZ);
            if (wpDistToGoal > origDist * 1.15f + 5f)
                return false;

            return Distance(fromX, fromZ, wpX, wpZ) >= 1.0f && wpDistToGoal >= 1.0f;
        }

        private static void MergeTwoCircles(
            float x1, float z1, float r1,
            float x2, float z2, float r2,
            out float mx, out float mz, out float mr)
        {
            float dx = x2 - x1;
            float dz = z2 - z1;
            float d = (float)Math.Sqrt(dx * dx + dz * dz);
            if (d + r2 <= r1)
            {
                mx = x1; mz = z1; mr = r1;
                return;
            }
            if (d + r1 <= r2)
            {
                mx = x2; mz = z2; mr = r2;
                return;
            }
            mr = 0.5f * (d + r1 + r2);
            float t = (mr - r1) / d;
            mx = x1 + dx * t;
            mz = z1 + dz * t;
        }

        /// <summary>
        /// Projects an orbit/station point radially outside all known enemy SAM bubbles (+ marginNm).
        /// </summary>
        public static bool PushPointOutsideBubbles(
            ref float ptX,
            ref float ptZ,
            float preferDirFromOriginX,
            float preferDirFromOriginZ,
            ThreatBubble2D[] bubbles,
            int bubbleCount,
            float marginNm)
        {
            if (bubbles == null || bubbleCount <= 0 || !IsFinite(ptX) || !IsFinite(ptZ))
                return false;

            float safeMargin = IsFinite(marginNm) && marginNm >= 0f ? marginNm : DefaultThreatMarginNm;
            int count = Math.Min(bubbleCount, bubbles.Length);
            bool moved = false;

            for (int pass = 0; pass < 3; pass++)
            {
                bool anyInside = false;
                for (int i = 0; i < count; i++)
                {
                    ThreatBubble2D b = bubbles[i];
                    if (!IsFinite(b.XNm) || !IsFinite(b.ZNm) || !IsFinite(b.RadiusNm) || b.RadiusNm <= 0f)
                        continue;

                    float effR = b.RadiusNm + safeMargin;
                    float dx = ptX - b.XNm;
                    float dz = ptZ - b.ZNm;
                    float d = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (d >= effR)
                        continue;

                    anyInside = true;
                    moved = true;
                    float ux, uz;
                    if (d > 1e-4f)
                    {
                        ux = dx / d;
                        uz = dz / d;
                    }
                    else
                    {
                        float plen = (float)Math.Sqrt(preferDirFromOriginX * preferDirFromOriginX + preferDirFromOriginZ * preferDirFromOriginZ);
                        if (plen > 1e-4f)
                        {
                            ux = preferDirFromOriginX / plen;
                            uz = preferDirFromOriginZ / plen;
                        }
                        else
                        {
                            ux = 0f;
                            uz = 1f;
                        }
                    }

                    ptX = b.XNm + ux * (effR + DetourClearanceBufferNm);
                    ptZ = b.ZNm + uz * (effR + DetourClearanceBufferNm);
                }

                if (!anyInside)
                    break;
            }

            return moved;
        }

        /// <summary>
        /// Computes a safe standoff release distance from the target without falling back blindly
        /// to vanilla's 25 nmi + 1 nmi overflight.
        /// </summary>
        public static float ComputeStandoffReleaseDistanceNm(
            float maxWeaponRangeNm,
            float maxSamCoveringTargetNm,
            bool isStandoffHighProfile,
            float marginNm = DefaultThreatMarginNm)
        {
            float wep = SanitizeNonNegative(maxWeaponRangeNm);
            float sam = SanitizeNonNegative(maxSamCoveringTargetNm);
            float safeMargin = IsFinite(marginNm) && marginNm >= 0f ? marginNm : DefaultThreatMarginNm;

            if (wep <= 0f)
                return sam > 0f ? sam + safeMargin : 25f;

            if (isStandoffHighProfile && sam > 0f && wep > sam + DefaultStandoffBufferNm)
            {
                // Stay comfortably outside the SAM envelope + margin AND near optimal standoff
                // release (~88% of max range) so long-range cruise missiles never fly 40-60 nmi
                // needlessly deeper inside their own weapon envelope or waste round-trip fuel.
                float outsideSam = sam + safeMargin;
                float preferredStandoff = Math.Max(outsideSam, wep * 0.88f);
                return Math.Clamp(preferredStandoff, wep * 0.82f, wep * 0.94f);
            }

            if (wep > 30f)
                return Math.Max(20f, wep * 0.88f);

            return Math.Max(4f, wep * 0.85f);
        }

        /// <summary>
        /// Computes a threat-aware turn-away retreat vector (heading in degrees) after weapon release,
        /// preferring a turn away from the target/threat cluster rather than straight over the target.
        /// </summary>
        public static float ComputeTurnAwayHeadingDeg(
            float inboundHeadingDeg,
            float unitToThreatBearingDeg,
            float sidePreferenceSign)
        {
            float inbound = Wrap360(IsFinite(inboundHeadingDeg) ? inboundHeadingDeg : 0f);
            float threatBrg = Wrap360(IsFinite(unitToThreatBearingDeg) ? unitToThreatBearingDeg : inbound);
            float away = Wrap360(threatBrg + 180f);
            float sign = sidePreferenceSign < 0f ? -1f : 1f;
            // Slight 25-degree crank off dead-astern to open distance laterally while breaking radar geometry.
            return Wrap360(away + sign * 25f);
        }

        /// <summary>
        /// Strict EMCON gate for penetrating/standoff strikers in MissileAttack:
        /// keep active surface-search radars OFF when outside weapon release range OR when
        /// already holding a valid Link/ESM/plotted track (error &lt;= 20 nmi) inside an active SAM envelope.
        /// </summary>
        public static bool ShouldKeepStrikerRadarSilent(
            float distToTargetNm,
            float maxWeaponRangeNm,
            bool hasValidPlottedTrack,
            float plottedTrackErrorNm,
            bool insideKnownSamEnvelope)
        {
            float dist = SanitizeNonNegative(distToTargetNm);
            float wep = SanitizeNonNegative(maxWeaponRangeNm);
            float searchWindowNm = Math.Max(DefaultRadarSearchMinRangeNm, wep + 2f);

            if (dist > searchWindowNm)
                return true;

            bool usableTrack = hasValidPlottedTrack &&
                               IsFinite(plottedTrackErrorNm) &&
                               plottedTrackErrorNm >= 0f &&
                               plottedTrackErrorNm <= ValidTrackMaxErrorNm;

            if (usableTrack)
                return true;

            if (insideKnownSamEnvelope && dist > Math.Max(15f, wep))
                return true;

            return false;
        }

        /// <summary>
        /// Evaluates TOT speed pacing and airborne IP hold outside known SAM bubbles (+ margin).
        /// </summary>
        public static TotPacingCommand EvaluateTotPacing(
            float remainingDistToReleaseNm,
            double nowSec,
            double targetReleaseTimeSec,
            float cruiseSpeedKt,
            float clearanceOutsideNearestSamNm,
            bool hasKnownSamThreat,
            float ipHoldMarginNm = DefaultThreatMarginNm)
        {
            float dist = SanitizeNonNegative(remainingDistToReleaseNm);
            float cruise = IsFinite(cruiseSpeedKt) && cruiseSpeedKt > 50f ? cruiseSpeedKt : 420f;
            if (!IsFinite(nowSec) || !IsFinite(targetReleaseTimeSec) || targetReleaseTimeSec <= 0.0)
                return TotPacingCommand.Cruise;

            double timeRemainingSec = targetReleaseTimeSec - nowSec;
            if (timeRemainingSec <= 15.0)
                return dist > 20f ? TotPacingCommand.Max : TotPacingCommand.Fast;

            double reqSpeedKt = (dist / timeRemainingSec) * 3600.0;
            double ratio = reqSpeedKt / cruise;

            float safeMargin = IsFinite(ipHoldMarginNm) && ipHoldMarginNm >= 0f ? ipHoldMarginNm : DefaultThreatMarginNm;
            bool approachingSamEdge = hasKnownSamThreat &&
                                      IsFinite(clearanceOutsideNearestSamNm) &&
                                      clearanceOutsideNearestSamNm <= safeMargin + 12f;

            // If well ahead of schedule and approaching a SAM edge, hold at an IP outside the threat bubble.
            if (ratio < 0.72 && (approachingSamEdge || timeRemainingSec > 180.0 && dist <= 35f))
                return TotPacingCommand.HoldIp;

            if (ratio < 0.88)
                return TotPacingCommand.Loiter;
            if (ratio <= 1.08)
                return TotPacingCommand.Cruise;
            if (ratio <= 1.28)
                return TotPacingCommand.Fast;
            return TotPacingCommand.Max;
        }

        /// <summary>
        /// Gate for MissileAttack synchronized salvo release: holds launch until the package's
        /// release window opens, with a hard safety timeout so wings never hang indefinitely.
        /// </summary>
        public static bool ShouldHoldSalvoForTotWindow(
            double nowSec,
            double lockedTotSec,
            float weaponFlightSec,
            float releaseLeadWindowSec = 15f,
            float maxWaitPastTotSec = 300f)
        {
            if (!IsFinite(nowSec) || !IsFinite(lockedTotSec) || lockedTotSec <= 0.0)
                return false;

            float wepSec = SanitizeNonNegative(weaponFlightSec);
            float leadSec = IsFinite(releaseLeadWindowSec) && releaseLeadWindowSec >= 0f ? releaseLeadWindowSec : 15f;
            float maxPastSec = IsFinite(maxWaitPastTotSec) && maxWaitPastTotSec > 0f ? maxWaitPastTotSec : 300f;

            double scheduledReleaseSec = lockedTotSec - wepSec;
            if (nowSec >= scheduledReleaseSec - leadSec)
                return false;

            // Guard against stuck/late clocks where TOT was somehow way past or unreasonably far (> 45 min).
            if (nowSec > lockedTotSec + maxPastSec)
                return false;
            if (scheduledReleaseSec - nowSec > 2700.0)
                return false;

            return true;
        }

        /// <summary>
        /// Estimates average flight speed in knots from vanilla AmmunitionParameters speeds.
        /// Uses midpoint of max and terminal speed when both exist (e.g. Kh-22: (2400+1550)/2 = 1975 kt).
        /// </summary>
        public static float EstimateWeaponAverageSpeedKt(
            float maxVelocityKt,
            float terminalVelocityKt,
            float fallbackSpeedKt = 550f)
        {
            float fallback = IsFinite(fallbackSpeedKt) && fallbackSpeedKt > 50f ? fallbackSpeedKt : 550f;
            if (!IsFinite(maxVelocityKt) || maxVelocityKt <= 50f)
                return fallback;

            if (IsFinite(terminalVelocityKt) && terminalVelocityKt > 50f && maxVelocityKt >= terminalVelocityKt)
                return 0.5f * (maxVelocityKt + terminalVelocityKt);

            return maxVelocityKt * 0.85f;
        }

        private static float Distance(float ax, float az, float bx, float bz)
        {
            float dx = bx - ax;
            float dz = bz - az;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        private static float Wrap360(float deg)
        {
            float m = deg % 360f;
            return m < 0f ? m + 360f : m;
        }

        private static float SanitizeNonNegative(float value)
        {
            return (!IsFinite(value) || value < 0f) ? 0f : value;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
