using System;

namespace DynamicEwMod.UI
{
    internal static class EwWindowLayout
    {
        // Both windows are already clamped. Keep the older one stationary where possible.
        internal static bool Separate(float extent, float firstSize, float secondSize,
            ref float first, ref float second)
        {
            float spare = extent - firstSize - secondSize;
            if (spare < 0) return false;
            float gap = Math.Min(12f, spare);
            if (first + firstSize <= second || second + secondSize <= first) return true;
            if (first <= spare - gap)
                second = first + firstSize + gap;
            else if (first >= secondSize + gap)
                second = first - secondSize - gap;
            else if (first <= (extent - firstSize) / 2f)
            {
                first = spare - gap;
                second = extent - secondSize;
            }
            else
            {
                first = secondSize + gap;
                second = 0;
            }
            return true;
        }
    }
}
