using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace SPEAR.Core
{
    public enum AntennaKind
    {
        Unknown,
        Mechanical,
        ElectronicallySteered
    }

    /// <summary>
    /// Stores resolved game metadata for one loaded content set. The game adapter
    /// populates the catalog on the main thread and replaces it when content reloads.
    /// </summary>
    public sealed class SensorCatalog
    {
        private readonly Dictionary<object, AntennaKind> _antennas =
            new Dictionary<object, AntennaKind>(DefinitionComparer.Instance);

        private readonly Dictionary<object, RfSeekerProfile> _rfSeekerProfiles =
            new Dictionary<object, RfSeekerProfile>(DefinitionComparer.Instance);

        public void SetAntennaKind(object definition, AntennaKind antenna)
        {
            _antennas[definition] = antenna;
        }

        public AntennaKind GetAntennaKind(object? definition)
        {
            return definition != null && _antennas.TryGetValue(definition, out AntennaKind antenna)
                ? antenna
                : AntennaKind.Unknown;
        }

        public void SetRfSeekerProfile(object definition, RfSeekerProfile profile)
        {
            _rfSeekerProfiles[definition] = profile;
            _antennas[definition] = profile.Antenna;
        }

        public bool TryGetRfSeekerProfile(object? definition, out RfSeekerProfile profile)
        {
            if (definition != null && _rfSeekerProfiles.TryGetValue(definition, out profile))
                return true;

            profile = default;
            return false;
        }

        /// <summary>Release all definition references when the content set changes.</summary>
        public void Clear()
        {
            _antennas.Clear();
            _rfSeekerProfiles.Clear();
        }

        private sealed class DefinitionComparer : IEqualityComparer<object>
        {
            internal static readonly DefinitionComparer Instance = new DefinitionComparer();

            bool IEqualityComparer<object>.Equals(object? left, object? right)
            {
                return ReferenceEquals(left, right);
            }

            int IEqualityComparer<object>.GetHashCode(object definition)
            {
                return RuntimeHelpers.GetHashCode(definition);
            }
        }
    }
}
