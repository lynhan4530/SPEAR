#!/usr/bin/env python3
"""
tools/scan_radar_catalog.py

Scans Vanilla Sea Power + installed Steam Workshop systems/sensors.ini (and
systems/sensors/*.ini) files, cross-references data/ew_tables/radar_eccm_profiles.csv
and data/cec_tables/05_Radars.csv, and writes deterministic audit-ready tables under
data/radar_tables/:
  01_Radar_Profiles.csv — Orthogonal AntennaKind x SignalClass + capabilities
  README.md             — Schema, counts, and regeneration instructions

Zero external dependencies (Python 3 stdlib only).
"""

from __future__ import annotations

import argparse
import csv
import re
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
from typing import Dict, List, Optional, Set, Tuple

DEFAULT_GAME_DIR = Path(r"G:\Program Files (x86)\Steam\steamapps\common\Sea Power")
DEFAULT_WORKSHOP_DIR = Path(r"G:\Program Files (x86)\Steam\steamapps\workshop\content\1286220")
PROJECT_ROOT = Path(__file__).resolve().parent.parent
EW_RADAR_CSV = PROJECT_ROOT / "data" / "ew_tables" / "radar_eccm_profiles.csv"
CEC_RADAR_CSV = PROJECT_ROOT / "data" / "cec_tables" / "05_Radars.csv"
OUT_DIR = PROJECT_ROOT / "data" / "radar_tables"

RADAR_TYPES = {"search", "directedsearch", "targeting"}


@dataclass
class RadarEntry:
    section_name: str
    radar_type: str = "Search"
    role: str = "AirAndSurface"
    raw_band: str = ""
    normalized_band: str = ""
    ini_lookdown_mult: float = 1.0
    max_range_km: float = 0.0
    beam_width_deg: float = 0.0
    can_detect_periscope: bool = False
    is_3d: bool = False
    is_awacs: bool = False
    is_slaved_illuminator: bool = False
    is_maritime_periscope_optimized: bool = False
    antenna_kind: str = "Mechanical2D"
    signal_class: str = "NonCoherentPulse"
    array_topology: str = "None"
    face_azimuth_offset_deg: float = 0.0
    face_cant_deg: float = 0.0
    max_elevation_deg: float = 55.0
    source_mod: str = "Vanilla"
    is_vanilla: bool = False


def clean_value(raw: str) -> str:
    # Strip // comments (avoiding URLs; sensors.ini uses // comments).
    idx = raw.find("//")
    if idx >= 0:
        raw = raw[:idx]
    return raw.strip()


def parse_float(raw: str, default: float = 0.0) -> float:
    cleaned = clean_value(raw)
    if not cleaned:
        return default
    # Handle commas or trailing units, including leading-dot floats like ".9"
    m = re.match(r"[-+]?(?:\d+(?:\.\d+)?|\.\d+)", cleaned)
    if not m:
        return default
    try:
        return float(m.group(0))
    except ValueError:
        return default


def parse_bool(raw: str, default: bool = False) -> bool:
    cleaned = clean_value(raw).lower()
    if cleaned in ("true", "1", "yes"):
        return True
    if cleaned in ("false", "0", "no"):
        return False
    return default


def normalize_band(raw: str) -> str:
    s = clean_value(raw)
    if "#" in s:
        s = s.split("#", 1)[0]
    if "," in s:
        s = s.split(",", 1)[0]
    s = s.strip().lower().replace("_", "-").replace(" ", "")
    if not s:
        return ""
    # Handle common NATO/IEEE band aliases
    exact = {
        "vhf-band": "VHF-Band", "vhf": "VHF-Band", "a-band": "VHF-Band", "b-band": "VHF-Band",
        "uhf-band": "UHF-Band", "uhf": "UHF-Band", "c-band-nato": "UHF-Band",
        "l-band": "L-Band", "l": "L-Band", "d-band": "L-Band",
        "s-band": "S-Band", "s": "S-Band", "e-band": "S-Band", "f-band": "S-Band", "e/f-band": "S-Band",
        "c-band": "C-Band", "c": "C-Band", "g-band": "C-Band", "h-band": "C-Band",
        "x-band": "X-Band", "x": "X-Band", "i-band": "X-Band", "j-band": "X-Band", "i/j-band": "X-Band",
        "ku-band": "Ku-Band", "ku": "Ku-Band",
        "k-band": "K-Band", "k": "K-Band",
        "ka-band": "Ka-Band", "ka": "Ka-Band", "mmw": "Ka-Band",
    }
    if s in exact:
        return exact[s]
    if "vhf" in s:
        return "VHF-Band"
    if "uhf" in s:
        return "UHF-Band"
    if "ka-band" in s or "kaband" in s:
        return "Ka-Band"
    if "ku-band" in s or "kuband" in s:
        return "Ku-Band"
    if "k-band" in s or "kband" in s:
        return "K-Band"
    if "x-band" in s or "xband" in s or "i-band" in s or "j-band" in s:
        return "X-Band"
    if "c-band" in s or "cband" in s or "g-band" in s:
        return "C-Band"
    if "s-band" in s or "sband" in s or "e-band" in s or "f-band" in s:
        return "S-Band"
    if "l-band" in s or "lband" in s or "d-band" in s:
        return "L-Band"
    return ""


