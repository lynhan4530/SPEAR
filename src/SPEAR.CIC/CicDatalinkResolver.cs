#nullable disable
using SeaPower;
using SPEAR.CEC;
using SPEAR.Core;

namespace SPEAR.CIC
{
    /// <summary>
    /// Single C# source of truth for CIC datalink capability, battle-damage degradation,
    /// and broadcast eligibility. Reads SPEAR.CEC profiles and live radar-damage state directly.
    /// Zero allocations on the hot path.
    /// </summary>
    public static class CicDatalinkResolver
    {
        public static CicDatalinkDecision Resolve(ObjectBase unit)
        {
            if (unit == null)
                return new CicDatalinkDecision(CicDatalinkMath.StandaloneTier, CicDatalinkRole.Offline, canSend: false);

            var obp = unit._obp;
            bool hasCecProfile = false;
            int cecTierValue = 0;
            bool offline = false;
            bool reduced = false;
            int delaySeconds = 0;

            if (CecPlugin.IsLoaded)
            {
                if (obp != null && !string.IsNullOrEmpty(obp._objectIniName))
                {
                    string key = CecCapability.NormalizeRadarKey(obp._objectIniName);
                    if (CecExternalProfileLoader.TryGetPlatformProfile(key, out PlatformProfile profile) && profile != null)
                    {
                        hasCecProfile = true;
                        cecTierValue = (int)profile.CecTier;
                    }
                }

                CecAvailability state = CecModuleSimulation.GetState(unit);
                offline = state.Offline;
                reduced = state.Reduced;
                delaySeconds = state.Delay;
            }

            int authoredTier = obp != null ? obp._datalinkTier : -1;
            int serviceYear = obp != null ? obp._serviceEntryYear : 0;

            return CicDatalinkMath.Resolve(
                hasCecProfile,
                cecTierValue,
                offline,
                reduced,
                delaySeconds,
                authoredTier,
                serviceYear);
        }

        public static int GetEffectiveDatalinkTier(ObjectBase unit)
        {
            return Resolve(unit).ReactionTier;
        }

        public static bool CanBroadcastTracks(ObjectBase unit)
        {
            return Resolve(unit).CanSend;
        }
    }
}
