#nullable disable
using System;
using System.Reflection;
using BepInEx.Bootstrap;

namespace DynamicIrMod
{
    /// <summary>
    /// Detects whether ExtendedGuidance is loaded so DynamicIR yields flare
    /// probability adjustments to ExtendedGuidance's flare brightness/shape model.
    /// </summary>
    internal static class ExtendedGuidanceDetector
    {
        public static bool IsLoaded { get; private set; }

        public static void Refresh()
        {
            bool found = false;

            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    if (asm == null)
                        continue;

                    string name = asm.GetName().Name;
                    if (!string.IsNullOrEmpty(name) &&
                        name.IndexOf("ExtendedGuidance", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        found = true;
                        break;
                    }
                }
            }
            catch
            {
                // Ignore assembly inspection issues.
            }

            if (!found)
            {
                try
                {
                    foreach (var kv in Chainloader.PluginInfos)
                    {
                        if (!string.IsNullOrEmpty(kv.Key) &&
                            kv.Key.IndexOf("extendedguidance", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            found = true;
                            break;
                        }
                    }
                }
                catch
                {
                    // Ignore Chainloader inspection issues.
                }
            }

            IsLoaded = found;
        }
    }
}
