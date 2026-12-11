using System;
using System.Collections.Generic;

namespace SPEAR.Core
{
    public enum HookStatus
    {
        Disabled,
        TargetUnavailable,
        ConflictingOwner,
        Ready
    }

    public static class HookActivation
    {
        /// <summary>
        /// Evaluates one game hook before registration. The host provides the owners
        /// observed on the exact method and the owners known to duplicate this effect.
        /// Call during setup or reconciliation, outside the simulation update loop.
        /// </summary>
        public static (HookStatus Status, string? ConflictingOwner) Evaluate(
            bool enabled,
            bool targetAvailable,
            IEnumerable<string> observedOwners,
            IReadOnlyCollection<string> conflictingOwners)
        {
            if (!enabled)
                return (HookStatus.Disabled, null);

            if (!targetAvailable)
                return (HookStatus.TargetUnavailable, null);

            foreach (string owner in observedOwners)
            {
                foreach (string conflict in conflictingOwners)
                {
                    if (string.Equals(owner, conflict, StringComparison.Ordinal))
                        return (HookStatus.ConflictingOwner, owner);
                }
            }

            return (HookStatus.Ready, null);
        }
    }
}
