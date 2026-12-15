#!/usr/bin/env python3
"""
tools/scan_seeker_catalog.py

Scans Vanilla Sea Power + installed Steam Workshop ammunition/*.ini and
systems/sensors.ini files to build verified, audit-ready CSV catalogs under
data/seeker_tables/ for SPEAR.Seeker:
  01_All_Guided_Munitions.csv  — Master air/surface guided weapons inventory
  02_RF_Seekers.csv            — ARH / SARH / RadioCommand (Phases 1-3)
  03_IR_IIR_Seekers.csv        — IR / IIR AAW + ASuW/Land (Phase 5)
  04_TV_EO_Seekers.csv         — TV / EO optical contrast (Phase 4)
  05_Laser_Seekers.csv         — Laser-guided missiles/bombs/shells (Phase 4)
  06_ARM_Seekers.csv           — Anti-Radiation & Dual-Mode ARMs
  07_Countermeasures.csv       — Chaff, Flares & Active RF Decoys (Phases 3 & 5)
  08_Laser_Designators.csv     — Platform Laser Designators (Phase 4)

Matches Sea Power's AmmunitionParameters.cs and LaserDesignatorRecord.cs rules.
Zero external dependencies (Python 3 stdlib only).
"""

from __future__ import annotations

import argparse
import csv
import os
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, List, Optional, Set, Tuple


DEFAULT_GAME_DIR = Path(r"G:\Program Files (x86)\Steam\steamapps\common\Sea Power")
DEFAULT_WORKSHOP_DIR = Path(r"G:\Program Files (x86)\Steam\steamapps\workshop\content\1286220")
PROJECT_ROOT = Path(__file__).resolve().parent.parent
EW_ECCM_CSV = PROJECT_ROOT / "data" / "ew_tables" / "missile_eccm_profiles.csv"
OUT_DIR = PROJECT_ROOT / "data" / "seeker_tables"

GUIDANCE_BY_INDEX = {
    0: "None",
    1: "IRHoming",
    2: "SemiActiveRadarHoming",
    3: "ActiveRadarHoming",
    4: "AntiRadiationHoming",
    5: "LaserHoming",
    6: "TVHoming",
    7: "ActiveSonarHoming",
    8: "PassiveSonarHoming",
    9: "WakeHoming",
    10: "ActivePassiveSonarHoming",
}

GUIDANCE_BY_NAME = {v.lower(): v for v in GUIDANCE_BY_INDEX.values()}

MCC_BY_INDEX = {
    0: "None",
    1: "RadioCommand",
    2: "WireGuided",
    3: "Datalink",
}

MCC_BY_NAME = {v.lower(): v for v in MCC_BY_INDEX.values()}

AIR_SURFACE_SEEKER_GUIDANCES = {
    "IRHoming",
    "SemiActiveRadarHoming",
    "ActiveRadarHoming",
    "AntiRadiationHoming",
    "LaserHoming",
    "TVHoming",
}

UNDERWATER_GUIDANCES = {
    "ActiveSonarHoming",
    "PassiveSonarHoming",
    "WakeHoming",
    "ActivePassiveSonarHoming",
}

COUNTERMEASURE_TYPES = {
    "chaff",
    "flare",
    "decoy",
}

EXCLUDED_GUIDED_TYPES = {
    "torpedo",
    "noisemaker",
    "decoy",
    "chaff",
    "flare",
    "sonobuoy",
    "airdepthcharge",
    "depthcharge",
    "seamining",
    "seamine",
    "fueltank",
    "paratrooper",
    "moss",
    "rbu",
}

NON_AMMO_FILES = {
    "dummy",
    "damage",
}

# Verified true AESA radar seeker patterns (open-source hardware basis; Section 3.1 of Phase 2 spec)
TRUE_AESA_PATTERNS = (
    "aam-4b", "aam_4b", "aam4b",
    "pl-15", "pl_15", "pl15",
    "pl-16", "pl_16", "pl16",
    "pl-17", "pl_17", "pl17",
    "r-77m", "r_77m", "su_aa-12_m", "aa-12_pd",
    "mica-ng", "mica_ng",
    "aim-260", "aim_260", "aim260",
    "pac3_mse", "mim-104f",
    "type23_sam", "type23_asam",
    "aesa",
)

# Phase 1 DSP / ECCM tier heuristics (matching src/SPEAR.Core/RfSeekerProfile.cs)
DSP_GEN4_PATTERNS = (
    "lrasm", "agm-158c", "rim-174", "aim-174", "sm-6",
    "aim-120d", "aim-120c-8", "aim120c8", "aim-260", "aim-424", "meteor",
    "siaw", "agm-88e", "agm-88g",
    "rim-162h", "rim-66p", "pac3_mse", "mim-104f",
    "rgm-109e5a", "rgm-109m", "gbu-53", "ircps",
    "mica-ng", "aster_30_b1nt", "aster_30_blk1_nt",
    "mm-40_block3c", "fr_sm-40", "fr_sm40", "fr__sm40",
    "3sm_tyrfing", "mbda_aquila", "otomat_mk2e",
    "type23_sam", "type23_asam", "type17_ssm2", "type25_ssm", "jp_asm-3", "aam-4b",
    "rok_hgv", "hycore",
    "pl-15", "pl-16", "pl-17",
    "hq-9b", "hq-9c", "hhq-9b", "hhq-9c",
    "yj-17", "yj-19", "yj-20", "yj-21",
    "df-21d", "df-26b", "cm401",
    "40n6", "sa-21b", "sa-n-28",
    "r-77m", "su_aa-12_m", "aa-12_pd",
    "r-37", "aa-13",
    "3m22", "ss-n-33", "zircon", "brahmos-2", "brahmos_2",
    "aesa",
)

MODERN_OVERRIDES = (
    "am-39_b2", "am-39_block2", "am-39_blk2", "sm-39_block2",
    "mm-40_block2", "mm-40_block3",
    "otomat_mk2_blk4", "am_as34_2",
    "mim-23e", "mim-23f", "mim-23j", "mim-23k", "mim-23l", "mim-23m",
    "yj-83", "yj-82", "as-11a_lqs",
    "yj-12", "yj-15", "yj-18", "yj-91", "yj-98",
    "aim-7m", "aim-7p", "rim-7m", "rim-7p", "aim-54c",
)

CONICAL_PATTERNS = (
    "ss-n-2", "hy-1j", "plan_hy-1", "plan_sy-1",
    "as-1", "as-2", "as-4", "as-5", "kelt", "as-7",
    "wp_ss-n-3", "ss-n-14a",
    "sa-2", "sa-3", "sa-4", "sa-n-1", "9m17p",
    "aa-2c", "aa-3e", "aa-6a",
    "pla_yj-6", "plan_hq-61",
    "aim-7d", "aim-7e", "rim-7", "aim-9c",
    "rim-24", "rim-2f", "rim-8", "mim-14",
    "agm-12b", "agm-45", "rgm-8h",
    "seacat", "seaslug", "ikara",
    "r511", "r530", "r-530",
    "gabriel_2", "seakiller_2", "gw2_hf1",
)

NOT_CONICAL_EXCEPTIONS = (
    "ss-n-22", "ss-n-26", "ss-n-27", "ss-n-3b", "ss-n-33",
    "as-11", "as-12", "as-17", "as-20",
    "sa-n-11", "sa-n-12", "sa-n-1d",
    "sa-21", "sa-n-20", "sa-n-22", "sa-n-28",
    "rim-7m", "rim-7p",
    "super-530",
    "hy-1a", "sy-1a", "hq-61b",
    "seacat_mk2",
    "yj-62",
)

EARLY_PATTERNS = (
    "mm-38", "mm-39", "fr_am-39", "fr_sm-39", "fr_sm39",
    "ch_mm-40", "fr_mm-40", "mm-40_block1",
    "agm-84a", "rgm-84a", "ugm-84a", "ugm-84b",
    "agm-84c", "rgm-84c", "ugm-84c",
    "rim-66a", "rim-66b", "rim-67a",
    "aim-7f", "aim-54a", "rgm-109b", "ugm-109b", "agm-109b",
    "agm-78", "agm-122",
    "mim-23", "mim-23c", "mim-23d",
    "seadart", "seawolf", "sea_skua", "skyflash", "slyflash", "rb71",
    "rapier", "roland", "fra_r440", "super-530",
    "aspide", "otomat_mk1", "otomat_mk2", "marte_mk2",
    "gabriel_3", "am_as34", "jasdf_asm-1", "jp_88ssm", "rbs15_mk1",
    "rn_as-37", "ch_barak", "barak_1", "seacat_mk2",
    "sa-5", "sa-6", "sa-8", "sa-11", "sa-n-1d", "sa-n-3", "sa-n-4", "sa-n-7", "9m38",
    "ss-n-3b", "ss-n-7", "ss-n-9", "ss-n-12", "as-6",
    "aa-6c", "aa-7c", "r-33", "as-11", "as-12",
    "hq-61b", "hq-64", "hq-7b",
    "hy-1a", "hy-2", "hy-4", "sy-1a", "hy-3", "yj-1", "yj-8", "yj-9",
)

