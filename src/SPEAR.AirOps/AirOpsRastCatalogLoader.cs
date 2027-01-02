#nullable disable
using System;
using System.IO;
using System.Reflection;
using SPEAR.Core;

namespace SPEAR.AirOps
{
    /// <summary>
    /// Lazy-loads the embedded rast_recovery_catalog.csv once per process.
    /// </summary>
    internal static class AirOpsRastCatalogLoader
    {
        private const string ResourceName = "SPEAR.AirOps.Data.rast_recovery_catalog.csv";
        private static AirOpsRastCatalog _catalog;

        internal static AirOpsRastCatalog Catalog
        {
            get
            {
                if (_catalog != null)
                    return _catalog;

                try
                {
                    Assembly asm = typeof(AirOpsRastCatalogLoader).Assembly;
                    using (Stream stream = asm.GetManifestResourceStream(ResourceName))
                    {
                        if (stream == null)
                        {
                            AirOpsPlugin.Log?.LogError("[AirOps] Missing embedded resource: " + ResourceName);
                            _catalog = AirOpsRastCatalog.Empty;
                        }
                        else
                        {
                            using (var reader = new StreamReader(stream))
                            {
                                _catalog = AirOpsRastCatalog.LoadFromReader(reader);
                            }
                            AirOpsPlugin.Log?.LogInfo(
                                $"[AirOps] Loaded RAST catalog ({_catalog.ShipPatternCount} ship rules, {_catalog.HeloPatternCount} helo rules).");
                        }
                    }
                }
                catch (Exception ex)
                {
                    AirOpsPlugin.Log?.LogError("[AirOps] Failed to load RAST catalog: " + ex.Message);
                    _catalog = AirOpsRastCatalog.Empty;
                }

                return _catalog;
            }
        }
    }
}
