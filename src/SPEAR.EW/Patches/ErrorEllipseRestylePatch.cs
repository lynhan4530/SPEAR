#nullable disable
using DynamicEwMod.UI;
using HarmonyLib;
using MapControl;
using SeaPower;
using SeapowerUI;

namespace DynamicEwMod.Patches
{
    /// <summary>
    /// Selectively restyles vanilla's yellow ErrorEllipseViewModel when SPEAR has an active
    /// triangulation overlay fix for that same contact. Leaves sonar TMA, non-EW tracks,
    /// RollingReplayMapRecorder, AI, and BombingRun completely untouched.
    /// </summary>
    [HarmonyPatch(typeof(ErrorEllipseViewModel), "Render")]
    internal static class ErrorEllipseRestylePatch
    {
        private static readonly AccessTools.FieldRef<ErrorEllipseViewModel, Vehicle> RefBasis =
            AccessTools.FieldRefAccess<ErrorEllipseViewModel, Vehicle>("Basis");
        private static readonly AccessTools.FieldRef<ErrorEllipseViewModel, byte> RefGizmoLayer =
            AccessTools.FieldRefAccess<ErrorEllipseViewModel, byte>("_gizmoLayer");
        private static readonly AccessTools.FieldRef<ErrorEllipseViewModel, EllipseGeometry?> RefGeometry =
            AccessTools.FieldRefAccess<ErrorEllipseViewModel, EllipseGeometry?>("_geometry");

        private static bool Prefix(ErrorEllipseViewModel __instance, MapRenderContext ctx)
        {
            if (__instance == null || ctx == null || RefBasis == null || RefGizmoLayer == null || RefGeometry == null)
                return true;

            Vehicle basis = RefBasis(__instance);
            ObjectBase host = basis?.Object;
            if (host == null || host.IsDestroyed || basis.ReportingSide != Globals._playerTaskforce)
                return true;

            if (!EwTriangulationEllipseStyle.TryGetStyle(host.UniqueID, out MapStroke stroke, out MapFill fill))
                return true;

            EllipseGeometry? geom = RefGeometry(__instance);
            MapSlot slot = ctx.Ellipse(128)
                .GizmoLayer(RefGizmoLayer(__instance))
                .Stroke(in stroke)
                .Fill(in fill)
                .Visible(geom.HasValue);

            if (geom.HasValue)
            {
                EllipseGeometry g = geom.Value;
                slot.Geometry(in g);
            }

            return false;
        }
    }
}
