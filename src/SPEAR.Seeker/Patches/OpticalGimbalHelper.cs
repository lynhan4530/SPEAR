#nullable disable
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Shared gimbal stepping and blind ballistic coast/reacquire helper for TV/EO and Laser seekers.
    /// Reuses SPEAR.Core's SeekerKinematicsMath.StepLookDirection without peeking at undetected
    /// contacts or ground-truth targets while blind/coasting.
    /// </summary>
    internal static class OpticalGimbalHelper
    {
        internal static Vector3 StepLookDir(
            SeekerStateManager.OpticalWeaponRecord rec,
            WeaponBase ammoObj,
            in OpticalSeekerProfile profile,
            Vector3 seekerPos,
            ObjectBase activeLockedTarget,
            out bool gimbalLimited,
            out float offBoresightDeg)
        {
            Vector3 boreWorld = ammoObj.transform.forward;
            if (boreWorld.sqrMagnitude < 1e-6f)
                boreWorld = Vector3.forward;
            boreWorld.Normalize();

            double now = GameTime.missionElapsedTime;
            float dtSec = rec.LastGimbalUpdateTime > -100.0
                ? Mathf.Clamp((float)(now - rec.LastGimbalUpdateTime), 0f, 0.5f)
                : 0.05f;
            rec.LastGimbalUpdateTime = now;

            Vec3 boreVec = new Vec3(boreWorld.x, boreWorld.y, boreWorld.z);
            Vec3 curVec = rec.HasGimbalLookDir ? rec.GimbalLookDirUnit : boreVec;

            Vec3 desiredVec = curVec;
            gimbalLimited = false;
            offBoresightDeg = 0f;

            if (activeLockedTarget != null && !rec.Coasting)
            {
                // Cue strictly onto an actively tracked target (never undetected _potentialContacts or ground truth).
                Vector3 toCue = activeLockedTarget.getUnityPosition() - seekerPos;
                if (toCue.sqrMagnitude > 1e-4f)
                {
                    Vector3 desWorld = toCue.normalized;
                    offBoresightDeg = Vector3.Angle(boreWorld, desWorld);
                    gimbalLimited = offBoresightDeg > profile.EffectiveGimbalHalfDeg;
                    desiredVec = new Vec3(desWorld.x, desWorld.y, desWorld.z);
                }
            }
            else if (!rec.Coasting)
            {
                // Unlocked and not coasting: return smoothly toward nose boresight.
                desiredVec = boreVec;
            }
            else
            {
                // Blind coasting: hold last world look vector, clamped to gimbal cone.
                float cosCur = Mathf.Clamp(Vec3.Dot(boreVec, curVec), -1f, 1f);
                offBoresightDeg = Mathf.Acos(cosCur) * Mathf.Rad2Deg;
                gimbalLimited = offBoresightDeg > profile.EffectiveGimbalHalfDeg;
            }

            float slewDegPerSec = OpticalSeekerPhysicsMath.ResolveOpticalSlewRateDegPerSec(in profile);
            Vec3 nextVec = SeekerKinematicsMath.StepLookDirection(
                in curVec, in desiredVec, in boreVec, slewDegPerSec, profile.EffectiveGimbalHalfDeg, dtSec);

            rec.GimbalLookDirUnit = nextVec;
            rec.HasGimbalLookDir = true;
            rec.OffBoresightDeg = offBoresightDeg;

            bool wasGimbalLimited = rec.GimbalLimited;
            rec.GimbalLimited = gimbalLimited;
            if (gimbalLimited && !wasGimbalLimited)
                SeekerStateManager.OpticalGimbalLimitEvents++;

            return new Vector3(nextVec.X, nextVec.Y, nextVec.Z);
        }

        internal static OpticalStatusFlags UpdateCoastAndReacquire(
            SeekerStateManager.OpticalWeaponRecord rec,
            in OpticalSeekerProfile profile,
            bool hasFreshLock,
            out bool allowCoastHold)
        {
            double now = GameTime.missionElapsedTime;
            OpticalStatusFlags extraFlags = OpticalStatusFlags.None;
            allowCoastHold = false;

            if (hasFreshLock)
            {
                if (rec.Coasting)
                {
                    rec.Coasting = false;
                    rec.CoastStartTime = -1000.0;
                    rec.LastReacquireTime = now;
                    SeekerStateManager.OpticalReacquireEvents++;
                }
                rec.HadPreviousLock = true;
                if ((now - rec.LastReacquireTime) < 2.0)
                    extraFlags |= OpticalStatusFlags.Reacquired;
                return extraFlags;
            }

            // No fresh lock this tick: coast blindly up to seeker coast window if previously locked.
            if (rec.HadPreviousLock)
            {
                float maxCoastSec = OpticalSeekerPhysicsMath.ResolveOpticalCoastWindowSec(in profile);
                if (!rec.Coasting)
                {
                    rec.Coasting = true;
                    rec.CoastStartTime = now;
                    SeekerStateManager.OpticalCoastEvents++;
                }

                float elapsed = (float)(now - rec.CoastStartTime);
                if (elapsed <= maxCoastSec)
                {
                    allowCoastHold = true;
                    extraFlags |= OpticalStatusFlags.Coasting;
                }
                else
                {
                    // Coast expired: clear Coasting cleanly so diagnostics show BLOCKED/ballistic, not stuck COASTING.
                    rec.Coasting = false;
                    rec.CoastStartTime = -1000.0;
                    rec.HadPreviousLock = false;
                }
            }

            return extraFlags;
        }
    }
}