def parse_ini_sections(path: Path) -> Dict[str, Dict[str, str]]:
    sections: Dict[str, Dict[str, str]] = {}
    current: Optional[str] = None
    try:
        text = path.read_text(encoding="utf-8", errors="replace")
    except OSError:
        return sections
    for line in text.splitlines():
        s = line.strip()
        if not s or s.startswith(";") or s.startswith("#") or s.startswith("//"):
            continue
        if s.startswith("[") and "]" in s:
            name = s[1:s.index("]")].strip()
            if name:
                current = name
                sections.setdefault(current, {})
            continue
        if current is None or "=" not in s:
            continue
        key, val = s.split("=", 1)
        k = key.strip().lower()
        sections[current][k] = clean_value(val)
    return sections


def load_mod_name(mod_dir: Path) -> str:
    info = mod_dir / "_info.ini"
    if info.exists():
        secs = parse_ini_sections(info)
        for sec in secs.values():
            name = sec.get("name", "")
            if name:
                return name
    return f"Workshop_{mod_dir.name}"


def load_ew_radar_table() -> Dict[str, Dict[str, str]]:
    data: Dict[str, Dict[str, str]] = {}
    if not EW_RADAR_CSV.exists():
        return data
    with EW_RADAR_CSV.open("r", encoding="utf-8", errors="replace", newline="") as f:
        for row in csv.DictReader(f):
            name = (row.get("SectionName") or "").strip()
            if name:
                data[name.lower()] = row
    return data


def load_cec_radar_table() -> Dict[str, Dict[str, str]]:
    data: Dict[str, Dict[str, str]] = {}
    if not CEC_RADAR_CSV.exists():
        return data
    with CEC_RADAR_CSV.open("r", encoding="utf-8", errors="replace", newline="") as f:
        for row in csv.DictReader(f):
            name = (row.get("EntityId") or "").strip()
            if name:
                data[name.lower()] = row
    return data


def normalize_role(raw: str) -> str:
    s = clean_value(raw).lower()
    if s in ("air",):
        return "Air"
    if s in ("surface",):
        return "Surface"
    if s in ("airandsurface", "surfaceandair"):
        return "AirAndSurface"
    return "AirAndSurface"


def normalize_radar_type(raw: str) -> str:
    s = clean_value(raw).lower()
    if s == "directedsearch":
        return "DirectedSearch"
    if s == "targeting":
        return "Targeting"
    return "Search"


def contains_any(name: str, tokens: Tuple[str, ...]) -> bool:
    n_len = len(name)
    for t in tokens:
        start = 0
        t_len = len(t)
        t_ends_digit = t_len > 0 and t[-1].isdigit()
        while True:
            idx = name.find(t, start)
            if idx < 0:
                break
            end = idx + t_len
            if not t_ends_digit or end >= n_len or not name[end].isdigit():
                return True
            start = idx + 1
    return False


AESA_TOKENS = (
    "aesa", "spy-3", "spy3", "spy-4", "spy4", "spy-6", "spy6", "spy-7", "spy7", "spy-1e",
    "type_346", "type346", "type 346", "ljg-346", "ljg-xx",
    "apg-77", "apg77", "apg-79", "apg79", "apg-81", "apg81", "apg-82", "apg82", "apg-83", "apg83", "apg-85", "apg85",
    "apg-63(v)2", "apg-63(v)3", "apg-63(v)4", "j/apg-2", "sps-550",
    "sampson", "smart-l", "smart_l", "s1850m", "apar", "ceafar", "ceamount", "ceaops",
    "klj-5", "klj-7a", "klj-10a", "klj-11a",
    "klj-15", "klj-16", "klj-35", "klj-50", "klc-5", "klc-500", "klc-600", "klc-7", "kj-3000", "kj3000", "type88", "ljq-368", "ljg-368", "ljq-384", "mesa", "n036",
    "rbe2-aa", "rbe2_aa", "rbe2aa", "caesar", "captor-e", "el/m-2052", "e/lm-2052", "elm-2052", "elm-2248",
    "apy-9", "fcs-3", "fcs3", "ops-24", "ops24", "ops-50", "ops50", "opy-1", "opy-2",
    "kronos", "mfra", "seafire", "sea_fire", "sea-fire", "997", "artisan",
    "ns100", "ns200", "sm400", "trs-4d", "5p20k", "5p-20k", "poliment", "seastar", "es-05", "raven",
    "zhuk-ae", "zhuk-a", "erieye", "seaspray_7500e", "seaspray5000e", "searchmaster",
    "fps-117", "fps117", "seagiraffe_4a", "seagiraffe_1x", "lanza-n", "gf300",
    "1893", "apq-181", "spexer_2000", "1l122", "seabee_search", "hq-11_radar",
    "jz-8_pod_sar", "y-9dz_sar", "klc-3c", "ljg-316a", "ljq-36x",
    "sas_f-15ex", "sas_f-35", "sas_fa-18", "prisma_25x", "apg-87", "type_1493",
)