MODERN_PATTERNS = (
    "84d", "84g", "84l", "84n",
    "aim-120", "aim120", "amraam",
    "rim-66", "rim-67", "rim-156", "rim-162", "essm",
    "aim-7m", "aim-7p", "rim-7m", "rim-7p", "aim-54c",
    "mim-104", "agm-88", "harm", "rgm-109e", "gbu-75",
    "brimstone", "agm-114l", "agm114l",
    "aster", "camm", "mica-em", "mica_em", "crotale", "vt-1", "asmp",
    "sea_eagle", "rbs15_mk2", "rbs15_mk3", "rbs15f", "mto_85", "mm_marte",
    "derby", "barak_8", "stil-1", "mansup", "dart", "vulcano",
    "12ssm", "aam-4", "asm-2", "ssm-1b",
    "antiship_2", "k-sam", "saam-400k", "ssm-700k", "ssm-750k",
    "hf-2", "hf-3", "tc2", "tc-2", "tk3",
    "brahmos", "ss-n-19", "ss-n-22", "ss-n-26", "ss-n-27",
    "3m54", "3m55", "3m24", "kalibr", "oniks", "kh35", "kh-35", "kh-38", "kh-31", "kh-101", "kh-555",
    "9m96", "48n6", "9m317", "9m331", "9m338", "9m311",
    "sa-n-6", "sa-n-9", "sa-n-11", "sa-n-12", "sa-n-20", "sa-n-22",
    "aa-10", "aa-12", "r-77", "as-17", "as-20",
    "pl-12", "hq-9", "hq-11", "hq-16", "hq-17", "hq-22", "hhq-7",
    "df-10", "yj-12", "yj-15", "yj-18", "yj-62", "yj-82", "yj-83", "yj-91", "yj-98",
    "ld-10", "ld-8a", "akf-98", "kd-63b", "cm-400akg", "wz-8",
)

GPS_AIDED_PATTERNS = (
    "aim-120d", "aim_120d", "aim120d", "aim-120c-8", "aim120c8",
    "84g", "84l", "84n", "agm-84h", "agm-84k", "agm_84h", "agm_84k",
    "mm-40_block3", "mm-40_blk3", "fr_sm-40", "fr_sm40", "fr__sm40",
    "rgm-109e", "bgm-109", "ugm-109e", "ugm_109e", "tomahawk",
    "lrasm", "agm-158", "agm_158", "rgm_158", "jassm", "jsow", "agm-154", "agm_154",
    "jdam", "gbu-31", "gbu-32", "gbu-38", "gbu-39", "gbu-53", "gbu-54",
    "kalibr", "3m14", "3m-14", "yj-18", "yj_18", "rbs15_mk3", "rbs15_mk4", "rbs15f",
    "scalp", "storm_shadow", "nsm", "rgm-184", "rgm_184", "jsm",
)

COLLABORATIVE_SWARM_PATTERNS = (
    "lrasm", "158c",
)

# Cited real-world gimbal half-angles (degrees) when INI omits SeekerGimbalFOV
CITED_GIMBAL_RULES: List[Tuple[Tuple[str, ...], float, str]] = [
    (("aim-7f", "aim-7m", "aim-7p", "aim_7f", "aim_7m", "aim_7p", "rim-7m", "rim-7p"), 55.0, "NAVAIR SMC / Sparrow open-source (±55-60°)"),
    (("aim-54", "aim_54"), 55.0, "AWG-9 / Phoenix planar-array open-source (±45-60°)"),
    (("aim-120c", "aim-120d", "aim_120c", "aim_120d", "aim120c", "aim120d"), 55.0, "AMRAAM C/D open-source (±55-60°)"),
    (("r-77", "r_77", "aa-12", "aa_12", "r-37", "r_37", "aa-13", "aa_13"), 55.0, "Agat 9B-1348E / 9B-1103M brochure (±45-60°)"),
    (("mm-38", "mm-39", "am-39", "sm-39", "sm39", "mm-40", "sm-40", "sm40"), 16.0, "ESD ADAC Exocet seeker azimuth (±16°)"),
]


def parse_ini(path: Path, preserve_section_case: bool = False) -> Dict[str, Dict[str, str]]:
    """Parse a Sea Power INI file (strips //, ;, and # comments)."""
    sections: Dict[str, Dict[str, str]] = {}
    current = ""
    try:
        text = path.read_text(encoding="utf-8-sig", errors="ignore")
    except OSError:
        return sections

    for raw_line in text.splitlines():
        line = raw_line.strip()
        if not line:
            continue
        for marker in ("//", ";", "#"):
            idx = line.find(marker)
            if idx >= 0:
                line = line[:idx].strip()
        if not line:
            continue
        if line.startswith("[") and "]" in line:
            sec_name = line[1:line.index("]")].strip()
            current = sec_name if preserve_section_case else sec_name.lower()
            if current not in sections:
                sections[current] = {}
            continue
        if "=" in line:
            key, val = line.split("=", 1)
            key = key.strip().lower()
            val = val.strip()
            if current not in sections:
                sections[current] = {}
            sections[current][key] = val
    return sections


def parse_guidance(raw: Optional[str]) -> str:
    if raw is None or raw == "":
        return "None"
    s = raw.strip()
    try:
        idx = int(float(s))
        return GUIDANCE_BY_INDEX.get(idx, "None")
    except ValueError:
        return GUIDANCE_BY_NAME.get(s.lower(), "None")


def parse_mcc(raw: Optional[str]) -> str:
    if raw is None or raw == "":
        return "None"
    s = raw.strip()
    try:
        idx = int(float(s))
        return MCC_BY_INDEX.get(idx, "None")
    except ValueError:
        return MCC_BY_NAME.get(s.lower(), "None")


def parse_float(raw: Optional[str], default: Optional[float] = None) -> Optional[float]:
    if raw is None or raw.strip() == "":
        return default
    s = raw.strip().split(",")[0].strip()
    try:
        return float(s)
    except ValueError:
        return default


def parse_bool(raw: Optional[str], default: bool = False) -> bool:
    if raw is None or raw.strip() == "":
        return default
    return raw.strip().lower() in ("true", "1", "yes")


def parse_fov_pair(raw: Optional[str]) -> Tuple[float, float, bool]:
    if raw is None or raw.strip() == "":
        return 60.0, 60.0, False
    parts = [p.strip() for p in raw.split(",") if p.strip()]
    wide = parse_float(parts[0], 60.0) if len(parts) >= 1 else 60.0
    narrow = parse_float(parts[1], wide) if len(parts) >= 2 else wide
    return wide or 60.0, narrow or (wide or 60.0), True


def normalize_band(raw: Optional[str]) -> str:
    if not raw or not raw.strip():
        return ""
    tokens = []
    for part in raw.split(","):
        t = part.strip().lower()
        if not t:
            continue
        if t in ("vhf-band", "vhf"):
            tokens.append("VHF-Band")
        elif t in ("uhf-band", "uhf"):
            tokens.append("UHF-Band")
        elif t in ("l-band", "d-band"):
            tokens.append("L-Band")
        elif t in ("s-band", "e-band", "f-band"):
            tokens.append("S-Band")
        elif t in ("c-band", "g-band", "h-band"):
            tokens.append("C-Band")
        elif t in ("x-band", "i-band", "i/j-band"):
            tokens.append("X-Band")
        elif t in ("ku-band", "j-band"):
            tokens.append("Ku-Band")
        elif t in ("k-band",):
            tokens.append("K-Band")
        elif t in ("ka-band",):
            tokens.append("Ka-Band")
        else:
            tokens.append(part.strip())
    seen = set()
    out = []
    for t in tokens:
        if t not in seen:
            seen.add(t)
            out.append(t)
    return ";".join(out)


def contains_any(text: str, patterns: Tuple[str, ...]) -> bool:
    low = text.lower()
    return any(p in low for p in patterns)


def load_ew_eccm_table() -> Dict[str, Tuple[str, str]]:
    result: Dict[str, Tuple[str, str]] = {}
    if not EW_ECCM_CSV.is_file():
        return result
    with EW_ECCM_CSV.open("r", encoding="utf-8-sig", newline="") as f:
        reader = csv.DictReader(f)
        for row in reader:
            fid = (row.get("FileName") or "").strip()
            tier = (row.get("SeekerEccmTier") or "").strip()
            band = (row.get("NormalizedBand") or "").strip()
            if not fid or not tier:
                continue
            mapping = {
                "conicalscan": "ConicalScan",
                "earlymonopulse": "EarlyMonopulsePd",
                "modernmonopulse": "ModernMonopulsePd",
                "aesa_imaging": "AesaDigital",
            }
            gen = mapping.get(tier.lower())
            if gen:
                result[fid.lower()] = (gen, band)
    return result


