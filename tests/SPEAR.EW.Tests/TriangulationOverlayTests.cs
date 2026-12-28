using System;
using DynamicEwMod.UI;

namespace EwCalibrationTest
{
    internal static partial class Program
    {
        private static void CheckTriangulationOverlay()
        {
            // 1. FIX layer off always hides, even if contact is explicitly selected.
            var disabled = new TriangulationFilterInput
            {
                FixLayerEnabled = false,
                HideNeutralOrFriendly = true,
                HideRadarTracked = true,
                IsSelectedContact = true,
                SourceKind = TriangulationSourceKind.Jammer
            };
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in disabled) == TriangulationDisplayMode.Hidden,
                "TriOverlay.LayerOff", "FIX layer off must always suppress triangulation visuals");

            // 2. Neutral/friendly civilian contacts (e.g., IFF:CIV trawlers) are hidden by default.
            var civIdle = new TriangulationFilterInput
            {
                FixLayerEnabled = true,
                HideNeutralOrFriendly = true,
                HideRadarTracked = true,
                Relation = TriangulationRelation.Neutral,
                SourceKind = TriangulationSourceKind.RadarEsm
            };
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in civIdle) == TriangulationDisplayMode.Hidden,
                "TriOverlay.HideNeutral", "Neutral/CIV contact must be hidden when unselected");

            var friendlyIdle = civIdle;
            friendlyIdle.Relation = TriangulationRelation.Friendly;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in friendlyIdle) == TriangulationDisplayMode.Hidden,
                "TriOverlay.HideFriendly", "Friendly contact must be hidden when unselected");

            // 3. Explicitly clicking a neutral or radar-tracked contact expands its cross-fix geometry.
            var civSelected = civIdle;
            civSelected.HasSelectedContact = true;
            civSelected.IsSelectedContact = true;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in civSelected) == TriangulationDisplayMode.Expanded,
                "TriOverlay.SelectedNeutralExpands", "Explicitly selected contact must expand even if neutral");

            // 4. Active radar-tracked non-jammer hostile contacts are hidden when unselected.
            var radarTrackedHostile = new TriangulationFilterInput
            {
                FixLayerEnabled = true,
                HideNeutralOrFriendly = true,
                HideRadarTracked = true,
                Relation = TriangulationRelation.Hostile,
                HasActiveRadarTrack = true,
                SourceKind = TriangulationSourceKind.RadarEsm
            };
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in radarTrackedHostile) == TriangulationDisplayMode.Hidden,
                "TriOverlay.HideRadarTracked", "Already radar-tracked non-jamming contact must stay hidden");

            // 5. Active jammer stays visible even if radar-tracked (Option A: TicksAndCep when idle).
            var radarTrackedJammer = radarTrackedHostile;
            radarTrackedJammer.SourceKind = TriangulationSourceKind.Jammer;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in radarTrackedJammer) == TriangulationDisplayMode.TicksAndCep,
                "TriOverlay.JammerStaysVisible", "Active jammer must remain visible as TicksAndCep even when radar-tracked");

            // 6. Unknown bearing-only ESM and datalink relay show as TicksAndCep when idle.
            var esmOnly = new TriangulationFilterInput
            {
                FixLayerEnabled = true,
                HideNeutralOrFriendly = true,
                HideRadarTracked = true,
                Relation = TriangulationRelation.Unknown,
                HasActiveRadarTrack = false,
                SourceKind = TriangulationSourceKind.RadarEsm
            };
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in esmOnly) == TriangulationDisplayMode.TicksAndCep,
                "TriOverlay.EsmOnlyIdle", "Bearing-only ESM contact should render as TicksAndCep when idle");

            var relayOnly = esmOnly;
            relayOnly.SourceKind = TriangulationSourceKind.DatalinkRelay;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in relayOnly) == TriangulationDisplayMode.TicksAndCep,
                "TriOverlay.RelayIdle", "Datalink relay should render as TicksAndCep when idle");

            // 7. Friendly unit selection respects Ship / Group / Fleet scope.
            var linkedShip = esmOnly;
            linkedShip.HasSelectedFriendly = true;
            linkedShip.Scope = TriangulationScope.Ship;
            linkedShip.LinkedToSelectedFriendlyScope = true;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in linkedShip) == TriangulationDisplayMode.Expanded,
                "TriOverlay.ScopeShipLinked", "Linked fix must expand in Ship scope");

            var unlinkedShip = linkedShip;
            unlinkedShip.LinkedToSelectedFriendlyScope = false;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in unlinkedShip) == TriangulationDisplayMode.Hidden,
                "TriOverlay.ScopeShipUnlinked", "Unlinked fix must hide in Ship scope");

            var unlinkedGroup = unlinkedShip;
            unlinkedGroup.Scope = TriangulationScope.Group;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in unlinkedGroup) == TriangulationDisplayMode.Hidden,
                "TriOverlay.ScopeGroupUnlinked", "Unlinked fix must hide in Group scope");

            var unlinkedFleet = unlinkedShip;
            unlinkedFleet.Scope = TriangulationScope.Fleet;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in unlinkedFleet) == TriangulationDisplayMode.TicksAndCep,
                "TriOverlay.ScopeFleetUnlinked", "Unlinked high-value fix stays TicksAndCep in Fleet scope");

            // 8. Chord receiver expansion: selected contact expands all receivers; Ship/Group only scoped receivers.
            Assert(!TriangulationOverlayLogic.ShouldExpandChordForReceiver(in linkedShip, false) &&
                   TriangulationOverlayLogic.ShouldExpandChordForReceiver(in linkedShip, true),
                "TriOverlay.ChordScopeFilter", "Ship scope must expand chords only for scoped receivers");

            Assert(TriangulationOverlayLogic.ShouldExpandChordForReceiver(in civSelected, false),
                "TriOverlay.ChordSelectedContactAll", "Selected contact must expand chords for all contributing receivers");

            // 8b. Unselected high-value fixes stay calm (TicksAndCep) while another contact is selected,
            //     and explicit opt-in flags allow showing neutral/radar-tracked fixes when disabled.
            var otherContactSel = esmOnly;
            otherContactSel.HasSelectedContact = true;
            otherContactSel.IsSelectedContact = false;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in otherContactSel) == TriangulationDisplayMode.TicksAndCep,
                "TriOverlay.OtherContactCalm", "Unselected high-value fix must remain TicksAndCep while another contact is selected");

            var showCiv = civIdle;
            showCiv.HideNeutralOrFriendly = false;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in showCiv) == TriangulationDisplayMode.TicksAndCep,
                "TriOverlay.ShowNeutralOptIn", "Disabling HideNeutralOrFriendly allows neutral fix as TicksAndCep");

            var showRadar = radarTrackedHostile;
            showRadar.HideRadarTracked = false;
            Assert(TriangulationOverlayLogic.EvaluateDisplayMode(in showRadar) == TriangulationDisplayMode.TicksAndCep,
                "TriOverlay.ShowRadarOptIn", "Disabling HideRadarTracked allows radar-tracked fix as TicksAndCep");

            // 9. CEP clamping guards NaN, Inf, negative, huge GDOP, and enforces icon clearance floor.
            float minClearDeg = 0.05f;
            float nanCep = TriangulationOverlayLogic.ClampCepDisplayRadiusDeg(float.NaN, minClearDeg);
            float infCep = TriangulationOverlayLogic.ClampCepDisplayRadiusDeg(float.PositiveInfinity, minClearDeg);
            float negCep = TriangulationOverlayLogic.ClampCepDisplayRadiusDeg(-5f, minClearDeg);
            float hugeCep = TriangulationOverlayLogic.ClampCepDisplayRadiusDeg(200f, minClearDeg);
            float maxDeg = 18f * (1852f / 111120f);
            Assert(nanCep >= minClearDeg && infCep >= minClearDeg && negCep >= minClearDeg &&
                   Math.Abs(hugeCep - maxDeg) < 0.0005f,
                "TriOverlay.CepClamp", $"Unexpected CEP values: nan={nanCep} inf={infCep} neg={negCep} huge={hugeCep} max={maxDeg}");

            // 10. High-latitude bearing tick orientation (65°N) & antimeridian wrap.
            bool tickOk = TriangulationOverlayLogic.ComputeBearingTick(
                65.0, 179.5, 65.0, -179.5, 0.04, 0.06,
                out double tl0, out double to0, out double tl1, out double to1);
            Assert(tickOk && to1 > to0 && Math.Abs(tl1 - tl0) < 1e-6,
                "TriOverlay.TickAntimeridian", $"Expected eastward tick across dateline: ({tl0},{to0})->({tl1},{to1})");

            // Degenerate zero-distance and NaN ticks return false cleanly.
            Assert(!TriangulationOverlayLogic.ComputeBearingTick(60.0, 5.0, 60.0, 5.0, 0.02, 0.04, out _, out _, out _, out _) &&
                   !TriangulationOverlayLogic.ComputeBearingTick(double.NaN, 5.0, 61.0, 6.0, 0.02, 0.04, out _, out _, out _, out _),
                "TriOverlay.TickGuards", "Degenerate and NaN bearing ticks must return false");

            // 11. Tick must not overshoot receiver.
            bool closeOk = TriangulationOverlayLogic.ComputeBearingTick(
                60.0, 5.0, 60.05, 5.0, 0.01, 0.20,
                out _, out _, out double cl1, out _);
            Assert(closeOk && cl1 < 60.05,
                "TriOverlay.TickNoOvershoot", $"Tick must stop before receiver (cl1={cl1})");

            // 12. Corner brackets form square L-shapes with cosine-latitude compensation.
            bool brOk = TriangulationOverlayLogic.ComputeCornerBracket(
                60.0, 10.0, 0.05, 0.02, 1,
                out double bl0, out double bo0, out double bl1, out double bo1, out double bl2, out double bo2);
            double dLatArm = Math.Abs(bl1 - bl0);
            double dLonArmScaled = Math.Abs(bo2 - bo1) * Math.Cos(60.0 * Math.PI / 180.0);
            Assert(brOk && Math.Abs(dLatArm - dLonArmScaled) < 1e-6,
                "TriOverlay.BracketAspect", $"Corner bracket must be visually square at 60N (lat={dLatArm}, lon*cos={dLonArmScaled})");

            // 13. Hot-path zero-GC verification.
            double acc = 0.0;
            for (int i = 0; i < 16; i++)
            {
                var mode = TriangulationOverlayLogic.EvaluateDisplayMode(in esmOnly);
                if (TriangulationOverlayLogic.ComputeBearingTick(62.0, 4.0, 62.5, 5.0, 0.03, 0.05,
                    out double a, out double b, out double c, out double d))
                    acc += a + b + c + d + (int)mode;
            }
            long allocStart = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                var mode = TriangulationOverlayLogic.EvaluateDisplayMode(in esmOnly);
                if (TriangulationOverlayLogic.ComputeBearingTick(62.0, 4.0, 62.5, 5.0, 0.03, 0.05,
                    out double a, out double b, out double c, out double d))
                    acc += a + b + c + d + (int)mode;
            }
            long allocBytes = GC.GetAllocatedBytesForCurrentThread() - allocStart;
            Assert(allocBytes == 0 && acc > 0.0,
                "TriOverlay.ZeroGc", $"Expected 0 B allocated, got {allocBytes} B");
        }
    }
}