PESA_TOKENS = (
    "pesa", "spy-1", "spy1", "sps-32", "sps-33", "fps-108",
    "top_dome", "topdome", "30n6", "92n6", "grave_stone", "big_bird", "bigbird",
    "64n6", "5n64", "91n6e", "36h6", "96l6", "9s36", "1rs2-1",
    "mpq-53", "mpq-65", "mpq-64", "mpq64",
    "zaslon", "n011m", "irbis", "ht-233", "ht233", "arabel", "empar", "herakles", "tomb_stone",
    "tombstone", "flap_lid", "flaplid", "sky_watch", "skywatch", "mars_passat", "apg-76", "bars",
    "5p27", "5p-27", "furke", "rfn_mf_rlk", "slc-14", "h-200", "h200",
    "apq-164", "e-801", "trs-3d", "mrr3d", "mrr_3d", "sea_giraffe_amb", "seagiraffe_amb", "elm-2238",
    "klc-3b", "hq-17_search", "scrum_half2_search",
)

CIWS_RADAR_TOKENS = (
    "mk15_blk", "mk_15_blk", "phalanx", "goalkeeper", "searam", "sea_ram", "ciws",
)

SLAVED_ILLUMINATOR_TOKENS = (
    "spg-62", "spg62", "spy_illum", "spy-illum", "type_346_illum", "type346_illum",
    "fcs3a_illuminator", "fcs-3a_illuminator",
)

MPA_PERISCOPE_TOKENS = (
    "aps-115", "aps-116", "aps-124", "aps-134", "aps-137", "aps-143", "aps-147", "aps-153",
    "aps-154", "apy-10", "apy_10", "sea_spray", "seaspray", "seaspray5000e", "searchwater", "searchmaster",
    "ocean_master", "iguane", "agrion",
    "rdr-1500", "ospray", "osprey", "telephonics", "osminog", "berkut", "novella",
    "morskoi_zmei", "korshun", "klc-1", "klc-3", "klc-11", "aps-504",
)

AWACS_TOKENS = (
    "aps-20", "aps-96", "aps-125", "aps-138", "aps-145", "apy-1", "apy_1", "apy-2", "apy_2", "apy-9", "apy_9",
    "mesa", "erieye", "klc-5", "klc-500", "klc-600", "klc-7", "kj-200", "kj-500", "kj-600", "kj-2000", "kj-3000", "kj3000", "type88",
    "shmel", "e-801", "aewc", "awacs", "searchwater_aew", "searchwater_asac",
    "e-700", "klc-4", "skymaster",
)

MODERN_DIG_PD_TOKENS = (
    "apg-63(v)", "apg-65", "apg-68", "apg-70", "apg-71", "apg-73", "apy-2", "apy_2", "apy-10", "apy_10",
    "aps-138", "aps-145",
    "n010", "zhuk", "rdy", "rdi", "captor", "blue_vixen", "bluevixen", "foxhunter", "ps-05",
    "sea_giraffe", "seagiraffe", "smart-s", "smarts", "mw-08", "mw08", "trs-3d", "trs3d", "mrr3d", "mrr_3d",
    "spq-9b", "sps-48e", "sps-48f", "sps-48g",
    "type_997", "type997", "spy-1d", "spy-1f", "92n6", "grave_stone", "30n6e2", "5p20k", "5p-20k", "poliment",
    "irbis", "n011m",
    "zaslon-m", "empar", "arabel", "herakles", "ht-233", "klj-", "ljg-368", "ljq-368",
    "ljq-382", "type_382", "type 382", "ljq-384", "5p27", "5p-27", "furke", "fregat_m2", "mr760", "fregat_ma", "1893",
    "1493", "e-801", "36h6", "96l6", "91n6e", "9s36", "slc-14", "shmel-m", "mpq-65",
    "columbus_mk3", "klc-3b", "hq-17_search", "scrum_half2_search",
)

EARLY_PD_TOKENS = (
    "awg-9", "awg-10", "awg-11", "awg-12", "apg-59", "apg-63", "apg-66", "n001", "n019",
    "sapfir-23", "sapfir23", "saphir-23", "saphir-25", "sapfir-25",
    "high_lark", "highlark", "zaslon", "spy-1a", "spy-1b", "spy-1", "top_dome", "topdome",
    "30n6", "big_bird", "bigbird", "64n6", "5n64", "mpq-53", "fps-108",
    "apy-1", "apy_1", "aps-125", "shmel", "cross_sword", "crosssword",
    "flap_lid", "flaplid", "tin_shield", "tinshield", "pat_hand", "pathand",
    "fcs-2", "sky_watch", "fps-117", "mk-23_tas", "mk23_tas",
    "type967", "type_967", "type996", "type_996", "aws-9", "clam_shell", "3r95", "scrum_half_search",
)