def classify_rf_seeker(
    file_name: str,
    ini_band: str,
    anti_jammer_bonus: Optional[float],
    mcc: str,
    has_explicit_gimbal: bool,
    ini_gimbal_fov: float,
    wide_fov: float,
    has_explicit_ins_drift: bool,
    ini_ins_drift: float,
    guidance_type: str,
    ew_table: Dict[str, Tuple[str, str]],
) -> Dict[str, object]:
    key = file_name.lower()
    # 1. DSP / ECCM Generation
    if key in ew_table:
        gen, table_band = ew_table[key]
        resolved_band = ini_band or table_band
    else:
        resolved_band = ini_band
        if contains_any(key, DSP_GEN4_PATTERNS):
            gen = "AesaDigital"
        elif contains_any(key, MODERN_OVERRIDES):
            gen = "ModernMonopulsePd"
        elif contains_any(key, CONICAL_PATTERNS) and not contains_any(key, NOT_CONICAL_EXCEPTIONS):
            gen = "ConicalScan"
        elif contains_any(key, EARLY_PATTERNS):
            gen = "EarlyMonopulsePd"
        elif contains_any(key, MODERN_PATTERNS):
            gen = "ModernMonopulsePd"
        else:
            has_dl = mcc == "Datalink"
            if anti_jammer_bonus is not None and 0.0 <= anti_jammer_bonus <= 0.999:
                if anti_jammer_bonus >= 0.65 or (anti_jammer_bonus >= 0.55 and has_dl):
                    gen = "AesaDigital"
                elif anti_jammer_bonus >= 0.30 or has_dl:
                    gen = "ModernMonopulsePd"
                elif anti_jammer_bonus >= 0.12:
                    gen = "EarlyMonopulsePd"
                else:
                    gen = "ConicalScan"
            else:
                gen = "ModernMonopulsePd" if has_dl else "EarlyMonopulsePd"

    # 2. Truthful physical AntennaKind
    if contains_any(key, TRUE_AESA_PATTERNS):
        antenna = "ElectronicallySteered"
        antenna_prov = "Cited"
    else:
        antenna = "Mechanical"
        antenna_prov = "Cited" if gen == "AesaDigital" else "Fallback"

    # 3. Cited Gimbal Half-Angle (INI > Cited > Native Fallback; honest provenance when INI SeekerFOV/2 dominates)
    min_half_fov = max(wide_fov * 0.5, 5.0)
    if has_explicit_gimbal:
        raw_half = min(ini_gimbal_fov * 0.5, 85.0)
        gimbal_half = max(raw_half, min_half_fov)
        gimbal_prov = "INI"
        if min_half_fov > raw_half + 0.01:
            gimbal_basis = f"Clamped to INI SeekerFOV/2={min_half_fov:g}° (INI SeekerGimbalFOV={ini_gimbal_fov:g}°)"
        else:
            gimbal_basis = f"Explicit INI SeekerGimbalFOV={ini_gimbal_fov:g}°"
    else:
        cited_val = None
        cited_basis = ""
        for pats, val, basis in CITED_GIMBAL_RULES:
            if contains_any(key, pats):
                cited_val = val
                cited_basis = basis
                break
        if cited_val is not None:
            if min_half_fov > cited_val + 0.01:
                gimbal_half = min_half_fov
                gimbal_prov = "INI"
                gimbal_basis = f"Clamped to INI SeekerFOV/2={min_half_fov:g}° (cited {cited_basis})"
            else:
                gimbal_half = cited_val
                gimbal_prov = "Cited"
                gimbal_basis = cited_basis
        elif antenna == "ElectronicallySteered":
            gimbal_half = max(60.0, min_half_fov)
            gimbal_prov = "Fallback"
            gimbal_basis = "Planar phased-array electronic scan boundary (±60°)"
        else:
            gimbal_half = max(45.0, min_half_fov)
            gimbal_prov = "INI" if min_half_fov > 45.01 else "Fallback"
            gimbal_basis = (
                f"Clamped to INI SeekerFOV/2={min_half_fov:g}°"
                if min_half_fov > 45.01
                else "Vanilla native default (±45°)"
            )

    # 4. Published Tactical IMU Gyro Drift (INI > Published Grade)
    has_gps = contains_any(key, GPS_AIDED_PATTERNS)
    if guidance_type == "None":
        imu_drift = 0.0
        imu_prov = "Fallback"
    elif has_explicit_ins_drift or ini_ins_drift > 0.0001:
        imu_drift = ini_ins_drift
        imu_prov = "INI"
    elif has_gps:
        imu_drift = 0.0
        imu_prov = "Cited"
    elif gen in ("ModernMonopulsePd", "AesaDigital"):
        imu_drift = 0.017  # 1.0 deg/hr solid-state RLG/FOG tactical IMU
        imu_prov = "Fallback"
    else:
        imu_drift = 0.050  # 3.0 deg/hr Cold War mechanical tactical IMU
        imu_prov = "Fallback"

    has_swarm = contains_any(key, COLLABORATIVE_SWARM_PATTERNS)

    return {
        "RfEccmGeneration": gen,
        "ResolvedBand": resolved_band or "X-Band",
        "AntennaKind": antenna,
        "AntennaProvenance": antenna_prov,
        "ResolvedGimbalHalfDeg": round(gimbal_half, 1),
        "GimbalProvenance": gimbal_prov,
        "GimbalBasis": gimbal_basis,
        "HasGpsAidedIns": has_gps,
        "ResolvedImuDriftDegPerMin": imu_drift,
        "ImuProvenance": imu_prov,
        "HasCollaborativeSwarm": has_swarm,
    }


def load_active_mod_ids(game_dir: Path) -> Set[str]:
    """Read enabled Workshop/local mod folder names from Sea Power's usersettings.ini [LoadOrder]."""
    enabled: Set[str] = set()
    candidates = [
        Path.home() / "AppData" / "LocalLow" / "Triassic Games" / "Sea Power" / "usersettings.ini",
        game_dir / "Sea Power_Data" / "StreamingAssets" / "user" / "loadorder.ini",
        game_dir / "Sea Power_Data" / "StreamingAssets" / "default" / "loadorder.ini",
    ]
    for path in candidates:
        if not path.is_file():
            continue
        sec = parse_ini(path).get("loadorder", {})
        for k, v in sec.items():
            if not k.startswith("mod"):
                continue
            parts = [p.strip() for p in v.split(",")]
            if len(parts) >= 2 and parts[1].lower() == "true":
                enabled.add(parts[0].lower())
    return enabled


def read_mod_info(mod_root: Path) -> Tuple[str, str]:
    wid = mod_root.name
    info_path = mod_root / "_info.ini"
    if info_path.is_file():
        ini = parse_ini(info_path)
        name = ini.get("language_en", {}).get("name") or ini.get("general", {}).get("name") or wid
        return name.strip(), wid
    return wid, wid


def load_ammunition_names(root: Path, names_map: Dict[str, Tuple[str, str, str]]) -> None:
    loc_path = root / "language_en" / "ammunition_names.ini"
    if not loc_path.is_file():
        return
    sec = parse_ini(loc_path).get("ammunitionnames", {})
    for k, v in sec.items():
        if not v:
            continue
        parts = [p.strip() for p in v.split(",")]
        disp = parts[0] if len(parts) > 0 else ""
        nick = parts[1] if len(parts) > 1 else ""
        dtype = parts[2] if len(parts) > 2 else ""
        if disp:
            names_map[k.lower()] = (disp, nick, dtype)


def discover_content_roots(game_dir: Path, workshop_dir: Path) -> List[Tuple[Path, str, str, bool]]:
    """
    Returns list of (content_root, mod_name, workshop_id, is_vanilla) for every
    Vanilla / Workshop root that contains 'ammunition/' OR 'systems/sensors.ini'.
    """
    roots: List[Tuple[Path, str, str, bool]] = []
    vanilla_root = game_dir / "Sea Power_Data" / "StreamingAssets" / "original"
    if (vanilla_root / "ammunition").is_dir() or (vanilla_root / "systems" / "sensors.ini").is_file():
        roots.append((vanilla_root, "Vanilla", "original", True))

    if workshop_dir.is_dir():
        for mod_dir in sorted(workshop_dir.iterdir()):
            if not mod_dir.is_dir():
                continue
            mod_name, wid = read_mod_info(mod_dir)
            has_direct = (mod_dir / "ammunition").is_dir() or (mod_dir / "systems" / "sensors.ini").is_file()
            if has_direct:
                roots.append((mod_dir, mod_name, wid, False))
            else:
                for sub in sorted(mod_dir.iterdir()):
                    if sub.is_dir() and ((sub / "ammunition").is_dir() or (sub / "systems" / "sensors.ini").is_file()):
                        sub_name, _ = read_mod_info(sub)
                        roots.append((sub, sub_name if sub_name != sub.name else mod_name, wid, False))
    return roots


