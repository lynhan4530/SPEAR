#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using MapControl;
using SeapowerUI;

namespace DynamicEwMod.UI
{
    internal struct TriangulationEllipseStyleEntry
    {
        internal MapStroke Stroke;
        internal MapFill Fill;
        internal ErrorEllipseViewModel ViewModel;
        internal bool Expanded;
        internal TriangulationSourceKind SourceKind;
    }

    /// <summary>
    /// Tracks which player-held contacts currently have their vanilla yellow ErrorEllipseViewModel
    /// selectively restyled into SPEAR's emitter-type triangulation CEP ellipse (leaving passive
    /// sonar TMA and non-EW contacts untouched). Zero-allocation per rebuild after warm-up.
    /// </summary>
    internal static class EwTriangulationEllipseStyle
    {
        private static readonly Dictionary<int, TriangulationEllipseStyleEntry> _active =
            new Dictionary<int, TriangulationEllipseStyleEntry>(32);
        private static readonly Dictionary<int, TriangulationEllipseStyleEntry> _next =
            new Dictionary<int, TriangulationEllipseStyleEntry>(32);
        private static readonly List<int> _removeScratch = new List<int>(32);
        private static readonly List<ErrorEllipseViewModel> _dirtyScratch = new List<ErrorEllipseViewModel>(32);

        internal static void BeginSync()
        {
            _next.Clear();
        }

        internal static void Register(
            int hostId,
            ErrorEllipseViewModel viewModel,
            in MapStroke stroke,
            in MapFill fill,
            bool expanded,
            TriangulationSourceKind sourceKind)
        {
            if (viewModel == null)
                return;

            _next[hostId] = new TriangulationEllipseStyleEntry
            {
                Stroke = stroke,
                Fill = fill,
                ViewModel = viewModel,
                Expanded = expanded,
                SourceKind = sourceKind
            };
        }

        internal static void CommitSync()
        {
            _removeScratch.Clear();
            _dirtyScratch.Clear();

            // Detect entries removed or changed in style / viewModel.
            foreach (var kvp in _active)
            {
                int hostId = kvp.Key;
                TriangulationEllipseStyleEntry oldEntry = kvp.Value;
                if (!_next.TryGetValue(hostId, out TriangulationEllipseStyleEntry newEntry))
                {
                    _removeScratch.Add(hostId);
                    if (oldEntry.ViewModel != null)
                        _dirtyScratch.Add(oldEntry.ViewModel);
                }
                else if (!ReferenceEquals(oldEntry.ViewModel, newEntry.ViewModel))
                {
                    if (oldEntry.ViewModel != null)
                        _dirtyScratch.Add(oldEntry.ViewModel);
                    if (newEntry.ViewModel != null)
                        _dirtyScratch.Add(newEntry.ViewModel);
                }
                else if (oldEntry.Expanded != newEntry.Expanded ||
                         oldEntry.SourceKind != newEntry.SourceKind ||
                         !oldEntry.Stroke.Equals(newEntry.Stroke) ||
                         !oldEntry.Fill.Equals(newEntry.Fill))
                {
                    if (newEntry.ViewModel != null)
                        _dirtyScratch.Add(newEntry.ViewModel);
                }
            }

            // Detect brand-new entries.
            foreach (var kvp in _next)
            {
                if (!_active.ContainsKey(kvp.Key) && kvp.Value.ViewModel != null)
                    _dirtyScratch.Add(kvp.Value.ViewModel);
            }

            for (int i = 0; i < _removeScratch.Count; i++)
                _active.Remove(_removeScratch[i]);

            foreach (var kvp in _next)
                _active[kvp.Key] = kvp.Value;

            _next.Clear();
            _removeScratch.Clear();

            for (int i = 0; i < _dirtyScratch.Count; i++)
                _dirtyScratch[i].MarkDirty();
            _dirtyScratch.Clear();
        }

        internal static bool TryGetStyle(int hostId, out MapStroke stroke, out MapFill fill)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableMapOverlay ||
                !EwConfig.EnableStrobeTriangulation || !EwConfig.MapShowTriangulationStrobes)
            {
                stroke = default;
                fill = default;
                return false;
            }

            if (_active.TryGetValue(hostId, out TriangulationEllipseStyleEntry entry))
            {
                stroke = entry.Stroke;
                fill = entry.Fill;
                return true;
            }

            stroke = default;
            fill = default;
            return false;
        }

        internal static void Reset()
        {
            _next.Clear();
            if (_active.Count == 0)
                return;

            _dirtyScratch.Clear();
            foreach (var kvp in _active)
            {
                if (kvp.Value.ViewModel != null)
                    _dirtyScratch.Add(kvp.Value.ViewModel);
            }
            _active.Clear();

            for (int i = 0; i < _dirtyScratch.Count; i++)
                _dirtyScratch[i].MarkDirty();
            _dirtyScratch.Clear();
        }
    }
}