MTI_TOKENS = (
    "sps-49", "sps-48", "sps-52", "sps-58", "sps-65", "sps-39", "sps-30", "sps-32", "sps-33",
    "tps-43", "tps-63", "aps-96", "apq-161", "blindfire",
    "lw-08", "lw08", "da-05", "da05", "da-08", "da08",
    "type_992", "type992", "type_1022", "type1022", "drbv-15", "drbv-26", "drbv-51",
    "top_steer", "top_pair", "top_sail", "top_plate", "topplate", "pozitiv", "5p26", "5p-26", "mr-352", "sps-50", "spn-46", "aries_par",
    "long_track", "straight_flush", "spg-51", "spg-55", "spg-60", "spg-62",
    "mk-92", "mk92", "mk-95", "mk95", "mk-115", "mk115", "front_dome",
    "peel_group", "head_lights", "pop_group", "fan_song", "low_blow", "stir", "wm-25", "wm25",
    "kite_screech", "bass_tilt", "spq-9", "ops-14", "ops-12", "ljq-364", "type_364",
    "type_382", "type_909", "type909", "ljq-381", "mr650", "mr750", "mr850", "ylc-18", "ljp-341", "ljp-342", "ljp-343", "eye_bowl", "band_stand",
    "scoop_pair", "plinth_net", "front_door", "square_pair", "snap_shot", "round_top",
    "four_eyes", "top_bow", "rtn-10", "drbc-32", "cyrano_iv", "fcs-1", "searchwater",
)

PULSE_TOKENS = (
    "sps-40", "sps-43", "sps-10", "sps-55", "sps-67", "ln-66", "nav_radar", "palm_frond",
    "pot_drum", "square_tie", "skin_head", "snoop_", "spoon_rest", "knife_rest", "tall_king",
    "bar_lock", "flat_face", "head_net", "slim_net", "strut_", "big_net", "top_through",
    "top_trough", "apq-72", "apq-109", "apq-113", "apq-120", "apq-144", "apq-153",
    "blue_fox", "bluefox", "smerch-a", "rp-15", "rp-21", "rp-22", "jl-7", "jay_bird", "aida-2",
    "cyrano_i", "cyrano_ii", "type965", "type_965",
    "lw-01", "lw-02", "da-01", "da-02", "zw-01", "ops-11", "ops-17", "ops-18", "ljq-515",
    "ljq-517", "ljq-354", "ljq-351", "ljq-353", "ljq-358", "ljq-752", "muff_cob",
    "hawk_screech", "owl_screech", "drum_tilt", "peel_pair", "pot_head", "zps-", "gmsr",
)