@dataclass
class MunitionRecord:
    file_name: str
    display_name: str = ""
    nickname: str = ""
    displayed_type: str = ""
    ammo_type: str = ""
    target_type: str = ""
    secondary_target_type: str = ""
    land_attack_capability: str = ""
    air_launched: bool = False
    guidance_type: str = "None"
    land_attack_guidance: str = "None"
    vessel_attack_guidance: str = "None"
    secondary_passive_radar: str = "None"
    mid_course_correction: str = "None"
    frequency: str = ""
    passive_radar_freqs: str = ""
    seeker_active_range_nm: float = 0.0
    seeker_passive_range_nm: float = 0.0
    seeker_fov_wide: float = 60.0
    seeker_fov_narrow: float = 60.0
    has_explicit_fov: bool = False
    seeker_gimbal_fov: float = 90.0
    has_explicit_gimbal_fov: bool = False
    seeker_gain: float = 0.0
    peak_power: float = 100.0
    anti_jammer_bonus: Optional[float] = None
    has_explicit_anti_jammer: bool = False
    anti_cm_bonus: Optional[float] = None
    has_explicit_anti_cm: bool = False
    target_memory: bool = False
    ins_drift: float = 0.0
    has_explicit_ins_drift: bool = False
    inertial_guidance: bool = True
    range_gate: float = -1.0
    size_gate: float = -1.0
    group_size: int = 0
    shared_sensor_link: bool = False
    is_rear_aspect_only: bool = False
    target_rear_cone: float = 90.0
    min_after_spoof_sec: float = 0.0
    max_after_spoof_sec: float = 0.0
    night_vision_level: int = 0
    zoom: float = 1.0
    max_guided_correction_m: float = 800.0
    ar_deviation_coeff: float = 0.02
    sea_skimming_alt_ft: Optional[float] = None
    terminal_popup_dist_nm: float = -1.0
    selective_popup: bool = False
    max_velocity_kt: float = 540.0
    max_launch_range_nm: float = 40.0
    self_destruct_delay_sec: float = 3.0
    in_vanilla: bool = False
    in_active_load_order: bool = False
    source_mod_name: str = ""
    source_workshop_id: str = ""
    source_count: int = 0
    all_source_mods: List[str] = field(default_factory=list)
    guidance_conflict: bool = False


@dataclass
class CountermeasureRecord:
    file_name: str
    display_name: str = ""
    ammo_type: str = ""
    target_type: str = ""
    is_air_decoy: bool = False
    match_launcher_rcs: bool = False
    spoof_chance: float = 0.3
    defensive_effect_time_sec: float = 60.0
    reaction_range_nm: float = 2.7
    lifetime_sec: float = 120.0
    rcs_raw: str = ""
    ir_signature_raw: str = ""
    in_vanilla: bool = False
    in_active_load_order: bool = False
    source_count: int = 0
    source_mod_name: str = ""
    source_workshop_id: str = ""


@dataclass
class LaserDesignatorRecordItem:
    sensor_name: str
    max_range_nm: float = 10.0
    night_capable: bool = False
    target_channels: int = 1
    weapon_channels: int = 1
    in_vanilla: bool = False
    in_active_load_order: bool = False
    source_count: int = 0
    source_mod_name: str = ""
    source_workshop_id: str = ""


def extract_countermeasure(
    ini_path: Path, ini: Dict[str, Dict[str, str]], mod_name: str, wid: str, is_vanilla: bool, is_enabled: bool
) -> Optional[CountermeasureRecord]:
    gen = ini.get("general", {})
    ecm = ini.get("ecm", {})
    sd = ini.get("sensordata", {})
    ad = ini.get("airdecoy", {})

    ammo_type = gen.get("type", "").strip()
    is_air_decoy = parse_bool(gen.get("isairdecoy"), False) or bool(ad)
    if ammo_type.lower() not in COUNTERMEASURE_TYPES and not is_air_decoy:
        return None

    return CountermeasureRecord(
        file_name=ini_path.stem,
        ammo_type=ammo_type or ("AirDecoy" if is_air_decoy else "Chaff"),
        target_type=gen.get("targettype", "").strip(),
        is_air_decoy=is_air_decoy,
        match_launcher_rcs=parse_bool(ad.get("matchlauncherrcs") or gen.get("matchlauncherrcs"), False),
        spoof_chance=parse_float(ecm.get("spoofchance"), 0.3) or 0.3,
        defensive_effect_time_sec=parse_float(ecm.get("defensiveeffecttime"), 60.0) or 60.0,
        reaction_range_nm=parse_float(ecm.get("reactionrange"), 2.7) or 2.7,
        lifetime_sec=parse_float(gen.get("lifetime"), 120.0) or 120.0,
        rcs_raw=sd.get("rcs", "").strip(),
        ir_signature_raw=sd.get("irsignature", "").strip(),
        in_vanilla=is_vanilla,
        in_active_load_order=is_vanilla or is_enabled,
        source_count=1,
        source_mod_name=mod_name,
        source_workshop_id=wid,
    )


def extract_munition(
    ini_path: Path, ini: Dict[str, Dict[str, str]], mod_name: str, wid: str, is_vanilla: bool, is_enabled: bool
) -> Optional[MunitionRecord]:
    stem = ini_path.stem
    if stem.lower() in NON_AMMO_FILES:
        return None
    gen = ini.get("general", {})
    guid = ini.get("guidance", {})

    ammo_type = gen.get("type", "").strip()
    if ammo_type.lower() in EXCLUDED_GUIDED_TYPES:
        return None

    g_main = parse_guidance(guid.get("guidancetype"))
    g_land = parse_guidance(guid.get("landattackguidancetype")) if "landattackguidancetype" in guid else g_main
    g_vessel = parse_guidance(guid.get("vesselattackguidancetype")) if "vesselattackguidancetype" in guid else g_main
    mcc = parse_mcc(guid.get("midcoursecorrection"))

    all_g = {g_main, g_land, g_vessel}
    if all_g.issubset(UNDERWATER_GUIDANCES | {"None"}) and mcc == "None":
        return None
    if g_main in UNDERWATER_GUIDANCES:
        return None

    is_guided_air_surface = bool(all_g & AIR_SURFACE_SEEKER_GUIDANCES) or mcc in ("RadioCommand", "WireGuided", "Datalink")
    if not is_guided_air_surface:
        return None

    wide_fov, narrow_fov, has_fov = parse_fov_pair(guid.get("seekerfov"))
    has_gimbal = "seekergimbalfov" in guid
    gimbal_fov = parse_float(guid.get("seekergimbalfov"), 90.0) or 90.0

    has_ins = "insdrift" in guid
    ins_drift = parse_float(guid.get("insdrift"), 0.0) or 0.0

    has_aj = "antijammerbonus" in guid
    aj_val = parse_float(guid.get("antijammerbonus"), None) if has_aj else None

    has_acm = "anticountermeasuresbonus" in guid
    acm_val = parse_float(guid.get("anticountermeasuresbonus"), None) if has_acm else None

    sec_pr = guid.get("secondarypassiveradarguidancetype", "").strip() or "None"
    default_ssl = mcc in ("RadioCommand", "Datalink") and g_main in ("ActiveRadarHoming", "TVHoming")
    ssl = parse_bool(guid.get("sharedsensorlink"), default_ssl)

    sea_skim = parse_float(guid.get("seaskimmingalt"), None)
    max_vel = parse_float(guid.get("maxvelocity"), 540.0) or 540.0
    max_rng = parse_float(guid.get("maxlaunchrange"), 40.0) or 40.0

    return MunitionRecord(
        file_name=stem,
        ammo_type=ammo_type or "Missile",
        target_type=gen.get("targettype", "").strip(),
        secondary_target_type=gen.get("secondarytargettype", "").strip(),
        land_attack_capability=gen.get("landattackcapability", "").strip(),
        air_launched=parse_bool(gen.get("airlaunched"), False),
        guidance_type=g_main,
        land_attack_guidance=g_land,
        vessel_attack_guidance=g_vessel,
        secondary_passive_radar=sec_pr,
        mid_course_correction=mcc,
        frequency=normalize_band(guid.get("frequency")),
        passive_radar_freqs=normalize_band(guid.get("passiveradarguidancefrequencies")),
        seeker_active_range_nm=parse_float(guid.get("seekeractiverange"), 0.0) or 0.0,
        seeker_passive_range_nm=parse_float(guid.get("seekerpassiverange"), 0.0) or 0.0,
        seeker_fov_wide=wide_fov,
        seeker_fov_narrow=narrow_fov,
        has_explicit_fov=has_fov,
        seeker_gimbal_fov=gimbal_fov,
        has_explicit_gimbal_fov=has_gimbal,
        seeker_gain=parse_float(guid.get("seekergain"), 0.0) or 0.0,
        peak_power=parse_float(guid.get("peakpower"), 100.0) or 100.0,
        anti_jammer_bonus=aj_val,
        has_explicit_anti_jammer=has_aj,
        anti_cm_bonus=acm_val,
        has_explicit_anti_cm=has_acm,
        target_memory=parse_bool(guid.get("targetmemory"), False),
        ins_drift=ins_drift,
        has_explicit_ins_drift=has_ins,
        inertial_guidance=parse_bool(guid.get("inertialguidance"), True),
        range_gate=parse_float(guid.get("rangegate"), -1.0) if "rangegate" in guid else -1.0,
        size_gate=parse_float(guid.get("sizegate"), -1.0) if "sizegate" in guid else -1.0,
        group_size=int(parse_float(guid.get("groupsize"), 0.0) or 0),
        shared_sensor_link=ssl,
        is_rear_aspect_only=parse_bool(guid.get("isrearaspectonly"), False),
        target_rear_cone=parse_float(guid.get("targetrearcone"), 90.0) or 90.0,
        min_after_spoof_sec=parse_float(guid.get("minafterspoofeffecttime"), 0.0) or 0.0,
        max_after_spoof_sec=parse_float(guid.get("maxafterspoofeffecttime"), 0.0) or 0.0,
        night_vision_level=int(parse_float(guid.get("nightvisionlevel"), 0.0) or 0),
        zoom=parse_float(guid.get("zoom"), 1.0) or 1.0,
        max_guided_correction_m=parse_float(guid.get("maxguidedcorrection"), 800.0) or 800.0,
        ar_deviation_coeff=parse_float(guid.get("arseekerdeviationcoefficient"), 0.02) or 0.02,
        sea_skimming_alt_ft=sea_skim,
        terminal_popup_dist_nm=parse_float(guid.get("terminalpopupdist"), -1.0) if "terminalpopupdist" in guid else -1.0,
        selective_popup=parse_bool(guid.get("selectivepopup"), False),
        max_velocity_kt=max_vel,
        max_launch_range_nm=max_rng,
        self_destruct_delay_sec=parse_float(guid.get("selfdestructdelay"), 3.0) or 3.0,
        in_vanilla=is_vanilla,
        in_active_load_order=is_vanilla or is_enabled,
        source_mod_name=mod_name,
        source_workshop_id=wid,
        source_count=1,
        all_source_mods=[f"{mod_name} ({wid})"],
    )


