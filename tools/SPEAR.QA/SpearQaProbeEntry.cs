using System;
using Newtonsoft.Json;

namespace SPEAR.QA
{
    public static class SpearQaProbeEntry
    {
        public static bool TryHandleBridgeCommand(string command, string payloadJson, out string resultJson)
        {
            resultJson = null;
            if (string.IsNullOrWhiteSpace(command))
                return false;

            string json = string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson;
            object result;

            switch (command.Trim().ToLowerInvariant())
            {
                case "spear_cec":
                    result = (JsonConvert.DeserializeObject<CecProbe>(json, ProbeHelpers.JsonSettings) ?? new CecProbe()).Run();
                    break;
                case "aegis_timeshare":
                    result = (JsonConvert.DeserializeObject<AegisTimeShareProbe>(json, ProbeHelpers.JsonSettings) ?? new AegisTimeShareProbe()).Run();
                    break;
                case "spear_elint":
                    result = (JsonConvert.DeserializeObject<ElintProbe>(json, ProbeHelpers.JsonSettings) ?? new ElintProbe()).Run();
                    break;
                case "get_cic_report":
                    result = CicProbe.Run(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "get_warning_report":
                    result = WarningProbe.Run(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "get_seeker_report":
                    result = SeekerProbe.Run(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "get_radar_report":
                    result = RadarProbe.Run(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "get_guns_report":
                    result = GunsProbe.Run(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "get_ai_report":
                    result = AiProbe.RunReport(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "authorize_semi_auto":
                    result = AiProbe.RunAuthorizeSemiAuto(JsonConvert.DeserializeObject<AuthorizeSemiAutoPayload>(json, ProbeHelpers.JsonSettings) ?? new AuthorizeSemiAutoPayload());
                    break;
                case "set_speed_lock":
                    result = AiProbe.RunSetSpeedLock(JsonConvert.DeserializeObject<SetSpeedLockPayload>(json, ProbeHelpers.JsonSettings) ?? new SetSpeedLockPayload());
                    break;
                case "set_player_override":
                    result = AiProbe.RunSetPlayerOverride(JsonConvert.DeserializeObject<SetPlayerOverridePayload>(json, ProbeHelpers.JsonSettings) ?? new SetPlayerOverridePayload());
                    break;
                case "set_aircraft_telegraph":
                    result = AiProbe.RunSetAircraftTelegraph(JsonConvert.DeserializeObject<SetAircraftTelegraphPayload>(json, ProbeHelpers.JsonSettings) ?? new SetAircraftTelegraphPayload());
                    break;
                default:
                    return false;
            }

            resultJson = JsonConvert.SerializeObject(result, ProbeHelpers.JsonSettings);
            return true;
        }

        public static void TickBridgeProbe()
        {
            CecProbe.Tick();
        }
    }
}
