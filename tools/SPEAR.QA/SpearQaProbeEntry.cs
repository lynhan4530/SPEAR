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
                case "probe_optical_gate":
                    result = AiProbe.RunProbeOpticalGate(JsonConvert.DeserializeObject<OpticalGateQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new OpticalGateQueryPayload());
                    break;
                case "set_cloud_heights":
                    result = AiProbe.RunSetCloudHeights(JsonConvert.DeserializeObject<SetCloudHeightsPayload>(json, ProbeHelpers.JsonSettings) ?? new SetCloudHeightsPayload());
                    break;
                case "set_bomb_profile":
                    result = AiProbe.RunSetBombProfile(JsonConvert.DeserializeObject<SetBombProfilePayload>(json, ProbeHelpers.JsonSettings) ?? new SetBombProfilePayload());
                    break;
                case "spawn_test_airstrike":
                    result = AiProbe.RunSpawnTestAirStrike(JsonConvert.DeserializeObject<SpawnTestAirStrikePayload>(json, ProbeHelpers.JsonSettings) ?? new SpawnTestAirStrikePayload());
                    break;
                case "test_assign_buddy":
                    result = AiProbe.RunTestAssignBuddy(JsonConvert.DeserializeObject<OpticalGateQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new OpticalGateQueryPayload());
                    break;
                case "set_aircraft_fuel":
                    result = AiProbe.RunSetAircraftFuel(JsonConvert.DeserializeObject<SetAircraftFuelPayload>(json, ProbeHelpers.JsonSettings) ?? new SetAircraftFuelPayload());
                    break;
                case "expend_aircraft_arms":
                    result = AiProbe.RunExpendAircraftArms(JsonConvert.DeserializeObject<ExpendArmsPayload>(json, ProbeHelpers.JsonSettings) ?? new ExpendArmsPayload());
                    break;
                case "probe_strike_fixes":
                    result = AiProbe.RunProbeStrikeFixes();
                    break;
                case "probe_asw_state":
                    result = AiProbe.RunProbeAswState(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "set_asw_test_state":
                    result = AiProbe.RunSetAswTestState(JsonConvert.DeserializeObject<SetAswTestStatePayload>(json, ProbeHelpers.JsonSettings) ?? new SetAswTestStatePayload());
                    break;
                case "probe_asw_rudder_symmetry":
                    result = AiProbe.RunProbeAswRudderSymmetry(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "get_airops_report":
                    {
                        var asm = ProbeHelpers.FindSpearGameAssembly();
                        var airOpsType = asm?.GetType("SPEAR.AirOps.AirOpsPlugin");
                        var method = airOpsType?.GetMethod("GetQaSnapshotJson", ProbeHelpers.AnyFlags);
                        resultJson = method?.Invoke(null, null) as string ?? "{\"active\":false,\"error\":\"AirOpsPlugin not found\"}";
                        return true;
                    }
                case "get_airops_details":
                    result = AirOpsProbe.RunDetails(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "trigger_airops_eval":
                    result = AirOpsProbe.RunEval(JsonConvert.DeserializeObject<AirOpsEvalPayload>(json, ProbeHelpers.JsonSettings) ?? new AirOpsEvalPayload());
                    break;
                case "set_airops_test_state":
                    result = AirOpsProbe.RunSetTestState(JsonConvert.DeserializeObject<AirOpsTestStatePayload>(json, ProbeHelpers.JsonSettings) ?? new AirOpsTestStatePayload());
                    break;
                case "get_airops_deck_physics":
                    result = AirOpsProbe.RunDeckPhysicsReport(JsonConvert.DeserializeObject<UnitQueryPayload>(json, ProbeHelpers.JsonSettings) ?? new UnitQueryPayload());
                    break;
                case "airops_deck_action":
                    result = AirOpsProbe.RunDeckPhysicsAction(JsonConvert.DeserializeObject<AirOpsDeckActionPayload>(json, ProbeHelpers.JsonSettings) ?? new AirOpsDeckActionPayload());
                    break;
                case "get_ai_efficiency_report":
                    {
                        var asm = ProbeHelpers.FindSpearGameAssembly();
                        var telType = asm?.GetType("SPEAR.Game.AiEfficiencyTelemetry", false);
                        var method = telType?.GetMethod("GetReportJson", ProbeHelpers.AnyFlags);
                        resultJson = method?.Invoke(null, null) as string ?? "{\"enabled\":false,\"error\":\"AiEfficiencyTelemetry not found\"}";
                        return true;
                    }
                case "control_ai_efficiency_telemetry":
                    result = AirOpsProbe.RunControlEfficiencyTelemetry(JsonConvert.DeserializeObject<AiEfficiencyControlPayload>(json, ProbeHelpers.JsonSettings) ?? new AiEfficiencyControlPayload());
                    break;
                case "set_asw_patrol_test_state":
                    result = AiProbe.RunSetAswPatrolTestState(JsonConvert.DeserializeObject<SetAswPatrolTestStatePayload>(json, ProbeHelpers.JsonSettings) ?? new SetAswPatrolTestStatePayload());
                    break;
                case "probe_identify_contact_safety":
                    result = AiProbe.RunProbeIdentifyContactSafety(JsonConvert.DeserializeObject<IdentifyContactProbePayload>(json, ProbeHelpers.JsonSettings) ?? new IdentifyContactProbePayload());
                    break;
                case "run_asw_assignment_check":
                    result = AiProbe.RunAswAssignmentCheck(JsonConvert.DeserializeObject<AswAssignmentCheckPayload>(json, ProbeHelpers.JsonSettings) ?? new AswAssignmentCheckPayload());
                    break;
                case "probe_ir_lock_ranges":
                    result = IrLockProbe.Run();
                    break;
                case "set_ir_qa_telegraph":
                    result = IrLockProbe.SetTelegraph(JsonConvert.DeserializeObject<SetTelegraphPayload>(json, ProbeHelpers.JsonSettings) ?? new SetTelegraphPayload());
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