def fmt_opt(val: Optional[float]) -> str:
    if val is None:
        return ""
    return f"{val:g}"


def write_csv(path: Path, fieldnames: List[str], rows: List[Dict[str, object]]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(rows)


def main() -> int:
    parser = argparse.ArgumentParser(description="Scan Sea Power Vanilla + Workshop ammunition & sensors for SPEAR.Seeker catalogs.")
    parser.add_argument("--game-dir", type=Path, default=DEFAULT_GAME_DIR)
    parser.add_argument("--workshop-dir", type=Path, default=DEFAULT_WORKSHOP_DIR)
    parser.add_argument("--out-dir", type=Path, default=OUT_DIR)
    args = parser.parse_args()

    ew_table = load_ew_eccm_table()
    active_mods = load_active_mod_ids(args.game_dir)
    roots = discover_content_roots(args.game_dir, args.workshop_dir)

    names_map: Dict[str, Tuple[str, str, str]] = {}
    records: Dict[str, MunitionRecord] = {}
    cm_records: Dict[str, CountermeasureRecord] = {}
    laser_des_records: Dict[str, LaserDesignatorRecordItem] = {}
    total_ini_scanned = 0
    total_sensor_files_scanned = 0

    for root, mod_name, wid, is_vanilla in roots:
        load_ammunition_names(root, names_map)
        is_enabled = is_vanilla or (wid.lower() in active_mods) or (root.name.lower() in active_mods)

        ammo_dir = root / "ammunition"
        if ammo_dir.is_dir():
            for ini_path in sorted(ammo_dir.glob("*.ini")):
                total_ini_scanned += 1
                ini = parse_ini(ini_path)

                cm = extract_countermeasure(ini_path, ini, mod_name, wid, is_vanilla, is_enabled)
                if cm is not None:
                    ckey = cm.file_name.lower()
                    if ckey not in cm_records:
                        cm_records[ckey] = cm
                    else:
                        ex = cm_records[ckey]
                        ex.source_count += 1
                        if is_vanilla:
                            ex.in_vanilla = True
                        if is_enabled:
                            ex.in_active_load_order = True
                        if not ex.in_vanilla and is_enabled and not ex.in_active_load_order:
                            cm.source_count = ex.source_count
                            cm_records[ckey] = cm
                    continue

                rec = extract_munition(ini_path, ini, mod_name, wid, is_vanilla, is_enabled)
                if rec is None:
                    continue
                key = rec.file_name.lower()
                if key not in records:
                    records[key] = rec
                else:
                    existing = records[key]
                    existing.source_count += 1
                    tag = f"{mod_name} ({wid})"
                    if tag not in existing.all_source_mods:
                        existing.all_source_mods.append(tag)
                    if existing.guidance_type != rec.guidance_type:
                        existing.guidance_conflict = True
                    if is_vanilla:
                        existing.in_vanilla = True
                    if is_enabled:
                        existing.in_active_load_order = True
                    if not existing.in_vanilla and is_enabled and not existing.in_active_load_order:
                        rec.source_count = existing.source_count
                        rec.all_source_mods = existing.all_source_mods
                        rec.guidance_conflict = existing.guidance_conflict
                        records[key] = rec

        # Scan systems/sensors.ini (and any systems/sensors/*.ini) for LaserDesignator records
        sensor_files: List[Path] = []
        s_main = root / "systems" / "sensors.ini"
        if s_main.is_file():
            sensor_files.append(s_main)
        s_dir = root / "systems" / "sensors"
        if s_dir.is_dir():
            sensor_files.extend(sorted(s_dir.glob("*.ini")))
        for sf in sensor_files:
            total_sensor_files_scanned += 1
            s_ini = parse_ini(sf, preserve_section_case=True)
            for sec_name, kv in s_ini.items():
                kind = (kv.get("kind") or kv.get("type") or "").strip().lower()
                if kind != "laserdesignator":
                    continue
                item = LaserDesignatorRecordItem(
                    sensor_name=sec_name,
                    max_range_nm=parse_float(kv.get("maxrange"), 10.0) or 10.0,
                    night_capable=parse_bool(kv.get("nightcapable"), False),
                    target_channels=int(parse_float(kv.get("targetchannels"), 1.0) or 1),
                    weapon_channels=int(parse_float(kv.get("weaponchannels"), 1.0) or 1),
                    in_vanilla=is_vanilla,
                    in_active_load_order=is_vanilla or is_enabled,
                    source_count=1,
                    source_mod_name=mod_name,
                    source_workshop_id=wid,
                )
                lkey = sec_name.lower()
                if lkey not in laser_des_records:
                    laser_des_records[lkey] = item
                else:
                    ex = laser_des_records[lkey]
                    ex.source_count += 1
                    if is_vanilla:
                        ex.in_vanilla = True
                    if is_enabled:
                        ex.in_active_load_order = True
                    if not ex.in_vanilla and is_enabled and not ex.in_active_load_order:
                        item.source_count = ex.source_count
                        laser_des_records[lkey] = item

    # Attach display names
    for key, rec in records.items():
        if key in names_map:
            rec.display_name, rec.nickname, rec.displayed_type = names_map[key]
    for key, cm in cm_records.items():
        if key in names_map:
            cm.display_name = names_map[key][0]

    sorted_recs = sorted(records.values(), key=lambda r: (r.guidance_type, r.file_name.lower()))

    # 1. Master table: 01_All_Guided_Munitions.csv
    master_fields = [
        "FileName", "DisplayName", "Nickname", "Type", "TargetType", "SecondaryTargetType",
        "LandAttackCapability", "AirLaunched",
        "GuidanceType", "LandAttackGuidanceType", "VesselAttackGuidanceType",
        "SecondaryPassiveRadarGuidanceType", "MidCourseCorrection",
        "Frequency", "SeekerActiveRangeNm", "SeekerPassiveRangeNm",
        "SeekerFovWideDeg", "SeekerFovNarrowDeg", "HasExplicitFov",
        "SeekerGimbalFovDeg", "HasExplicitGimbalFov",
        "TargetMemory", "InsDriftDegPerMin", "HasExplicitInsDrift", "InertialGuidance",
        "RangeGate", "SizeGate", "GroupSize", "SharedSensorLink",
        "AntiJammerBonus", "HasExplicitAntiJammerBonus",
        "AntiCountermeasuresBonus", "HasExplicitAntiCmBonus",
        "IsRearAspectOnly", "TargetRearConeDeg", "NightVisionLevel", "Zoom",
        "SeaSkimmingAltFt", "TerminalPopUpDistNm", "MaxVelocityKt", "MaxLaunchRangeNm",
        "InVanillaBaseGame", "InActiveLoadOrder", "SourceCount",
        "SourceModName", "SourceWorkshopId", "GuidanceConflict",
    ]
    master_rows = []
    for r in sorted_recs:
        master_rows.append({
            "FileName": r.file_name,
            "DisplayName": r.display_name,
            "Nickname": r.nickname,
            "Type": r.ammo_type,
            "TargetType": r.target_type,
            "SecondaryTargetType": r.secondary_target_type,
            "LandAttackCapability": r.land_attack_capability,
            "AirLaunched": r.air_launched,
            "GuidanceType": r.guidance_type,
            "LandAttackGuidanceType": r.land_attack_guidance,
            "VesselAttackGuidanceType": r.vessel_attack_guidance,
            "SecondaryPassiveRadarGuidanceType": r.secondary_passive_radar,
            "MidCourseCorrection": r.mid_course_correction,
            "Frequency": r.frequency,
            "SeekerActiveRangeNm": fmt_opt(r.seeker_active_range_nm),
            "SeekerPassiveRangeNm": fmt_opt(r.seeker_passive_range_nm),
            "SeekerFovWideDeg": fmt_opt(r.seeker_fov_wide),
            "SeekerFovNarrowDeg": fmt_opt(r.seeker_fov_narrow),
            "HasExplicitFov": r.has_explicit_fov,
            "SeekerGimbalFovDeg": fmt_opt(r.seeker_gimbal_fov),
            "HasExplicitGimbalFov": r.has_explicit_gimbal_fov,
            "TargetMemory": r.target_memory,
            "InsDriftDegPerMin": fmt_opt(r.ins_drift),
            "HasExplicitInsDrift": r.has_explicit_ins_drift,
            "InertialGuidance": r.inertial_guidance,
            "RangeGate": fmt_opt(r.range_gate),
            "SizeGate": fmt_opt(r.size_gate),
            "GroupSize": r.group_size,
            "SharedSensorLink": r.shared_sensor_link,
            "AntiJammerBonus": fmt_opt(r.anti_jammer_bonus),
            "HasExplicitAntiJammerBonus": r.has_explicit_anti_jammer,
            "AntiCountermeasuresBonus": fmt_opt(r.anti_cm_bonus),
            "HasExplicitAntiCmBonus": r.has_explicit_anti_cm,
            "IsRearAspectOnly": r.is_rear_aspect_only,
            "TargetRearConeDeg": fmt_opt(r.target_rear_cone),
            "NightVisionLevel": r.night_vision_level,
            "Zoom": fmt_opt(r.zoom),
            "SeaSkimmingAltFt": fmt_opt(r.sea_skimming_alt_ft),
            "TerminalPopUpDistNm": fmt_opt(r.terminal_popup_dist_nm),
            "MaxVelocityKt": fmt_opt(r.max_velocity_kt),
            "MaxLaunchRangeNm": fmt_opt(r.max_launch_range_nm),
            "InVanillaBaseGame": r.in_vanilla,
            "InActiveLoadOrder": r.in_active_load_order,
            "SourceCount": r.source_count,
            "SourceModName": r.source_mod_name,
            "SourceWorkshopId": r.source_workshop_id,
            "GuidanceConflict": r.guidance_conflict,
        })
    write_csv(args.out_dir / "01_All_Guided_Munitions.csv", master_fields, master_rows)

    # 2. RF Seekers: 02_RF_Seekers.csv
    rf_fields = [
        "FileName", "DisplayName", "TargetType", "SecondaryTargetType",
        "GuidanceType", "MidCourseCorrection", "IsDualModeArm",
        "IniFrequency", "ResolvedBand",
        "RfEccmGeneration", "AntennaKind", "AntennaProvenance",
        "SeekerFovWideDeg", "SeekerFovNarrowDeg", "IniGimbalFovDeg", "HasExplicitGimbalFov",
        "ResolvedGimbalHalfDeg", "GimbalProvenance", "GimbalBasis",
        "IniInsDriftDegPerMin", "HasExplicitInsDrift", "HasGpsAidedIns",
        "ResolvedImuDriftDegPerMin", "ImuProvenance",
        "TargetMemory", "RangeGate", "SizeGate", "GroupSize", "HasCollaborativeSwarm",
        "SeekerActiveRangeNm", "SeekerPassiveRangeNm",
        "AntiJammerBonus", "AntiCountermeasuresBonus", "HasExplicitAntiCmBonus",
        "SeaSkimmingAltFt", "TerminalPopUpDistNm", "MaxVelocityKt", "MaxLaunchRangeNm",
        "InVanillaBaseGame", "InActiveLoadOrder", "SourceModName", "SourceWorkshopId",
    ]
    rf_rows = []
    for r in sorted_recs:
        is_rf = (
            r.guidance_type in ("ActiveRadarHoming", "SemiActiveRadarHoming")
            or (r.guidance_type == "None" and r.mid_course_correction == "RadioCommand")
            or r.vessel_attack_guidance in ("ActiveRadarHoming", "SemiActiveRadarHoming")
        )
        if not is_rf:
            continue
        is_dual_arm = r.secondary_passive_radar.lower() == "full"
        cls = classify_rf_seeker(
            r.file_name, r.frequency, r.anti_jammer_bonus, r.mid_course_correction,
            r.has_explicit_gimbal_fov, r.seeker_gimbal_fov, r.seeker_fov_wide,
            r.has_explicit_ins_drift, r.ins_drift, r.guidance_type, ew_table,
        )
        rf_rows.append({
            "FileName": r.file_name,
            "DisplayName": r.display_name,
            "TargetType": r.target_type,
            "SecondaryTargetType": r.secondary_target_type,
            "GuidanceType": r.guidance_type,
            "MidCourseCorrection": r.mid_course_correction,
            "IsDualModeArm": is_dual_arm,
            "IniFrequency": r.frequency,
            "ResolvedBand": cls["ResolvedBand"],
            "RfEccmGeneration": cls["RfEccmGeneration"],
            "AntennaKind": cls["AntennaKind"],
            "AntennaProvenance": cls["AntennaProvenance"],
            "SeekerFovWideDeg": fmt_opt(r.seeker_fov_wide),
            "SeekerFovNarrowDeg": fmt_opt(r.seeker_fov_narrow),
            "IniGimbalFovDeg": fmt_opt(r.seeker_gimbal_fov) if r.has_explicit_gimbal_fov else "",
            "HasExplicitGimbalFov": r.has_explicit_gimbal_fov,
            "ResolvedGimbalHalfDeg": cls["ResolvedGimbalHalfDeg"],
            "GimbalProvenance": cls["GimbalProvenance"],
            "GimbalBasis": cls["GimbalBasis"],
            "IniInsDriftDegPerMin": fmt_opt(r.ins_drift) if r.has_explicit_ins_drift else "",
            "HasExplicitInsDrift": r.has_explicit_ins_drift,
            "HasGpsAidedIns": cls["HasGpsAidedIns"],
            "ResolvedImuDriftDegPerMin": cls["ResolvedImuDriftDegPerMin"],
            "ImuProvenance": cls["ImuProvenance"],
            "TargetMemory": r.target_memory,
            "RangeGate": fmt_opt(r.range_gate),
            "SizeGate": fmt_opt(r.size_gate),
            "GroupSize": r.group_size,
            "HasCollaborativeSwarm": cls["HasCollaborativeSwarm"],
            "SeekerActiveRangeNm": fmt_opt(r.seeker_active_range_nm),
            "SeekerPassiveRangeNm": fmt_opt(r.seeker_passive_range_nm),
            "AntiJammerBonus": fmt_opt(r.anti_jammer_bonus),
            "AntiCountermeasuresBonus": fmt_opt(r.anti_cm_bonus),
            "HasExplicitAntiCmBonus": r.has_explicit_anti_cm,
            "SeaSkimmingAltFt": fmt_opt(r.sea_skimming_alt_ft),
            "TerminalPopUpDistNm": fmt_opt(r.terminal_popup_dist_nm),
            "MaxVelocityKt": fmt_opt(r.max_velocity_kt),
            "MaxLaunchRangeNm": fmt_opt(r.max_launch_range_nm),
            "InVanillaBaseGame": r.in_vanilla,
            "InActiveLoadOrder": r.in_active_load_order,
            "SourceModName": r.source_mod_name,
            "SourceWorkshopId": r.source_workshop_id,
        })
    write_csv(args.out_dir / "02_RF_Seekers.csv", rf_fields, rf_rows)

    # 3. IR / IIR Seekers: 03_IR_IIR_Seekers.csv
    ir_fields = [
        "FileName", "DisplayName", "Type", "TargetType", "SecondaryTargetType",
        "LandAttackCapability", "IsAawIr", "IsAsuwOrLandIir",
        "GuidanceType", "LandAttackGuidanceType", "VesselAttackGuidanceType",
        "MidCourseCorrection", "IsRearAspectOnly", "TargetRearConeDeg",
        "SeekerFovWideDeg", "SeekerFovNarrowDeg", "SeekerGimbalFovDeg", "HasExplicitGimbalFov",
        "SeekerPassiveRangeNm", "AntiCountermeasuresBonus", "HasExplicitAntiCmBonus",
        "MinAfterSpoofSec", "MaxAfterSpoofSec",
        "TargetMemory", "InsDriftDegPerMin", "HasExplicitInsDrift",
        "SeaSkimmingAltFt", "MaxVelocityKt", "MaxLaunchRangeNm",
        "InVanillaBaseGame", "InActiveLoadOrder", "SourceModName", "SourceWorkshopId",
    ]
    ir_rows = []
    for r in sorted_recs:
        if "IRHoming" not in (r.guidance_type, r.land_attack_guidance, r.vessel_attack_guidance):
            continue
        is_aaw = r.target_type.upper() == "AAW" or r.secondary_target_type.upper() == "AAW"
        is_asuw_land = r.target_type.upper() in ("ASUW", "LAND") or bool(r.land_attack_capability) or (r.land_attack_guidance == "IRHoming" and not is_aaw)
        ir_rows.append({
            "FileName": r.file_name,
            "DisplayName": r.display_name,
            "Type": r.ammo_type,
            "TargetType": r.target_type,
            "SecondaryTargetType": r.secondary_target_type,
            "LandAttackCapability": r.land_attack_capability,
            "IsAawIr": is_aaw,
            "IsAsuwOrLandIir": is_asuw_land,
            "GuidanceType": r.guidance_type,
            "LandAttackGuidanceType": r.land_attack_guidance,
            "VesselAttackGuidanceType": r.vessel_attack_guidance,
            "MidCourseCorrection": r.mid_course_correction,
            "IsRearAspectOnly": r.is_rear_aspect_only,
            "TargetRearConeDeg": fmt_opt(r.target_rear_cone),
            "SeekerFovWideDeg": fmt_opt(r.seeker_fov_wide),
            "SeekerFovNarrowDeg": fmt_opt(r.seeker_fov_narrow),
            "SeekerGimbalFovDeg": fmt_opt(r.seeker_gimbal_fov) if r.has_explicit_gimbal_fov else "",
            "HasExplicitGimbalFov": r.has_explicit_gimbal_fov,
            "SeekerPassiveRangeNm": fmt_opt(r.seeker_passive_range_nm),
            "AntiCountermeasuresBonus": fmt_opt(r.anti_cm_bonus),
            "HasExplicitAntiCmBonus": r.has_explicit_anti_cm,
            "MinAfterSpoofSec": fmt_opt(r.min_after_spoof_sec),
            "MaxAfterSpoofSec": fmt_opt(r.max_after_spoof_sec),
            "TargetMemory": r.target_memory,
            "InsDriftDegPerMin": fmt_opt(r.ins_drift) if r.has_explicit_ins_drift else "",
            "HasExplicitInsDrift": r.has_explicit_ins_drift,
            "SeaSkimmingAltFt": fmt_opt(r.sea_skimming_alt_ft),
            "MaxVelocityKt": fmt_opt(r.max_velocity_kt),
            "MaxLaunchRangeNm": fmt_opt(r.max_launch_range_nm),
            "InVanillaBaseGame": r.in_vanilla,
            "InActiveLoadOrder": r.in_active_load_order,
            "SourceModName": r.source_mod_name,
            "SourceWorkshopId": r.source_workshop_id,
        })
    write_csv(args.out_dir / "03_IR_IIR_Seekers.csv", ir_fields, ir_rows)

    # 4. TV / EO Seekers: 04_TV_EO_Seekers.csv
    tv_fields = [
        "FileName", "DisplayName", "Type", "TargetType", "SecondaryTargetType",
        "LandAttackCapability", "GuidanceType", "LandAttackGuidanceType", "VesselAttackGuidanceType",
        "MidCourseCorrection", "NightVisionLevel", "Zoom",
        "SeekerFovWideDeg", "SeekerFovNarrowDeg", "SeekerGimbalFovDeg", "HasExplicitGimbalFov",
        "SeekerPassiveRangeNm", "SeekerActiveRangeNm", "SharedSensorLink",
        "TargetMemory", "InsDriftDegPerMin", "HasExplicitInsDrift",
        "MaxVelocityKt", "MaxLaunchRangeNm",
        "InVanillaBaseGame", "InActiveLoadOrder", "SourceModName", "SourceWorkshopId",
    ]
    tv_rows = []
    for r in sorted_recs:
        if "TVHoming" not in (r.guidance_type, r.land_attack_guidance, r.vessel_attack_guidance):
            continue
        tv_rows.append({
            "FileName": r.file_name,
            "DisplayName": r.display_name,
            "Type": r.ammo_type,
            "TargetType": r.target_type,
            "SecondaryTargetType": r.secondary_target_type,
            "LandAttackCapability": r.land_attack_capability,
            "GuidanceType": r.guidance_type,
            "LandAttackGuidanceType": r.land_attack_guidance,
            "VesselAttackGuidanceType": r.vessel_attack_guidance,
            "MidCourseCorrection": r.mid_course_correction,
            "NightVisionLevel": r.night_vision_level,
            "Zoom": fmt_opt(r.zoom),
            "SeekerFovWideDeg": fmt_opt(r.seeker_fov_wide),
            "SeekerFovNarrowDeg": fmt_opt(r.seeker_fov_narrow),
            "SeekerGimbalFovDeg": fmt_opt(r.seeker_gimbal_fov) if r.has_explicit_gimbal_fov else "",
            "HasExplicitGimbalFov": r.has_explicit_gimbal_fov,
            "SeekerPassiveRangeNm": fmt_opt(r.seeker_passive_range_nm),
            "SeekerActiveRangeNm": fmt_opt(r.seeker_active_range_nm),
            "SharedSensorLink": r.shared_sensor_link,
            "TargetMemory": r.target_memory,
            "InsDriftDegPerMin": fmt_opt(r.ins_drift) if r.has_explicit_ins_drift else "",
            "HasExplicitInsDrift": r.has_explicit_ins_drift,
            "MaxVelocityKt": fmt_opt(r.max_velocity_kt),
            "MaxLaunchRangeNm": fmt_opt(r.max_launch_range_nm),
            "InVanillaBaseGame": r.in_vanilla,
            "InActiveLoadOrder": r.in_active_load_order,
            "SourceModName": r.source_mod_name,
            "SourceWorkshopId": r.source_workshop_id,
        })
    write_csv(args.out_dir / "04_TV_EO_Seekers.csv", tv_fields, tv_rows)

    # 5. Laser Seekers: 05_Laser_Seekers.csv
    laser_fields = [
        "FileName", "DisplayName", "Type", "TargetType", "SecondaryTargetType",
        "LandAttackCapability", "GuidanceType", "LandAttackGuidanceType", "VesselAttackGuidanceType",
        "MidCourseCorrection", "SeekerFovWideDeg", "SeekerFovNarrowDeg", "SeekerGimbalFovDeg", "HasExplicitGimbalFov",
        "SeekerPassiveRangeNm", "MaxGuidedCorrectionM", "TargetMemory",
        "MaxVelocityKt", "MaxLaunchRangeNm",
        "InVanillaBaseGame", "InActiveLoadOrder", "SourceModName", "SourceWorkshopId",
    ]
    laser_rows = []
    for r in sorted_recs:
        if "LaserHoming" not in (r.guidance_type, r.land_attack_guidance, r.vessel_attack_guidance):
            continue
        laser_rows.append({
            "FileName": r.file_name,
            "DisplayName": r.display_name,
            "Type": r.ammo_type,
            "TargetType": r.target_type,
            "SecondaryTargetType": r.secondary_target_type,
            "LandAttackCapability": r.land_attack_capability,
            "GuidanceType": r.guidance_type,
            "LandAttackGuidanceType": r.land_attack_guidance,
            "VesselAttackGuidanceType": r.vessel_attack_guidance,
            "MidCourseCorrection": r.mid_course_correction,
            "SeekerFovWideDeg": fmt_opt(r.seeker_fov_wide),
            "SeekerFovNarrowDeg": fmt_opt(r.seeker_fov_narrow),
            "SeekerGimbalFovDeg": fmt_opt(r.seeker_gimbal_fov) if r.has_explicit_gimbal_fov else "",
            "HasExplicitGimbalFov": r.has_explicit_gimbal_fov,
            "SeekerPassiveRangeNm": fmt_opt(r.seeker_passive_range_nm),
            "MaxGuidedCorrectionM": fmt_opt(r.max_guided_correction_m),
            "TargetMemory": r.target_memory,
            "MaxVelocityKt": fmt_opt(r.max_velocity_kt),
            "MaxLaunchRangeNm": fmt_opt(r.max_launch_range_nm),
            "InVanillaBaseGame": r.in_vanilla,
            "InActiveLoadOrder": r.in_active_load_order,
            "SourceModName": r.source_mod_name,
            "SourceWorkshopId": r.source_workshop_id,
        })
    write_csv(args.out_dir / "05_Laser_Seekers.csv", laser_fields, laser_rows)

    # 6. Anti-Radiation Seekers: 06_ARM_Seekers.csv
    arm_fields = [
        "FileName", "DisplayName", "TargetType", "GuidanceType",
        "SecondaryPassiveRadarGuidanceType", "PassiveRadarGuidanceFrequencies", "IniFrequency",
        "SeekerPassiveRangeNm", "SeekerActiveRangeNm",
        "SeekerFovWideDeg", "SeekerFovNarrowDeg", "SeekerGimbalFovDeg", "HasExplicitGimbalFov",
        "TargetMemory", "ARSeekerDeviationCoefficient",
        "MaxVelocityKt", "MaxLaunchRangeNm",
        "InVanillaBaseGame", "InActiveLoadOrder", "SourceModName", "SourceWorkshopId",
    ]
    arm_rows = []
    for r in sorted_recs:
        if r.guidance_type != "AntiRadiationHoming" and r.secondary_passive_radar.lower() != "full":
            continue
        arm_rows.append({
            "FileName": r.file_name,
            "DisplayName": r.display_name,
            "TargetType": r.target_type,
            "GuidanceType": r.guidance_type,
            "SecondaryPassiveRadarGuidanceType": r.secondary_passive_radar,
            "PassiveRadarGuidanceFrequencies": r.passive_radar_freqs,
            "IniFrequency": r.frequency,
            "SeekerPassiveRangeNm": fmt_opt(r.seeker_passive_range_nm),
            "SeekerActiveRangeNm": fmt_opt(r.seeker_active_range_nm),
            "SeekerFovWideDeg": fmt_opt(r.seeker_fov_wide),
            "SeekerFovNarrowDeg": fmt_opt(r.seeker_fov_narrow),
            "SeekerGimbalFovDeg": fmt_opt(r.seeker_gimbal_fov) if r.has_explicit_gimbal_fov else "",
            "HasExplicitGimbalFov": r.has_explicit_gimbal_fov,
            "TargetMemory": r.target_memory,
            "ARSeekerDeviationCoefficient": fmt_opt(r.ar_deviation_coeff),
            "MaxVelocityKt": fmt_opt(r.max_velocity_kt),
            "MaxLaunchRangeNm": fmt_opt(r.max_launch_range_nm),
            "InVanillaBaseGame": r.in_vanilla,
            "InActiveLoadOrder": r.in_active_load_order,
            "SourceModName": r.source_mod_name,
            "SourceWorkshopId": r.source_workshop_id,
        })
    write_csv(args.out_dir / "06_ARM_Seekers.csv", arm_fields, arm_rows)

    # 7. Countermeasures: 07_Countermeasures.csv (Chaff, Flares, Active RF Air Decoys)
    cm_fields = [
        "FileName", "DisplayName", "Type", "TargetType", "IsAirDecoy", "MatchLauncherRCS",
        "SpoofChance", "DefensiveEffectTimeSec", "ReactionRangeNm", "LifeTimeSec",
        "RcsRaw", "IrSignatureRaw",
        "InVanillaBaseGame", "InActiveLoadOrder", "SourceCount", "SourceModName", "SourceWorkshopId",
    ]
    cm_rows = []
    for c in sorted(cm_records.values(), key=lambda x: (x.ammo_type, x.file_name.lower())):
        cm_rows.append({
            "FileName": c.file_name,
            "DisplayName": c.display_name,
            "Type": c.ammo_type,
            "TargetType": c.target_type,
            "IsAirDecoy": c.is_air_decoy,
            "MatchLauncherRCS": c.match_launcher_rcs,
            "SpoofChance": fmt_opt(c.spoof_chance),
            "DefensiveEffectTimeSec": fmt_opt(c.defensive_effect_time_sec),
            "ReactionRangeNm": fmt_opt(c.reaction_range_nm),
            "LifeTimeSec": fmt_opt(c.lifetime_sec),
            "RcsRaw": c.rcs_raw,
            "IrSignatureRaw": c.ir_signature_raw,
            "InVanillaBaseGame": c.in_vanilla,
            "InActiveLoadOrder": c.in_active_load_order,
            "SourceCount": c.source_count,
            "SourceModName": c.source_mod_name,
            "SourceWorkshopId": c.source_workshop_id,
        })
    write_csv(args.out_dir / "07_Countermeasures.csv", cm_fields, cm_rows)

    # 8. Laser Designators: 08_Laser_Designators.csv
    ld_fields = [
        "SensorName", "MaxRangeNm", "NightCapable", "TargetChannels", "WeaponChannels",
        "InVanillaBaseGame", "InActiveLoadOrder", "SourceCount", "SourceModName", "SourceWorkshopId",
    ]
    ld_rows = []
    for ld in sorted(laser_des_records.values(), key=lambda x: x.sensor_name.lower()):
        ld_rows.append({
            "SensorName": ld.sensor_name,
            "MaxRangeNm": fmt_opt(ld.max_range_nm),
            "NightCapable": ld.night_capable,
            "TargetChannels": ld.target_channels,
            "WeaponChannels": ld.weapon_channels,
            "InVanillaBaseGame": ld.in_vanilla,
            "InActiveLoadOrder": ld.in_active_load_order,
            "SourceCount": ld.source_count,
            "SourceModName": ld.source_mod_name,
            "SourceWorkshopId": ld.source_workshop_id,
        })
    write_csv(args.out_dir / "08_Laser_Designators.csv", ld_fields, ld_rows)

    # Print summary audit stats
    active_master = sum(1 for r in master_rows if r["InActiveLoadOrder"])
    rf_ini_gimbal = sum(1 for r in rf_rows if r["GimbalProvenance"] == "INI")
    rf_cited_gimbal = sum(1 for r in rf_rows if r["GimbalProvenance"] == "Cited")
    rf_fallback_gimbal = sum(1 for r in rf_rows if r["GimbalProvenance"] == "Fallback")
    rf_true_aesa = sum(1 for r in rf_rows if r["AntennaKind"] == "ElectronicallySteered")
    rf_mech_gen4 = sum(1 for r in rf_rows if r["RfEccmGeneration"] == "AesaDigital" and r["AntennaKind"] == "Mechanical")
    cm_air_decoys = sum(1 for c in cm_rows if c["IsAirDecoy"])

    print(f"Scanned {len(roots)} content roots ({total_ini_scanned} ammo INIs, {total_sensor_files_scanned} sensor INIs; {len(active_mods)} active mods in usersettings.ini)")
    print(f"01_All_Guided_Munitions.csv : {len(master_rows)} unique guided munitions ({active_master} in active load order)")
    print(f"02_RF_Seekers.csv           : {len(rf_rows)} RF seekers (True AESA: {rf_true_aesa}, Adv Digital Mechanical: {rf_mech_gen4})")
    print(f"   RF Gimbal Provenance     : INI={rf_ini_gimbal}, Cited={rf_cited_gimbal}, Fallback={rf_fallback_gimbal}")
    print(f"03_IR_IIR_Seekers.csv       : {len(ir_rows)} IR/IIR seekers")
    print(f"04_TV_EO_Seekers.csv        : {len(tv_rows)} TV/EO seekers")
    print(f"05_Laser_Seekers.csv        : {len(laser_rows)} Laser seekers")
    print(f"06_ARM_Seekers.csv          : {len(arm_rows)} ARM / Dual-Mode ARM seekers")
    print(f"07_Countermeasures.csv      : {len(cm_rows)} countermeasures ({cm_air_decoys} active AirDecoys)")
    print(f"08_Laser_Designators.csv    : {len(laser_des_records)} laser designators")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
