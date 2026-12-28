#nullable disable
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;

namespace SPEAR.CIC
{
    /// <summary>
    /// Zero-allocation read-only query exposing combined air + surface CIC orient queue load.
    /// </summary>
    internal static class CicStateQuery
    {
        private static readonly AccessTools.FieldRef<AI, HashSet<int>> RefOrientQueued =
            AccessTools.FieldRefAccess<AI, HashSet<int>>("_orientQueued");

        internal static bool TryGetOrientLoad(
            ObjectBase host,
            out int airActive,
            out int airQueued,
            out int surfaceActive,
            out int surfaceQueued)
        {
            airActive = 0;
            airQueued = 0;
            surfaceActive = 0;
            surfaceQueued = 0;

            if (host == null)
                return false;

            bool hasAny = false;
            AI ai = host._ai;
            if (ai != null && ai._objectsBeingProcessed != null)
            {
                int totalAir = ai._objectsBeingProcessed.Count;
                int queuedAir = RefOrientQueued != null ? RefOrientQueued(ai)?.Count ?? 0 : 0;
                if (queuedAir > totalAir) queuedAir = totalAir;
                airQueued = queuedAir;
                airActive = totalAir - queuedAir;
                hasAny = true;
            }

            if (CicSurfaceOrientLane.TryGetCounts(host, out surfaceActive, out surfaceQueued))
                hasAny = true;

            return hasAny;
        }
    }
}
