using System;
using System.IO;
using SeaPower;

namespace SPEAR.Guns
{
    internal static class StockMount
    {
        // Run at init only. Virtual weapons.ini can also include files from systems/weapons/.
        internal static bool Supported(WeaponSystemCIWS gun)
        {
            if (!(gun._baseObject is Vessel ship) || gun._ammoForEngage?._ap == null ||
                gun._vwp == null || gun._ciws == null) return false;
            var ap = gun._ammoForEngage._ap;
            var feed = gun._vwp._associatedMagazine;
            string hull = ship._obp._objectIniName;
            if (!CiwsFit.Matches(hull, gun._sectionName, gun._systemName, ap._ammunitionFileName,
                feed?._sectionName, gun._fireRatePerMinute, gun._vwp._maxAmmoCount, gun._rangingBurstRounds,
                gun._volleyMaxRounds, ap._muzzleVelocityInMeterPerSecond)) return false;

            bool original = VerifiedInputs(gun, hull, ap, feed);
            GunsPlugin.Log?.LogInfo($"[Guns] {hull}/{gun._sectionName} {gun._systemName} {ap._ammunitionFileName} " +
                (original ? "qualified" : "skipped (unverified feed, velocity or source)"));
            return original;
        }

        private static bool VerifiedInputs(WeaponSystemCIWS gun, string hull, AmmunitionParameters ap, WeaponMagazineSystem? feed)
        {
            if (feed == null ? gun.getOnWeaponAmmunition() != gun._ammoForEngage :
                feed._ammunitionList.Count != 1 || feed.getAmmunitionByIndex(0) != gun._ammoForEngage)
                return false;
            if (!(ap._muzzleVelocityInUnity > 0) || float.IsInfinity(ap._muzzleVelocityInUnity)) return false;

            var files = Singleton<FileManager>.Instance;
            string root = Path.Combine(Globals._streamingAssetsPath.FullName, "original");
            if (!Original(files, root, "vessels/" + hull + ".ini") ||
                !Original(files, root, "vessels/" + hull + "_variants.ini") ||
                !Original(files, root, "ammunition/" + ap._ammunitionFileName + ".ini") ||
                !Original(files, root, "systems/weapons.ini")) return false;
            foreach (var layer in files.Directories)
            {
                if (!layer.IsChecked || !layer.IsRootLayout) continue;
                string systems = Path.Combine(layer.DirectoryInfo.FullName, "systems");
                if (!SamePath(layer.DirectoryInfo.FullName, root) && File.Exists(Path.Combine(systems, "weapons.ini")))
                    return false;
                string folder = Path.Combine(systems, "weapons");
                if (Directory.Exists(folder) && Directory.GetFiles(folder, "*.ini").Length != 0) return false;
            }
            return true;
        }

        private static bool Original(FileManager files, string root, string relative)
        {
            string path = files.GetFile(relative);
            if (string.IsNullOrEmpty(path) || !SamePath(path, Path.Combine(root, relative))) return false;
            IniHandler.GetModifierFilePaths(path, out var extend, out var prepend);
            return extend.Count == 0 && prepend.Count == 0;
        }

        private static bool SamePath(string a, string b) =>
            string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase);
    }
}