def classify_entry(
    entry: RadarEntry,
    ew_row: Optional[Dict[str, str]],
    cec_row: Optional[Dict[str, str]],
) -> None:
    n = entry.section_name.lower()
    ew_tier = (ew_row.get("EccmTier") or "").strip().lower() if ew_row else ""
    ew_is3d = (ew_row.get("Is3D") or "").strip().lower() == "true" if ew_row else False
    cec_awacs = False
    if cec_row:
        cap = (cec_row.get("CecRoleOrCapability") or "").lower()
        if "awacs: true" in cap:
            cec_awacs = True

    entry.is_3d = ew_is3d or entry.radar_type in ("Targeting", "DirectedSearch")
    entry.is_awacs = cec_awacs or contains_any(n, AWACS_TOKENS)
    if "searchwater" in n and not contains_any(n, ("aew", "asac")):
        entry.is_awacs = False
    if contains_any(n, ("apy-10", "apy_10")):
        entry.is_awacs = False
    entry.is_slaved_illuminator = contains_any(n, SLAVED_ILLUMINATOR_TOKENS)
    entry.is_maritime_periscope_optimized = contains_any(n, MPA_PERISCOPE_TOKENS)

    # AntennaKind — strictly physical antenna hardware (NEVER infer PESA from EW's coarse ECCM tier!)
    if contains_any(n, AESA_TOKENS) or (ew_tier == "aesa" and not contains_any(n, ("herakles",))):
        entry.antenna_kind = "Aesa"
        entry.is_3d = True
    elif contains_any(n, PESA_TOKENS):
        entry.antenna_kind = "Pesa"
        entry.is_3d = True
    elif entry.is_3d:
        entry.antenna_kind = "Mechanical3D"
    else:
        entry.antenna_kind = "Mechanical2D"

    # Explicit real-world antenna hardware corrections:
    # - Mechanically scanned slotted arrays & Cassegrain dishes stay Mechanical3D.
    if contains_any(n, ("awg-9", "awg-10", "awg-11", "awg-12", "apg-71", "apg-73", "apg-65", "apg-68", "apg-70", "apg-66",
                        "apy-1", "apy_1", "apy-2", "apy_2", "apy-10", "apy_10",
                        "n001", "n019", "sps-48", "sps-52", "sps-39", "sps-30", "head_net_c", "top_steer", "top_plate", "top_sail",
                        "fregat", "ljq-381", "ljq-382", "type_382", "type 382", "tin_shield", "tinshield", "tps-27", "fps-6", "fps-49",
                        "mr650", "mr750", "mr760", "mr850", "type 984", "type_984", "drbi-10", "ylc-18",
                        "clam_shell", "cross_sword_search", "3r95", "type277q", "type_277q",
                        "pozitiv", "5p26", "5p-26", "mr-352", "sps-50", "columbus_mk3", "scrum_half_search", "spn-46", "aries_par",
                        "mw-08", "mw08", "smart-s", "smarts", "thomson-rd", "shmel",
                        "type996", "type_996", "aws-9", "blindfire")):
        if not contains_any(n, ("aesa", "(v)2", "(v)3", "(v)4")):
            entry.antenna_kind = "Mechanical3D"
            entry.is_3d = True
    elif contains_any(n, ("apg-63",)) and not contains_any(n, ("(v)2", "(v)3", "(v)4", "aesa")):
        entry.antenna_kind = "Mechanical3D"
        entry.is_3d = True
    elif contains_any(n, ("da-08", "da08", "drbv-26", "spq-9b")):
        entry.antenna_kind = "Mechanical2D"
        entry.is_3d = False
    elif contains_any(n, ("herakles", "empar", "arabel", "spy-1a", "spy-1b", "spy-1d", "spy-1f", "spy-1k",
                          "sps-32", "sps-33", "fps-108",
                          "top_dome", "zaslon", "30n6", "92n6", "big_bird", "mpq-53", "mpq-65")):
        if not contains_any(n, ("aesa", "spy-1e")):
            entry.antenna_kind = "Pesa"
            entry.is_3d = True

    # SignalClass (orthogonal to AntennaKind!)
    if entry.antenna_kind == "Aesa":
        entry.signal_class = "ModernDigitalPd"
    elif contains_any(n, MODERN_DIG_PD_TOKENS):
        entry.signal_class = "ModernDigitalPd"
    elif contains_any(n, EARLY_PD_TOKENS):
        entry.signal_class = "EarlyPulseDoppler"
    elif contains_any(n, MTI_TOKENS):
        entry.signal_class = "Mti"
    elif contains_any(n, PULSE_TOKENS):
        entry.signal_class = "NonCoherentPulse"
    elif entry.antenna_kind == "Pesa":
        entry.signal_class = "EarlyPulseDoppler"
    elif entry.radar_type == "Targeting":
        entry.signal_class = "Mti"
    elif entry.is_maritime_periscope_optimized:
        entry.signal_class = "Mti"
    elif entry.role == "Surface":
        entry.signal_class = "NonCoherentPulse"
    elif entry.radar_type == "DirectedSearch" and 0.80 <= entry.ini_lookdown_mult < 0.999:
        entry.signal_class = "ModernDigitalPd"
    elif entry.radar_type == "DirectedSearch" and 0.60 <= entry.ini_lookdown_mult < 0.999:
        entry.signal_class = "EarlyPulseDoppler"
    elif entry.radar_type == "DirectedSearch" and 0.01 < entry.ini_lookdown_mult <= 0.25:
        entry.signal_class = "NonCoherentPulse"
    elif ew_tier == "monopulse" or entry.is_3d:
        entry.signal_class = "Mti"
    else:
        entry.signal_class = "NonCoherentPulse"

    # Note: AN/SPG-62 is a slaved CW illuminator; mark its signal class cleanly as Mti/CW-tracking.
    if entry.is_slaved_illuminator:
        entry.antenna_kind = "Mechanical3D"
        entry.signal_class = "Mti"
        entry.is_3d = True

    # Point-defense CIWS radars (Phalanx Mk 15, Goalkeeper, SeaRAM) are 3D high-elevation trackers (+85 deg),
    # even when Workshop packs author them with Type=Search.
    is_ciws_radar = contains_any(n, CIWS_RADAR_TOKENS)
    if is_ciws_radar and entry.antenna_kind in ("Mechanical2D", "Mechanical3D"):
        entry.antenna_kind = "Mechanical3D"
        entry.is_3d = True
        if entry.signal_class == "NonCoherentPulse":
            entry.signal_class = "Mti" if "blk0" in n else "EarlyPulseDoppler"

    # ArrayTopology, FaceAzimuthOffsetDeg, FaceCantDeg (strict precedence order!)
    if entry.antenna_kind in ("Mechanical2D", "Mechanical3D"):
        entry.array_topology = "None"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 0.0
    elif contains_any(n, ("erieye",)):
        entry.array_topology = "SideLookingDual"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 0.0
    elif contains_any(n, ("mesa",)):
        entry.array_topology = "SideLookingEndfire"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 0.0
    elif contains_any(n, ("ceafar",)):
        entry.array_topology = "SixFaceFixed"
        entry.face_azimuth_offset_deg = 30.0
        entry.face_cant_deg = 15.0
    elif contains_any(n, ("klc-5", "klc-500", "kj-3000", "kj3000", "type88")):
        entry.array_topology = "ThreeFaceFixed"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 0.0
    elif contains_any(n, ("spy-3", "spy3", "spy-4", "spy4", "spy-6(v)3", "spy-6(v3)")):
        entry.array_topology = "ThreeFaceFixed"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 15.0
    elif contains_any(n, ("sps-32", "sps-33")):
        entry.array_topology = "FourFaceFixed"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 0.0
    elif contains_any(n, (
        "spy-1", "spy1", "spy-6(v)1", "spy-6(v1)", "spy-6(v)4", "spy-6(v4)", "spy-7", "spy7",
        "apar", "type_346", "type346", "type 346", "ljg-346",
        "5p-20k", "5p20k", "poliment", "mf rlk", "rfn_mf_rlk",
        "seafire", "sea_fire", "sea-fire", "ceamount",
        "opy-1", "opy-2", "ops-50", "ops50", "fcs-3", "fcs3",
        "elm-2248", "sm400", "seastar", "trs-4d_nr", "seagiraffe_4a_nr",
        "mars_passat", "sky_watch", "skywatch", "ljq-36x", "prisma_25x", "spexer_2000",
    )):
        entry.array_topology = "FourFaceFixed"
        entry.face_azimuth_offset_deg = 45.0
        entry.face_cant_deg = 15.0
    elif contains_any(n, ("captor-e", "irbis", "n011m", "ps-05", "es-05", "raven")):
        entry.array_topology = "RepositionableFace"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 0.0
    elif contains_any(n, (
        "spy-6(v)2", "spy-6(v2)", "seaspray", "searchmaster", "fps-117", "fps117",
        "sampson", "herakles", "empar", "arabel", "trs-4d", "trs-3d",
        "seagiraffe", "sea_giraffe", "smart-l", "smart_l", "s1850m",
        "big_bird", "bigbird", "91n6e", "36h6", "9s36", "1rs2-1",
        "top_dome", "topdome", "30n6", "92n6", "grave_stone", "96l6",
        "mpq-64", "mpq64", "5p-27", "5p27", "furke", "ops-24", "ops24",
        "lanza-n", "gf300", "ceaops", "mrr3d", "mrr_3d", "elm-2238",
        "artisan", "997", "kronos", "apy-9", "apy_9", "klc-600", "klc-7", "e-801",
        "tombstone", "tomb_stone", "flap_lid", "flaplid", "ns100", "ns200",
        "mfra", "sps-550", "ljg-xx", "ljq-368", "ljg-368", "ljq-384", "1l122", "seabee_search", "hq-11_radar",
        "klc-3b", "klc-3c", "ljg-316a", "hq-17_search", "scrum_half2_search", "ht-233", "ht233", "h-200", "h200", "slc-14",
        "mpq-53", "mpq-65",
    )):
        entry.array_topology = "RotatingPhasedArray"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 0.0 if (entry.is_awacs or entry.is_maritime_periscope_optimized) else 15.0
    elif entry.radar_type in ("DirectedSearch", "Targeting"):
        entry.array_topology = "SingleFixedFace"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 0.0
    else:
        entry.array_topology = "RotatingPhasedArray"
        entry.face_azimuth_offset_deg = 0.0
        entry.face_cant_deg = 0.0 if (entry.is_awacs or entry.is_maritime_periscope_optimized) else 15.0

    # MaxElevationDeg
    is_bmd = ("bmd" in n) or contains_any(n, ("spy-6(v)1", "spy-6(v1)", "spy-6(v)4", "spy-6(v4)", "spy-7", "spy7", "smart_l_mm"))
    if entry.is_awacs and not entry.is_maritime_periscope_optimized:
        entry.max_elevation_deg = 30.0
    elif is_bmd:
        entry.max_elevation_deg = 83.0
    elif is_ciws_radar:
        entry.max_elevation_deg = 85.0
    elif entry.radar_type == "Targeting":
        if entry.array_topology in ("FourFaceFixed", "SixFaceFixed", "ThreeFaceFixed"):
            entry.max_elevation_deg = 80.0
        else:
            entry.max_elevation_deg = 85.0
    elif entry.array_topology in ("FourFaceFixed", "SixFaceFixed", "ThreeFaceFixed", "SingleFixedFace", "RepositionableFace"):
        entry.max_elevation_deg = 80.0
    elif entry.array_topology == "RotatingPhasedArray":
        entry.max_elevation_deg = 78.0
    elif entry.antenna_kind == "Mechanical3D":
        entry.max_elevation_deg = 70.0
    else:
        entry.max_elevation_deg = 55.0

    # Band fallback from EW table or heuristics if sensors.ini omitted/used alias
    if not entry.normalized_band and ew_row:
        entry.normalized_band = normalize_band(ew_row.get("NormalizedBand") or "")
    if not entry.normalized_band:
        if entry.radar_type == "Targeting":
            entry.normalized_band = "X-Band"
        elif entry.role == "Surface":
            entry.normalized_band = "X-Band"
        else:
            entry.normalized_band = "S-Band"


