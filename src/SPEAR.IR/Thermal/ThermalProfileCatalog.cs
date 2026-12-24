#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.Thermal
{
    /// <summary>
    /// Pre-computes and caches per-unit TargetThermalProfile and per-sensor IrSensorProfile
    /// so hot detection loops perform zero string searches and zero allocations.
    /// </summary>
    internal static class ThermalProfileCatalog
    {
        private sealed class CachedSensorProfile
        {
            public readonly IrSensorProfile Profile;
            public CachedSensorProfile(IrSensorProfile profile) => Profile = profile;
        }

        private sealed class CachedSeekerProfile
        {
            public readonly IrSeekerProfile Profile;
            public CachedSeekerProfile(IrSeekerProfile profile) => Profile = profile;
        }

        private static readonly Dictionary<int, TargetThermalProfile> _unitProfiles =
            new Dictionary<int, TargetThermalProfile>(256);

        private static readonly ConditionalWeakTable<SensorSystemVisual, CachedSensorProfile> _sensorProfiles =
            new ConditionalWeakTable<SensorSystemVisual, CachedSensorProfile>();

        private static readonly ConditionalWeakTable<AmmunitionParameters, CachedSeekerProfile> _seekerProfiles =
            new ConditionalWeakTable<AmmunitionParameters, CachedSeekerProfile>();

        public static void ClearAll()
        {
            _unitProfiles.Clear();
            TargetThermalEngine.ClearAll();
        }

        public static void RemoveUnit(int uniqueId)
        {
            _unitProfiles.Remove(uniqueId);
            TargetThermalEngine.RemoveUnit(uniqueId);
        }

        public static bool IsCoveredTarget(ObjectBase obj)
        {
            if (obj == null)
                return false;

            if (obj._type == ObjectBase.ObjectType.Aircraft || obj is Missile)
                return true;

            if (!DynamicIrConfig.EnableVesselsAndHelos)
                return false;

            if (obj is Helicopter)
                return true;

            if (obj is Vessel || obj is Submarine)
                return !obj.isSubmerged();

            return false;
        }

        public static bool IsKnownInfraredSystem(SensorSystemVisual sensor)
        {
            if (sensor == null)
                return false;

            return IsKnownInfraredSystemName(
                sensor._systemName,
                sensor._systemType == BaseSystem.SystemType.SensorInfrared);
        }

        public static bool IsKnownInfraredSystemName(string sysName, bool isInfraredType)
        {
            if (isInfraredType)
                return true;

            if (string.IsNullOrWhiteSpace(sysName) || ContainsAny(sysName, "Laser"))
                return false;

            return ContainsAny(
                sysName,
                "oeps-27", "oeps-30", "oeps-35", "oeps29", "oeps-29",
                "ols-27", "ols-30", "ols-35", "ols27", "ols30", "ols35", "ols-m",
                "101ks", "eots", "eodas", "eord-31", "eord31",
                "aaq-40", "aaq-37", "aaq-33", "aaq-16", "aaq-14", "aaq-13", "aaq-6",
                "aas-33", "aas-36", "aas-38", "aas-44", "aar-54", "asq-228", "atflir",
                "tp-23", "tp-26", "flir", "pirate", "osf", "ofs", "skyward", "legion",
                "sniper", "litening", "damocles", "damoncles", "talios", "lantirn",
                "irsight", "tads", "pnvs", "eois", "eoms", "vampir", "irst",
                "mx-20", "safire", "a-10_ir", "solt-25_ir",
                "strix", "sea_owl", "osiris");
        }

        public static IrStealthTier ClassifyHelicopterTier(string iniName, string className, string objectName)
        {
            bool hasHirss = MatchesAny(iniName, className, objectName,
                "mh-60", "sh-60", "uh-60", "hh-60", "s-70",
                "mh60", "sh60", "uh60", "hh60", "s70",
                "ah-64", "ah-1w", "ah-1z", "uh-1y",
                "nh90", "nh-90", "sh90", "mrh90",
                "aw101", "merlin", "sh-101", "aw159", "wildcat",
                "tiger", "ec_665", "ec665", "ec_725", "ec725", "ah_mk_1",
                "ka-52", "mi-28", "z-10", "z-20", "sh-16", "kuh1",
                "v-22", "ch-53k", "ch-47f");
            return hasHirss ? IrStealthTier.HelicopterHirss : IrStealthTier.HelicopterStandard;
        }

        public static IrStealthTier ClassifyVesselTier(
            string iniName, string className, string objectName, bool isSub, VesselPlantClass plantClass)
        {
            bool isStealthHull = !isSub && MatchesAny(iniName, className, objectName,
                "zumwalt", "ddg-1000", "ddg_1000", "constellation", "ffg-62",
                "type_055", "055", "054b", "type_054", "type_052d", "type_056",
                "fremm", "aquitaine", "fdi", "ronarc", "la_fayette", "lafayette", "horizon", "orizzonte",
                "_ppa", "_ppx", "_ddx", "visby", "skjold", "type_45", "type45", "type_26", "hunter",
                "f124", "f125", "f126", "f127", "k130", "iver_huitfeldt", "huitfeldt", "_zeven",
                "bonifaz", "alvaro_bazan", "cristobal_colon", "hobart",
                "mogami", "new_ffm", "_asev", "dd_asahi", "_akizuki", "ddg_maya",
                "formidable", "tamandare", "kangding", "kuanghua6", "_anping",
                "gorshkov", "22350", "20380", "20385", "21631", "21956",
                "lcs", "independence", "freedom", "tuo_chiang", "tuojiang",
                "kdx-iii", "ddg-991", "ddg-995", "kddx", "ffg-818", "ffg-828", "ffx-batch");
            if (isStealthHull && plantClass != VesselPlantClass.NuclearOrElectric)
                return IrStealthTier.VesselStealthIr;
            if (isSub)
                return IrStealthTier.SubmarineSurfaced;
            if (plantClass == VesselPlantClass.NuclearOrElectric)
                return IrStealthTier.VesselNuclear;
            return IrStealthTier.VesselConventional;
        }

        public static IrStealthTier ClassifyAircraftTier(
            string iniName, string className, string objectName, bool isTurboprop)
        {
            if (isTurboprop)
                return IrStealthTier.TurbopropOrPiston;
            if (MatchesAny(iniName, className, objectName,
                "b-2", "b2_spirit", "b-21", "rq-170", "rq-180", "gj-11", "s-70", "okhotnik"))
                return IrStealthTier.FlyingWingDorsal;
            if (MatchesAny(iniName, className, objectName,
                "f-35", "f35", "f-22", "f22", "f-117", "f117",
                "j-20", "j20", "j-35", "j35", "fc-31", "j-50", "j50", "j-36", "j36",
                "kf-21", "kf21", "x-47", "mq-25"))
                return IrStealthTier.Stealth5thGen;
            if (MatchesAny(iniName, className, objectName,
                "su-57", "su57", "t-50", "rafale", "typhoon", "ef2000", "fa-18e", "fa-18f", "f-18e", "f-18f",
                "ea-18g", "gripen", "jas-39", "j-10c", "j10c", "j-16", "j16", "f-15ex", "f-15se", "f-15e_se"))
                return IrStealthTier.ReducedIr45Gen;
            return IrStealthTier.Standard4thGen;
        }

        public static void ClassifyIrSensorSpecs(
            string sysName,
            float maxRangeMultiplier,
            float lookDownMultiplier,
            out IrSensorBandClass band,
            out float mwirWeight,
            out float lwirWeight,
            out float sensitivity,
            out bool isMaws)
        {
            sysName = sysName ?? string.Empty;
            isMaws = false;

            if (ContainsAny(sysName, "AAR-54", "AAR54", "MAWS"))
            {
                band = IrSensorBandClass.EarlyMwir;
                mwirWeight = 0.90f;
                lwirWeight = 0.10f;
                sensitivity = 0.42f;
                isMaws = true;
                return;
            }
            if (ContainsAny(sysName, "EOIS"))
            {
                band = IrSensorBandClass.MidGenBalanced;
                mwirWeight = 0.65f;
                lwirWeight = 0.35f;
                sensitivity = 0.72f;
                return;
            }
            if (ContainsAny(sysName, "EORD-31", "EORD31"))
            {
                band = IrSensorBandClass.ModernDualBand;
                mwirWeight = 0.55f;
                lwirWeight = 0.45f;
                sensitivity = 1.05f;
                return;
            }
            if (ContainsAny(sysName,
                "EOTS", "AAQ-40", "EODAS", "AAQ-37", "101KS", "PIRATE", "OSF", "OFS",
                "SKYWARD", "LEGION", "3rd_Gen_FLIR", "VAMPIR", "SIRIUS", "GATEKEEPER",
                "EOMS_NG", "PASEO", "OAX3", "J-15_IRST", "J-16_IRST", "8TK_IRST", "OLS-M",
                "AAQ-33", "SNIPER", "ASQ-228", "ATFLIR", "TALIOS", "LITENING", "SAFIRE", "MX-20",
                "4th_Gen_FLIR", "eu_merlin_flir", "M-TADS", "MTADS"))
            {
                band = IrSensorBandClass.ModernDualBand;
                mwirWeight = 0.55f;
                lwirWeight = 0.45f;
                sensitivity = 1.00f;
                return;
            }
            if (ContainsAny(sysName, "OLS-35", "OEPS-35", "OLS35", "OEPS35"))
            {
                band = IrSensorBandClass.ModernDualBand;
                mwirWeight = 0.55f;
                lwirWeight = 0.45f;
                sensitivity = 0.98f;
                return;
            }
            if (ContainsAny(sysName,
                "OLS-30", "OEPS-30", "OLS30", "OEPS30", "OEPS29", "OEPS-29",
                "2nd_Gen_FLIR", "AAS-33", "AAS-38", "AAS-44", "AAQ-6", "AAQ-16",
                "AAQ-13", "AAQ-14", "LANTIRN", "DAMOCLES", "DAMONCLES", "EOMS",
                "MIRADOR", "MSP600", "VIGY", "YINGS-III", "A-10_IR", "SOLT-25_IR",
                "TADS", "PNVS", "STRIX", "OSIRIS", "SEA_OWL", "eu_lynx_flir",
                "FLIR-2000", "AdvancedOptics_FLIR"))
            {
                band = IrSensorBandClass.MidGenBalanced;
                mwirWeight = 0.68f;
                lwirWeight = 0.32f;
                sensitivity = 0.76f;
                return;
            }
            if (ContainsAny(sysName, "OLS-27", "OEPS-27", "OLS27", "OEPS27", "1st_Gen_FLIR", "AAS-21", "AAS-36"))
            {
                band = IrSensorBandClass.EarlyMwir;
                mwirWeight = 0.85f;
                lwirWeight = 0.15f;
                sensitivity = 0.60f;
                return;
            }
            if (ContainsAny(sysName, "TP-23", "TP-26", "IRSight"))
            {
                band = IrSensorBandClass.EarlyMwir;
                mwirWeight = 0.88f;
                lwirWeight = 0.12f;
                sensitivity = 0.52f;
                return;
            }

            float multNorm = Mathf.Clamp01((maxRangeMultiplier - 1.5f) / 2.0f);
            float ldNorm = Mathf.Clamp01(lookDownMultiplier);
            float genScore = 0.65f * multNorm + 0.35f * ldNorm;

            if (genScore >= 0.68f)
            {
                band = IrSensorBandClass.ModernDualBand;
                mwirWeight = 0.55f;
                lwirWeight = 0.45f;
                sensitivity = Mathf.Lerp(0.90f, 1.05f, (genScore - 0.68f) / 0.32f);
            }
            else if (genScore >= 0.35f)
            {
                band = IrSensorBandClass.MidGenBalanced;
                mwirWeight = 0.68f;
                lwirWeight = 0.32f;
                sensitivity = Mathf.Lerp(0.68f, 0.88f, (genScore - 0.35f) / 0.33f);
            }
            else
            {
                band = IrSensorBandClass.EarlyMwir;
                mwirWeight = 0.85f;
                lwirWeight = 0.15f;
                sensitivity = Mathf.Lerp(0.50f, 0.66f, genScore / 0.35f);
            }
        }

        public static TargetThermalProfile GetOrCreateUnitProfile(ObjectBase obj)
        {
            int uid = obj.UniqueID;
            if (_unitProfiles.TryGetValue(uid, out TargetThermalProfile cached))
                return cached;

            TargetThermalProfile created = BuildUnitProfile(obj);
            _unitProfiles[uid] = created;
            return created;
        }

        public static IrSensorProfile GetOrCreateSensorProfile(SensorSystemVisual sensor)
        {
            if (_sensorProfiles.TryGetValue(sensor, out CachedSensorProfile cached))
                return cached.Profile;

            IrSensorProfile created = BuildSensorProfile(sensor);
            _sensorProfiles.Add(sensor, new CachedSensorProfile(created));
            return created;
        }

        public static IrSeekerProfile GetOrCreateSeekerProfile(AmmunitionParameters ap)
        {
            if (ap == null)
                return new IrSeekerProfile(
                    IrSeekerGeneration.AllAspectCooledMwir,
                    0.80f, 0.20f, 0.55f, 1.85f,
                    hasPassiveRfAntiMissileMode: false,
                    sunCaptureConeDeg: 3.0f,
                    sunDwellSeconds: 0.70f,
                    sunResistanceFactor: 0.75f);

            if (_seekerProfiles.TryGetValue(ap, out CachedSeekerProfile cached))
                return cached.Profile;

            IrSeekerProfile created = BuildSeekerProfile(ap);
            _seekerProfiles.Add(ap, new CachedSeekerProfile(created));
            return created;
        }

        public static bool IsAirCapableMissile(AmmunitionParameters ap)
        {
            if (ap == null || ap._type != Ammunition.Type.Missile)
                return false;

            return ap._targetType == Ammunition.Target.AAW
                || (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW);
        }

        public static bool IsLoblAirIrMissile(AmmunitionParameters ap)
        {
            if (!IsAirCapableMissile(ap))
                return false;

            if (ap._guidanceType != AmmunitionParameters.GuidanceType.IRHoming)
                return false;

            if (!ap._targetRequired)
                return false;

            if (ap._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance)
                return false;

            return ap._seekerPassiveRange > 0f && ap._maxLaunchRangeInMiles <= 80f;
        }

        private static IrSeekerProfile BuildSeekerProfile(AmmunitionParameters ap)
        {
            string file = ap._ammunitionFileName ?? string.Empty;
            string nato = ap._natoDisplayedName ?? string.Empty;
            string native = ap._nativeDisplayedName ?? string.Empty;

            bool hasPassiveRfAntiMissile = MatchesAny(file, nato, native,
                "rim-116", "hq-10", "hq10", "fl-3000");

            if (ap._isRearAspectOnly)
            {
                return new IrSeekerProfile(
                    IrSeekerGeneration.RearAspectEarlyMwir,
                    mwirWeight: 0.94f,
                    lwirWeight: 0.06f,
                    backgroundRejection: 0.15f,
                    hotCapMultiplier: 1.65f,
                    hasPassiveRfAntiMissileMode: false,
                    sunCaptureConeDeg: 15.0f,
                    sunDwellSeconds: 0.30f,
                    sunResistanceFactor: 0.00f);
            }

            if (hasPassiveRfAntiMissile
                || ap._seekerGimbalFOV >= 140f
                || MatchesAny(file, nato, native,
                    "aim-9x", "aim9x", "iris-t", "irist", "aim-132", "asraam",
                    "python4", "python-4", "python5", "python-5", "pl-10", "pl10",
                    "mica", "9m100"))
            {
                return new IrSeekerProfile(
                    IrSeekerGeneration.ModernDualBandIir,
                    mwirWeight: 0.60f,
                    lwirWeight: 0.40f,
                    backgroundRejection: 0.85f,
                    hotCapMultiplier: 1.85f,
                    hasPassiveRfAntiMissileMode: hasPassiveRfAntiMissile,
                    sunCaptureConeDeg: 0.0f,
                    sunDwellSeconds: 0.0f,
                    sunResistanceFactor: 1.00f);
            }

            bool isIrccmGen3 = ap._antiChaffBonus >= 0.45f
                || MatchesAny(file, nato, native,
                    "aim-9m", "aim9m", "r-73", "aa-11", "r-27t", "r-27et", "aa-10",
                    "pl-8", "pl8", "python-3", "python3", "aam-3",
                    "magic_2", "magic-2", "magic2", "r-550_magic_2",
                    "stinger", "fim-92", "mistral", "igla", "9k38", "9m39", "sa-18", "sa-16", "sa-24");

            return new IrSeekerProfile(
                IrSeekerGeneration.AllAspectCooledMwir,
                mwirWeight: 0.80f,
                lwirWeight: 0.20f,
                backgroundRejection: 0.55f,
                hotCapMultiplier: 1.85f,
                hasPassiveRfAntiMissileMode: false,
                sunCaptureConeDeg: isIrccmGen3 ? 3.0f : 6.0f,
                sunDwellSeconds: isIrccmGen3 ? 0.70f : 0.50f,
                sunResistanceFactor: isIrccmGen3 ? 0.75f : 0.45f);
        }

        private static TargetThermalProfile BuildUnitProfile(ObjectBase obj)
        {
            if (obj is Aircraft aircraft)
                return BuildAircraftProfile(aircraft);

            if (obj is Missile missile)
                return BuildMissileProfile(missile);

            if (obj is Helicopter helo)
                return BuildHelicopterProfile(helo);

            if (obj is Vessel || obj is Submarine)
                return BuildVesselProfile(obj);

            return new TargetThermalProfile(
                IrStealthTier.VanillaFallback,
                1f, 1f, 1f, 1f, 1f,
                false, 1f, 1f, false, 1f, false, 1f, false);
        }

        private static TargetThermalProfile BuildHelicopterProfile(Helicopter helo)
        {
            string iniName = helo._obp != null ? (helo._obp._objectIniName ?? string.Empty) : string.Empty;
            string className = helo._obp != null ? (helo._obp._className ?? string.Empty) : string.Empty;
            string objectName = helo._obp != null ? (helo._obp._objectName ?? string.Empty) : string.Empty;

            float vidRangeNM = helo._sensorData != null
                ? Mathf.Max(1.5f, helo._sensorData.VisualIdentificationRange * ThermalPhysicsMath.UnityToNM)
                : 4.5f;
            float sizeFactor = Mathf.Clamp(vidRangeNM / 4.5f, 0.55f, 1.80f);

            IrStealthTier heloTier = ClassifyHelicopterTier(iniName, className, objectName);
            bool hasHirss = heloTier == IrStealthTier.HelicopterHirss;

            return new TargetThermalProfile(
                heloTier,
                noseShield: 1f,
                beamShield: 1f,
                tailDryShield: hasHirss ? 0.38f : 1.00f,
                abShield: 1f,
                skinEmissivity: hasHirss ? 0.78f : 1.00f,
                hasDorsalExhaust: false,
                engineScale: 1f,
                wetDryRatio: 1f,
                hasAfterburner: false,
                sizeFactor: sizeFactor,
                isStealthCruiseMissile: false,
                missileScale: 1f,
                isCovered: true);
        }

        private static TargetThermalProfile BuildVesselProfile(ObjectBase obj)
        {
            string iniName = obj._obp != null ? (obj._obp._objectIniName ?? string.Empty) : string.Empty;
            string className = obj._obp != null ? (obj._obp._className ?? string.Empty) : string.Empty;
            string objectName = obj._obp != null ? (obj._obp._objectName ?? string.Empty) : string.Empty;

            bool isSub = obj is Submarine;
            float vidRangeNM = obj._sensorData != null
                ? Mathf.Max(3.0f, obj._sensorData.VisualIdentificationRange * ThermalPhysicsMath.UnityToNM)
                : 12.0f;
            float sizeFactor = isSub
                ? Mathf.Clamp(vidRangeNM / 12.0f, 0.30f, 0.65f)
                : Mathf.Clamp(vidRangeNM / 12.0f, 0.35f, 2.20f);

            BaseSystem.PowerplantType rawPlant = BaseSystem.PowerplantType.None;
            if (obj._sensorData != null)
            {
                rawPlant = obj._sensorData._mainPlant != BaseSystem.PowerplantType.None
                    ? obj._sensorData._mainPlant
                    : obj._sensorData._auxPlant;
            }

            VesselPlantClass plantClass;
            float plantMwirFactor;
            switch (rawPlant)
            {
                case BaseSystem.PowerplantType.GasTurbine:
                    plantClass = VesselPlantClass.GasTurbine;
                    plantMwirFactor = 1.25f;
                    break;
                case BaseSystem.PowerplantType.Steam:
                    plantClass = VesselPlantClass.Steam;
                    plantMwirFactor = 1.05f;
                    break;
                case BaseSystem.PowerplantType.Diesel:
                    plantClass = VesselPlantClass.Diesel;
                    plantMwirFactor = 0.75f;
                    break;
                case BaseSystem.PowerplantType.Nuclear:
                case BaseSystem.PowerplantType.Electric:
                case BaseSystem.PowerplantType.AIP:
                    plantClass = VesselPlantClass.NuclearOrElectric;
                    plantMwirFactor = 0.22f;
                    break;
                default:
                    plantClass = VesselPlantClass.Unknown;
                    plantMwirFactor = 0.85f;
                    break;
            }

            IrStealthTier tier = ClassifyVesselTier(iniName, className, objectName, isSub, plantClass);
            float exhaustShield = tier == IrStealthTier.VesselStealthIr ? 0.38f
                : tier == IrStealthTier.SubmarineSurfaced ? 0.65f
                : 1.00f;
            float skinEmissivity = tier == IrStealthTier.VesselStealthIr ? 0.65f
                : tier == IrStealthTier.SubmarineSurfaced ? 0.75f
                : tier == IrStealthTier.VesselNuclear ? 0.95f
                : 1.00f;

            return new TargetThermalProfile(
                tier,
                noseShield: 1f,
                beamShield: 1f,
                tailDryShield: exhaustShield,
                abShield: 1f,
                skinEmissivity: skinEmissivity,
                hasDorsalExhaust: false,
                engineScale: 1f,
                wetDryRatio: 1f,
                hasAfterburner: false,
                sizeFactor: sizeFactor,
                isStealthCruiseMissile: false,
                missileScale: 1f,
                isCovered: true,
                plantClass: plantClass,
                plantMwirFactor: plantMwirFactor);
        }

        private static TargetThermalProfile BuildAircraftProfile(Aircraft aircraft)
        {
            AircraftParameters ap = aircraft.Ap;
            string iniName = aircraft._obp != null ? (aircraft._obp._objectIniName ?? string.Empty) : string.Empty;
            string className = aircraft._obp != null ? (aircraft._obp._className ?? string.Empty) : string.Empty;
            string objectName = aircraft._obp != null ? (aircraft._obp._objectName ?? string.Empty) : string.Empty;

            float vidRangeNM = aircraft._sensorData != null
                ? Mathf.Max(2.0f, aircraft._sensorData.VisualIdentificationRange * ThermalPhysicsMath.UnityToNM)
                : 6.0f;
            float sizeFactor = Mathf.Clamp(vidRangeNM / 6.0f, 0.45f, 2.20f);

            int engineCount = ap != null ? Mathf.Max(1, ap._engineCount) : 1;
            float dryN = ap != null ? Mathf.Max(1000f, ap._maxDryThrust) : 65000f;
            float wetN = ap != null ? ap._maxWetThrust : dryN;
            bool isTurboprop = ap != null && ap._engineType == EngineType.Turboprop;

            float totalDryN = engineCount * dryN;
            float engineScale = Mathf.Clamp(Mathf.Pow(totalDryN / 130000f, 0.75f), 0.15f, 3.50f);
            if (isTurboprop)
                engineScale *= 0.35f;

            bool hasAfterburner = !isTurboprop && ap != null && (ap._hasAfterburner || wetN > dryN * 1.05f);
            float wetDryRatio = hasAfterburner
                ? Mathf.Clamp(wetN / dryN, 1.25f, 1.85f)
                : 1.0f;

            if (isTurboprop)
            {
                return new TargetThermalProfile(
                    IrStealthTier.TurbopropOrPiston,
                    noseShield: 0.90f,
                    beamShield: 0.90f,
                    tailDryShield: 0.85f,
                    abShield: 1.00f,
                    skinEmissivity: 0.95f,
                    hasDorsalExhaust: false,
                    engineScale: engineScale,
                    wetDryRatio: 1.0f,
                    hasAfterburner: false,
                    sizeFactor: sizeFactor,
                    isStealthCruiseMissile: false,
                    missileScale: 1f,
                    isCovered: true);
            }

            if (MatchesAny(iniName, className, objectName,
                "b-2", "b2_spirit", "b-21", "rq-170", "rq-180", "gj-11", "s-70", "okhotnik"))
            {
                return new TargetThermalProfile(
                    IrStealthTier.FlyingWingDorsal,
                    noseShield: 0.020f,
                    beamShield: 0.024f,
                    tailDryShield: 0.030f,
                    abShield: 0.50f,
                    skinEmissivity: 0.14f,
                    hasDorsalExhaust: true,
                    engineScale: engineScale,
                    wetDryRatio: wetDryRatio,
                    hasAfterburner: hasAfterburner,
                    sizeFactor: sizeFactor,
                    isStealthCruiseMissile: false,
                    missileScale: 1f,
                    isCovered: true);
            }

            if (MatchesAny(iniName, className, objectName,
                "f-35", "f35", "f-22", "f22", "f-117", "f117",
                "j-20", "j20", "j-35", "j35", "fc-31", "j-50", "j50", "j-36", "j36",
                "kf-21", "kf21", "x-47", "mq-25"))
            {
                return new TargetThermalProfile(
                    IrStealthTier.Stealth5thGen,
                    noseShield: 0.28f,
                    beamShield: 0.40f,
                    tailDryShield: 0.42f,
                    abShield: 0.78f,
                    skinEmissivity: 0.62f,
                    hasDorsalExhaust: false,
                    engineScale: engineScale,
                    wetDryRatio: wetDryRatio,
                    hasAfterburner: hasAfterburner,
                    sizeFactor: sizeFactor,
                    isStealthCruiseMissile: false,
                    missileScale: 1f,
                    isCovered: true);
            }

            if (MatchesAny(iniName, className, objectName,
                "su-57", "su57", "t-50", "rafale", "typhoon", "ef2000", "fa-18e", "fa-18f", "f-18e", "f-18f",
                "ea-18g", "gripen", "jas-39", "j-10c", "j10c", "j-16", "j16", "f-15ex", "f-15se", "f-15e_se"))
            {
                return new TargetThermalProfile(
                    IrStealthTier.ReducedIr45Gen,
                    noseShield: 0.65f,
                    beamShield: 0.72f,
                    tailDryShield: 0.70f,
                    abShield: 0.85f,
                    skinEmissivity: 0.85f,
                    hasDorsalExhaust: false,
                    engineScale: engineScale,
                    wetDryRatio: wetDryRatio,
                    hasAfterburner: hasAfterburner,
                    sizeFactor: sizeFactor,
                    isStealthCruiseMissile: false,
                    missileScale: 1f,
                    isCovered: true);
            }

            return new TargetThermalProfile(
                IrStealthTier.Standard4thGen,
                noseShield: 1.00f,
                beamShield: 1.00f,
                tailDryShield: 1.00f,
                abShield: 1.00f,
                skinEmissivity: 1.00f,
                hasDorsalExhaust: false,
                engineScale: engineScale,
                wetDryRatio: wetDryRatio,
                hasAfterburner: hasAfterburner,
                sizeFactor: sizeFactor,
                isStealthCruiseMissile: false,
                missileScale: 1f,
                isCovered: true);
        }

        private static TargetThermalProfile BuildMissileProfile(Missile missile)
        {
            string iniName = missile._obp != null ? (missile._obp._objectIniName ?? string.Empty) : string.Empty;
            string className = missile._obp != null ? (missile._obp._className ?? string.Empty) : string.Empty;
            string objectName = missile._obp != null ? (missile._obp._objectName ?? string.Empty) : string.Empty;
            string ammoName = missile._ap != null ? (missile._ap._ammunitionFileName ?? string.Empty) : string.Empty;

            float vidRangeNM = missile._sensorData != null
                ? Mathf.Max(0.5f, missile._sensorData.VisualIdentificationRange * ThermalPhysicsMath.UnityToNM)
                : 2.0f;
            float sizeFactor = Mathf.Clamp(vidRangeNM / 8.0f, 0.12f, 0.55f);
            float missileScale = Mathf.Clamp(vidRangeNM / 2.5f, 0.65f, 1.80f);

            float maxVelKnots = missile._ap != null ? missile._ap._maxVelocityInKnots : 600f;
            float irSig = missile._sensorData != null ? missile._sensorData._irSignatureValue : 10f;

            bool isStealthCruise =
                (maxVelKnots <= 620f && irSig <= 0.15f)
                || MatchesAny(iniName, className, objectName,
                    "lrasm", "agm-158", "jassm", "storm_shadow", "scalp", "taurus", "jsm", "som-j")
                || ContainsAny(ammoName, "lrasm", "agm-158", "jassm", "storm_shadow", "scalp", "taurus", "jsm");

            return new TargetThermalProfile(
                isStealthCruise ? IrStealthTier.MissileStealthCruise : IrStealthTier.MissileStandard,
                1f, 1f, 1f, 1f, 1f,
                false, 1f, 1f, false,
                sizeFactor,
                isStealthCruise,
                missileScale,
                true);
        }

        private static IrSensorProfile BuildSensorProfile(SensorSystemVisual sensor)
        {
            string sysName = sensor._systemName ?? string.Empty;
            ClassifyIrSensorSpecs(
                sysName,
                sensor._maxRangeMultiplier,
                sensor._lookDownMultiplier,
                out IrSensorBandClass band,
                out float mwirWeight,
                out float lwirWeight,
                out float sensitivity,
                out bool isMaws);

            if (isMaws)
            {
                return new IrSensorProfile(
                    band,
                    mwirWeight,
                    lwirWeight,
                    sensitivity,
                    Mathf.Max(sensor.MaxRangeInMeters * Mathf.Max(1f, sensor._maxRangeMultiplier), 30f * ThermalPhysicsMath.NMToUnity));
            }

            float liftedRangeNM = Mathf.Lerp(50f, 88f, Mathf.Clamp01((sensitivity - 0.50f) / 0.55f));
            float liftedUnity = Mathf.Max(
                sensor.MaxRangeInMeters * Mathf.Max(1f, sensor._maxRangeMultiplier),
                liftedRangeNM * ThermalPhysicsMath.NMToUnity);

            return new IrSensorProfile(band, mwirWeight, lwirWeight, sensitivity, liftedUnity);
        }

        private static bool MatchesAny(string a, string b, string c, params string[] patterns)
        {
            for (int i = 0; i < patterns.Length; i++)
            {
                string p = patterns[i];
                if ((!string.IsNullOrEmpty(a) && a.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (!string.IsNullOrEmpty(b) && b.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (!string.IsNullOrEmpty(c) && c.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsAny(string text, params string[] patterns)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            for (int i = 0; i < patterns.Length; i++)
            {
                if (text.IndexOf(patterns[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
