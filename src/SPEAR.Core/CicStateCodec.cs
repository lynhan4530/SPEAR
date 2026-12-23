using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SPEAR.Core
{
    public readonly struct CicSavedOrientEntry
    {
        public int TargetUid { get; }
        public float ElapsedSeconds { get; }
        public float CostSeconds { get; }
        public bool Queued { get; }

        public CicSavedOrientEntry(int targetUid, float elapsedSeconds, float costSeconds, bool queued)
        {
            TargetUid = targetUid;
            ElapsedSeconds = elapsedSeconds;
            CostSeconds = costSeconds;
            Queued = queued;
        }
    }

    public readonly struct CicSavedAgeEntry
    {
        public int TargetUid { get; }
        public float AgeSeconds { get; }

        public CicSavedAgeEntry(int targetUid, float ageSeconds)
        {
            TargetUid = targetUid;
            AgeSeconds = ageSeconds;
        }
    }

    /// <summary>
    /// Pure, locale-invariant codec for persisting CIC processed contacts, active orient queues,
    /// and recent contact history as compact INI key values.
    /// Stores elapsed ages rather than raw mission timestamps so reloads are immune to clock offsets.
    /// </summary>
    public static class CicStateCodec
    {
        public const float MaxSavedAgeSeconds = 300f;
        public const float MaxSavedDurationSeconds = 3600f;

        public static string FormatIntList(IReadOnlyList<int> ids)
        {
            if (ids == null || ids.Count == 0)
                return string.Empty;

            var sb = new StringBuilder(ids.Count * 6);
            for (int i = 0; i < ids.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(ids[i].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static void ParseIntList(string? raw, List<int> destination)
        {
            destination.Clear();
            if (string.IsNullOrWhiteSpace(raw))
                return;

            int len = raw!.Length;
            int start = 0;
            while (start < len)
            {
                int comma = raw.IndexOf(',', start);
                int end = comma < 0 ? len : comma;
                if (TryParseIntSpan(raw, start, end, out int value) && !destination.Contains(value))
                    destination.Add(value);

                if (comma < 0)
                    break;
                start = comma + 1;
            }
        }

        public static string FormatOrientEntries(IReadOnlyList<CicSavedOrientEntry> entries)
        {
            if (entries == null || entries.Count == 0)
                return string.Empty;

            var sb = new StringBuilder(entries.Count * 20);
            bool first = true;
            for (int i = 0; i < entries.Count; i++)
            {
                CicSavedOrientEntry e = entries[i];
                float elapsed = SanitizeDuration(e.ElapsedSeconds, MaxSavedDurationSeconds);
                float cost = SanitizeDuration(e.CostSeconds, MaxSavedDurationSeconds);
                if (!first) sb.Append(';');
                first = false;
                sb.Append(e.TargetUid.ToString(CultureInfo.InvariantCulture));
                sb.Append(':');
                sb.Append(elapsed.ToString("0.###", CultureInfo.InvariantCulture));
                sb.Append(':');
                sb.Append(cost.ToString("0.###", CultureInfo.InvariantCulture));
                sb.Append(':');
                sb.Append(e.Queued ? '1' : '0');
            }
            return sb.ToString();
        }

        public static void ParseOrientEntries(string? raw, List<CicSavedOrientEntry> destination)
        {
            destination.Clear();
            if (string.IsNullOrWhiteSpace(raw))
                return;

            string[] items = raw!.Split(';');
            for (int i = 0; i < items.Length; i++)
            {
                string item = items[i].Trim();
                if (item.Length == 0)
                    continue;

                string[] parts = item.Split(':');
                if (parts.Length != 4)
                    continue;

                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int uid))
                    continue;
                if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float elapsed)
                    || float.IsNaN(elapsed) || float.IsInfinity(elapsed) || elapsed < 0f)
                    continue;
                if (!float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float cost)
                    || float.IsNaN(cost) || float.IsInfinity(cost) || cost < 0f)
                    continue;

                bool queued = parts[3] == "1";
                elapsed = Math.Min(elapsed, MaxSavedDurationSeconds);
                cost = Math.Min(cost, MaxSavedDurationSeconds);
                if (!ContainsUid(destination, uid))
                    destination.Add(new CicSavedOrientEntry(uid, elapsed, cost, queued));
            }
        }

        public static string FormatAgeEntries(IReadOnlyList<CicSavedAgeEntry> entries)
        {
            if (entries == null || entries.Count == 0)
                return string.Empty;

            var sb = new StringBuilder(entries.Count * 14);
            bool first = true;
            for (int i = 0; i < entries.Count; i++)
            {
                CicSavedAgeEntry e = entries[i];
                if (float.IsNaN(e.AgeSeconds) || float.IsInfinity(e.AgeSeconds) || e.AgeSeconds < 0f || e.AgeSeconds > MaxSavedAgeSeconds)
                    continue;

                if (!first) sb.Append(';');
                first = false;
                sb.Append(e.TargetUid.ToString(CultureInfo.InvariantCulture));
                sb.Append(':');
                sb.Append(e.AgeSeconds.ToString("0.###", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static void ParseAgeEntries(string? raw, List<CicSavedAgeEntry> destination)
        {
            destination.Clear();
            if (string.IsNullOrWhiteSpace(raw))
                return;

            string[] items = raw!.Split(';');
            for (int i = 0; i < items.Length; i++)
            {
                string item = items[i].Trim();
                if (item.Length == 0)
                    continue;

                string[] parts = item.Split(':');
                if (parts.Length != 2)
                    continue;

                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int uid))
                    continue;
                if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float age)
                    || float.IsNaN(age) || float.IsInfinity(age) || age < 0f || age > MaxSavedAgeSeconds)
                    continue;

                if (!ContainsUid(destination, uid))
                    destination.Add(new CicSavedAgeEntry(uid, age));
            }
        }

        private static float SanitizeDuration(float value, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
                return 0f;
            return Math.Min(value, max);
        }

        private static bool TryParseIntSpan(string raw, int start, int end, out int value)
        {
            while (start < end && char.IsWhiteSpace(raw[start])) start++;
            while (end > start && char.IsWhiteSpace(raw[end - 1])) end--;
            if (start >= end)
            {
                value = 0;
                return false;
            }
            return int.TryParse(raw.Substring(start, end - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool ContainsUid(List<CicSavedOrientEntry> list, int uid)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].TargetUid == uid) return true;
            return false;
        }

        private static bool ContainsUid(List<CicSavedAgeEntry> list, int uid)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].TargetUid == uid) return true;
            return false;
        }
    }
}