def scan_sensors_file(
    path: Path,
    source_mod: str,
    is_vanilla: bool,
    entries: Dict[str, RadarEntry],
) -> int:
    sections = parse_ini_sections(path)
    added = 0
    for sec_name, kv in sections.items():
        raw_kind = kv.get("kind", "").lower()
        if raw_kind and raw_kind != "radar":
            continue
        raw_type = kv.get("type", "").lower()
        if raw_type not in RADAR_TYPES:
            continue
        key = sec_name.lower()
        # First definition wins within same priority; Workshop overrides only fill missing keys.
        if key in entries and not is_vanilla:
            continue
        entry = RadarEntry(
            section_name=sec_name,
            radar_type=normalize_radar_type(raw_type),
            role=normalize_role(kv.get("role", "AirAndSurface")),
            raw_band=kv.get("frequency", ""),
            normalized_band=normalize_band(kv.get("frequency", "")),
            ini_lookdown_mult=parse_float(kv.get("lookdownmultiplier", "1.0"), 1.0),
            max_range_km=parse_float(kv.get("maxrange", "0.0"), 0.0),
            beam_width_deg=parse_float(kv.get("beamwidth", "0.0"), 0.0),
            can_detect_periscope=parse_bool(kv.get("candetectperiscope", "false"), False),
            source_mod=source_mod,
            is_vanilla=is_vanilla,
        )
        entries[key] = entry
        added += 1
    return added


