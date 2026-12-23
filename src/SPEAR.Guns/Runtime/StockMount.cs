using System;
using System.IO;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;

namespace SPEAR.Guns
{
    internal static class StockMount
    {
        // Read the unmerged stock section once per system, outside the firing loop.
        private delegate IReadOnlyDictionary<string, string> SectionReader(string file, string section);
        private static readonly SectionReader ReadStock = (SectionReader)AccessTools.Method(typeof(IniHandler),
            "ReadOwnSection", new[] { typeof(string), typeof(string) }).CreateDelegate(typeof(SectionReader));
        private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Stock = new();

        internal static bool SameSection(IReadOnlyDictionary<string, string>? stock,
            IReadOnlyDictionary<string, string>? effective)
        {
            if (stock == null || effective == null || stock.Count == 0 || stock.Count != effective.Count) return false;
            foreach (var pair in stock)
                if (!effective.TryGetValue(pair.Key, out var value) || value != pair.Value) return false;
            return true;
        }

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
                !Original(files, root, "ammunition/" + ap._ammunitionFileName + ".ini")) return false;
            // Other mods (including US Naval Aviation) contribute unrelated weapons to the virtual table.
            // Match the complete effective section, including unrecognized keys, rather than its file name.
            string section = gun._systemName;
            if (!Stock.TryGetValue(section, out var original))
            {
                original = ReadStock(Path.Combine(root, "systems", "weapons.ini"), section);
                if (original == null) return false;
                Stock.Add(section, original);
            }
            var table = Utils.openVirtualIniFile("systems", "weapons", "weapons");
            return SameSection(original, table?.GetSectionKeyValues(section));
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