def write_outputs(entries: Dict[str, RadarEntry], out_dir: Path) -> None:
    out_dir.mkdir(parents=True, exist_ok=True)
    csv_path = out_dir / "01_Radar_Profiles.csv"
    sorted_entries = sorted(entries.values(), key=lambda e: (0 if e.is_vanilla else 1, e.section_name.lower()))

    fieldnames = [
        "SectionName",
        "AntennaKind",
        "SignalClass",
        "NormalizedBand",
        "Role",
        "RadarType",
        "Is3D",
        "IsAwacs",
        "IsSlavedIlluminator",
        "IsMaritimePeriscopeOptimized",
        "IniLookDownMult",
        "MaxRangeKm",
        "BeamWidthDeg",
        "SourceMod",
        "ArrayTopology",
        "FaceAzimuthOffsetDeg",
        "FaceCantDeg",
        "MaxElevationDeg",
    ]
    with csv_path.open("w", encoding="utf-8", newline="\n") as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        for e in sorted_entries:
            writer.writerow({
                "SectionName": e.section_name,
                "AntennaKind": e.antenna_kind,
                "SignalClass": e.signal_class,
                "NormalizedBand": e.normalized_band,
                "Role": e.role,
                "RadarType": e.radar_type,
                "Is3D": "True" if e.is_3d else "False",
                "IsAwacs": "True" if e.is_awacs else "False",
                "IsSlavedIlluminator": "True" if e.is_slaved_illuminator else "False",
                "IsMaritimePeriscopeOptimized": "True" if e.is_maritime_periscope_optimized else "False",
                "IniLookDownMult": f"{e.ini_lookdown_mult:.3f}",
                "MaxRangeKm": f"{e.max_range_km:.1f}",
                "BeamWidthDeg": f"{e.beam_width_deg:.2f}",
                "SourceMod": e.source_mod,
                "ArrayTopology": e.array_topology,
                "FaceAzimuthOffsetDeg": f"{e.face_azimuth_offset_deg:.1f}",
                "FaceCantDeg": f"{e.face_cant_deg:.1f}",
                "MaxElevationDeg": f"{e.max_elevation_deg:.1f}",
            })

    vanilla_count = sum(1 for e in sorted_entries if e.is_vanilla)
    workshop_count = len(sorted_entries) - vanilla_count
    ant_counts = Counter(e.antenna_kind for e in sorted_entries)
    sig_counts = Counter(e.signal_class for e in sorted_entries)
    topo_counts = Counter(e.array_topology for e in sorted_entries)
    slaved_count = sum(1 for e in sorted_entries if e.is_slaved_illuminator)
    mpa_count = sum(1 for e in sorted_entries if e.is_maritime_periscope_optimized)
    awacs_count = sum(1 for e in sorted_entries if e.is_awacs)
    topo_lines = "\n".join(f"  - `{k}`: {v}" for k, v in sorted(topo_counts.items()))

    readme = f"""# SPEAR.Radar Data Catalogs

Generated deterministically by `python tools/scan_radar_catalog.py` from Vanilla *Sea Power* `systems/sensors.ini`, installed Steam Workshop `sensors.ini` files, `data/ew_tables/radar_eccm_profiles.csv`, and `data/cec_tables/05_Radars.csv`.

## Summary

- **Total radar profiles:** {len(sorted_entries)} ({vanilla_count} Vanilla, {workshop_count} Workshop)
- **By `AntennaKind`:**
  - `Mechanical2D`: {ant_counts['Mechanical2D']}
  - `Mechanical3D`: {ant_counts['Mechanical3D']}
  - `Pesa`: {ant_counts['Pesa']}
  - `Aesa`: {ant_counts['Aesa']}
- **By `SignalClass`:**
  - `NonCoherentPulse`: {sig_counts['NonCoherentPulse']}
  - `Mti`: {sig_counts['Mti']}
  - `EarlyPulseDoppler`: {sig_counts['EarlyPulseDoppler']}
  - `ModernDigitalPd`: {sig_counts['ModernDigitalPd']}
- **By `ArrayTopology`:**
{topo_lines}
- **Capability flags:** `IsSlavedIlluminator` = {slaved_count}, `IsMaritimePeriscopeOptimized` = {mpa_count}, `IsAwacs` = {awacs_count}

## `01_Radar_Profiles.csv` Schema

| Column | Description |
| --- | --- |
| `SectionName` | Exact `[Section]` name in `sensors.ini`. |
| `AntennaKind` | Orthogonal antenna architecture: `Mechanical2D`, `Mechanical3D`, `Pesa`, `Aesa`. |
| `SignalClass` | Orthogonal signal-processing class: `NonCoherentPulse`, `Mti`, `EarlyPulseDoppler`, `ModernDigitalPd`. |
| `NormalizedBand` | Canonical band (`VHF-Band` .. `Ka-Band`). |
| `Role` | `Air`, `Surface`, or `AirAndSurface`. |
| `RadarType` | `Search`, `DirectedSearch`, or `Targeting`. |
| `Is3D` | True for 3D search, directed search, targeting, PESA, and AESA radars. |
| `IsAwacs` | True for airborne early warning & control radars. |
| `IsSlavedIlluminator` | True for pure slaved CW illuminators (`AN/SPG-62` family) that follow their primary tracker instead of independently breaking lock. |
| `IsMaritimePeriscopeOptimized` | True for specialized maritime/periscope-search radars (`APS-116`, `APS-137`, `Sea Spray`, `Searchwater`, etc.). |
| `IniLookDownMult` | Original vanilla/Workshop `LookDownMultiplier` retained for audit and fallback heuristics. |
| `MaxRangeKm` | Nominal `MaxRange` from `sensors.ini`. |
| `BeamWidthDeg` | Nominal azimuth `BeamWidth` from `sensors.ini`. |
| `SourceMod` | `Vanilla` or originating Workshop mod name. |
| `ArrayTopology` | Phased-array geometry (`None`, `SingleFixedFace`, `RepositionableFace`, `FourFaceFixed`, `SixFaceFixed`, `ThreeFaceFixed`, `SideLookingEndfire`, `SideLookingDual`, `RotatingPhasedArray`). |
| `FaceAzimuthOffsetDeg` | Azimuth offset of first fixed array face relative to platform forward (`0`, `30`, or `45` deg). |
| `FaceCantDeg` | Upward tilt angle of the array face normal (`0` or `15` deg). |
| `MaxElevationDeg` | Hard elevation zenith cutoff angle in degrees (`30` AWACS, `55` 2D, `70` 3D, `78` rotating PA, `80`/`83` fixed PA/BMD, `85` independent FCR). |

## Regenerate

```powershell
python tools/scan_radar_catalog.py
```
"""
    (out_dir / "README.md").write_text(readme, encoding="utf-8", newline="\n")
    print(f"Wrote {len(sorted_entries)} radar profiles ({vanilla_count} vanilla, {workshop_count} workshop) to {csv_path}")
    print(f"  AntennaKind: {dict(ant_counts)}")
    print(f"  SignalClass: {dict(sig_counts)}")
    print(f"  ArrayTopology: {dict(topo_counts)}")
    print(f"  Slaved={slaved_count}, MPA={mpa_count}, AWACS={awacs_count}")


def main() -> int:
    parser = argparse.ArgumentParser(description="Scan Sea Power radar definitions into data/radar_tables/.")
    parser.add_argument("--game-dir", type=Path, default=DEFAULT_GAME_DIR)
    parser.add_argument("--workshop-dir", type=Path, default=DEFAULT_WORKSHOP_DIR)
    parser.add_argument("--out-dir", type=Path, default=OUT_DIR)
    args = parser.parse_args()

    ew_table = load_ew_radar_table()
    cec_table = load_cec_radar_table()
    entries: Dict[str, RadarEntry] = {}

    vanilla_sensors = args.game_dir / "Sea Power_Data" / "StreamingAssets" / "original" / "systems" / "sensors.ini"
    if vanilla_sensors.exists():
        scan_sensors_file(vanilla_sensors, "Vanilla", True, entries)

    if args.workshop_dir.exists():
        for mod_dir in sorted(args.workshop_dir.iterdir()):
            if not mod_dir.is_dir():
                continue
            mod_name = load_mod_name(mod_dir)
            ini_file = mod_dir / "systems" / "sensors.ini"
            if ini_file.exists():
                scan_sensors_file(ini_file, mod_name, False, entries)
            sub_dir = mod_dir / "systems" / "sensors"
            if sub_dir.is_dir():
                for child in sorted(sub_dir.glob("*.ini")):
                    scan_sensors_file(child, mod_name, False, entries)

    # Ensure any radar present in EW table but absent from currently installed sensors.ini is still preserved?
    # Keep strictly to scanned sensors.ini so SourceMod and INI fields are authentic.
    for key, entry in entries.items():
        classify_entry(entry, ew_table.get(key), cec_table.get(key))

    write_outputs(entries, args.out_dir)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
