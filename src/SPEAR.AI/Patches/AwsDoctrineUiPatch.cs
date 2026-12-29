#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using SPEAR.Ai.Doctrine;
using SPEAR.Core;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Integrates the native "Air Defense / AWS" category into Sea Power's single Tactical Doctrine
    /// window (Global, Formation, and Unit tabs) via a single runtime Noesis DataTemplate keyed by
    /// typeof(SpearDoctrineDropdownItem). Also persists Global defaults in options.ini [Tactics]
    /// and Formation/Unit overrides in mission/save files (TacticalDoctrine_Spear*).
    /// </summary>
    [HarmonyPatch]
    internal static class AwsDoctrineUiPatch
    {
        private const string AwsCategoryHeaderKey = "AirDefenseAws";
        private const string AwsCategoryIconKey = "AutoEngage";

        private static readonly AccessTools.FieldRef<TacticalDoctrineViewModel, Taskforce> RefVmTaskforce =
            AccessTools.FieldRefAccess<TacticalDoctrineViewModel, Taskforce>("_taskforce");

        private static readonly AccessTools.FieldRef<TacticalDoctrineViewModel, ObjectBase> RefVmSelectedObject =
            AccessTools.FieldRefAccess<TacticalDoctrineViewModel, ObjectBase>("_selectedObject");

        private static readonly AccessTools.FieldRef<TacticalDoctrineValueViewModel, string> RefValueVmLabelKey =
            AccessTools.FieldRefAccess<TacticalDoctrineValueViewModel, string>("_labelKey");

        private static readonly Dictionary<string, string> LocalizedStrings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["TacticalDoctrine|Header_AirDefenseAws"] = "Air Defense / AWS",
                ["TacticalDoctrine|" + SpearAwsDoctrineBag.KeyMezRadiusNm] = "MEZ Radius (nm)",
                ["Tooltip|Doctrine" + SpearAwsDoctrineBag.KeyMezRadiusNm] =
                    "Inner Missile Engagement Zone radius in nautical miles (5-150). Effective CAP-exclusion MEZ clamps dynamically to operable WRA-allowed SAM range."
            };

        private const string DropdownDataTemplateXaml = @"
<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
  <Grid Margin=""0,0,0,10"" ToolTip=""{Binding Tooltip}"">
    <Grid.ColumnDefinitions>
      <ColumnDefinition Width=""Auto""/>
      <ColumnDefinition Width=""*""/>
      <ColumnDefinition Width=""5""/>
      <ColumnDefinition Width=""Auto"" MinWidth=""160""/>
    </Grid.ColumnDefinitions>
    <CheckBox Grid.Column=""0""
              IsChecked=""{Binding IsSet, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}""
              Content=""{Binding OverrideLabel}""
              Visibility=""{Binding OverrideVisibility}""
              VerticalAlignment=""Center""
              Margin=""0,0,30,0""/>
    <TextBlock Grid.Column=""1"" Text=""{Binding Label}"" VerticalAlignment=""Center""/>
    <ComboBox Grid.Column=""3""
              HorizontalAlignment=""Stretch""
              IsEnabled=""{Binding IsEnabled}""
              ItemsSource=""{Binding OptionLabels}""
              SelectedItem=""{Binding SelectedOption, Mode=TwoWay}""
              VerticalAlignment=""Center""/>
  </Grid>
</DataTemplate>";

        // 1. Register single runtime Noesis DataTemplate keyed by typeof(SpearDoctrineDropdownItem)
        [HarmonyPatch(typeof(TacticalDoctrineContentView), "InitializeComponent")]
        [HarmonyPostfix]
        private static void RegisterDropdownTemplate(TacticalDoctrineContentView __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return;

            try
            {
                if (__instance.Resources == null)
                    __instance.Resources = new ResourceDictionary();

                Type keyType = typeof(SpearDoctrineDropdownItem);
                if (__instance.Resources.Contains(keyType))
                    return;

                object parsed = Noesis.GUI.ParseXaml(DropdownDataTemplateXaml);
                if (parsed is DataTemplate template)
                {
                    template.DataType = keyType;
                    __instance.Resources.Add(keyType, template);
                }
                else
                {
                    AiPlugin.Log?.LogWarning($"[AI] ParseXaml returned unexpected type for dropdown template: {parsed?.GetType().FullName ?? "null"}");
                }
            }
            catch (Exception ex)
            {
                AiPlugin.Log?.LogError($"[AI] Failed to register Air Defense / AWS DataTemplate: {ex}");
            }
        }

        // 2. Provide clean localized strings for category header and numeric MEZ radius
        [HarmonyPatch(typeof(LanguageResourceHandler), nameof(LanguageResourceHandler.getText),
            new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) })]
        [HarmonyPrefix]
        private static bool ProvideLocalizedStrings(string section, string key, ref string __result)
        {
            if (!AiPlugin.IsActive || string.IsNullOrEmpty(section) || string.IsNullOrEmpty(key))
                return true;

            if (LocalizedStrings.TryGetValue(section + "|" + key, out string text))
            {
                __result = text;
                return false;
            }

            return true;
        }

        // 3. Clamp SpearMezRadiusNm edits to [5..150]
        [HarmonyPatch(typeof(TacticalDoctrineValueViewModel), nameof(TacticalDoctrineValueViewModel.Value), MethodType.Setter)]
        [HarmonyPrefix]
        private static void ClampMezRadiusPrefix(TacticalDoctrineValueViewModel __instance, ref int value)
        {
            if (!AiPlugin.IsActive || __instance == null || RefValueVmLabelKey == null)
                return;

            if (RefValueVmLabelKey(__instance) == SpearAwsDoctrineBag.KeyMezRadiusNm)
                value = AiAwsMath.ClampMezRadiusNm(value);
        }

        // 4. Keep parent inheritance synchronized when units join/leave formations
        [HarmonyPatch(typeof(TacticalDoctrine), "UpdateParent")]
        [HarmonyPostfix]
        private static void SyncBagParent(TacticalDoctrine __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return;

            SpearAwsDoctrineBag bag = SpearAwsDoctrineManager.TryGetBag(__instance);
            if (bag != null)
            {
                SpearAwsDoctrineBag parentBag = __instance.ParentDoctrine != null
                    ? SpearAwsDoctrineManager.GetOrCreateBag(__instance.ParentDoctrine)
                    : null;
                bag.SetParent(parentBag);
            }
        }

        // 5. Reset defaults / clear overrides
        [HarmonyPatch(typeof(TacticalDoctrine), nameof(TacticalDoctrine.ResetToDefaults))]
        [HarmonyPostfix]
        private static void ResetAwsBag(TacticalDoctrine __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return;

            SpearAwsDoctrineManager.TryGetBag(__instance)?.ResetToDefaults();
        }

        // 6. Persist Global player defaults to options.ini [Tactics]
        [HarmonyPatch(typeof(TacticalDoctrine), nameof(TacticalDoctrine.SaveGlobalDoctrineToOptions))]
        [HarmonyPostfix]
        private static void SaveGlobalAwsToOptions(TacticalDoctrine __instance, bool __result)
        {
            if (!AiPlugin.IsActive || !__result || __instance == null)
                return;

            OptionsManager opts = Singleton<OptionsManager>.Instance;
            IniHandler ini = opts?.OptionsIni;
            if (ini == null)
                return;

            SpearAwsDoctrineBag bag = SpearAwsDoctrineManager.GetOrCreateBag(__instance);
            if (bag != null)
            {
                bag.SaveGlobalToOptions(ini);
                opts.WriteOptions();
            }
        }

        // 7. Persist Formation / Unit overrides to mission & save .ini files
        [HarmonyPatch(typeof(TacticalDoctrine), nameof(TacticalDoctrine.SaveOverridesToFile))]
        [HarmonyPostfix]
        private static void SaveAwsOverrides(TacticalDoctrine __instance, IniHandler ini, string sectionName)
        {
            if (!AiPlugin.IsActive || __instance == null || ini == null || string.IsNullOrEmpty(sectionName))
                return;

            SpearAwsDoctrineManager.TryGetBag(__instance)?.SaveOverridesToFile(ini, sectionName);
        }

        [HarmonyPatch(typeof(TacticalDoctrine), nameof(TacticalDoctrine.LoadOverridesFromFile))]
        [HarmonyPostfix]
        private static void LoadAwsOverrides(TacticalDoctrine __instance, IniHandler ini, string sectionName)
        {
            if (!AiPlugin.IsActive || __instance == null || ini == null || string.IsNullOrEmpty(sectionName))
                return;

            if (!HasAnySpearOverrideKey(ini, sectionName))
                return;

            SpearAwsDoctrineManager.GetOrCreateBag(__instance)?.LoadOverridesFromFile(ini, sectionName);
        }

        private static bool HasAnySpearOverrideKey(IniHandler ini, string sectionName)
        {
            return ini.doesKeyExist(sectionName, "TacticalDoctrine_" + SpearAwsDoctrineBag.KeyAwsMode) ||
                   ini.doesKeyExist(sectionName, "TacticalDoctrine_" + SpearAwsDoctrineBag.KeyFastSkimmerSalvo) ||
                   ini.doesKeyExist(sectionName, "TacticalDoctrine_" + SpearAwsDoctrineBag.KeySubsonicAshmSalvo) ||
                   ini.doesKeyExist(sectionName, "TacticalDoctrine_" + SpearAwsDoctrineBag.KeyAircraftSalvo) ||
                   ini.doesKeyExist(sectionName, "TacticalDoctrine_" + SpearAwsDoctrineBag.KeyFezMezMode) ||
                   ini.doesKeyExist(sectionName, "TacticalDoctrine_" + SpearAwsDoctrineBag.KeyMezRadiusNm) ||
                   ini.doesKeyExist(sectionName, "TacticalDoctrine_" + SpearAwsDoctrineBag.KeyAawCoordinator);
        }

        // 8. Inject "Air Defense / AWS" category right after Auto-Engage across Global / Formation / Unit tabs
        [HarmonyPatch(typeof(TacticalDoctrineViewModel), "BuildGlobalDoctrine")]
        [HarmonyPostfix]
        private static void InjectGlobalAwsCategory(TacticalDoctrineViewModel __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVmTaskforce == null)
                return;

            Taskforce tf = RefVmTaskforce(__instance);
            InjectAwsCategory(__instance, "Header_GlobalDoctrine", tf?.TacticalDoctrine);
        }

        [HarmonyPatch(typeof(TacticalDoctrineViewModel), "BuildFormationDoctrine")]
        [HarmonyPostfix]
        private static void InjectFormationAwsCategory(TacticalDoctrineViewModel __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVmSelectedObject == null)
                return;

            ObjectBase selected = RefVmSelectedObject(__instance);
            InjectAwsCategory(__instance, "Header_FormationDoctrine", selected?.Formation?.TacticalDoctrine);
        }

        [HarmonyPatch(typeof(TacticalDoctrineViewModel), "BuildUnitDoctrine")]
        [HarmonyPostfix]
        private static void InjectUnitAwsCategory(TacticalDoctrineViewModel __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVmSelectedObject == null)
                return;

            ObjectBase selected = RefVmSelectedObject(__instance);
            if (selected != null && !(selected is Vessel) && !(selected is LandUnit) && !(selected is Aircraft))
                return;

            InjectAwsCategory(__instance, "Header_UnitDoctrine", selected?.TacticalDoctrine);
        }

        private static void InjectAwsCategory(TacticalDoctrineViewModel vm, string tabHeaderKey, TacticalDoctrine doctrine)
        {
            if (vm == null || doctrine == null || vm.Tabs == null)
                return;

            TacticalDoctrineTabViewModel tab = null;
            for (int i = 0; i < vm.Tabs.Count; i++)
            {
                if (vm.Tabs[i].HeaderKey == tabHeaderKey)
                {
                    tab = vm.Tabs[i];
                    break;
                }
            }

            if (tab == null || tab.Items == null)
                return;

            SpearAwsDoctrineBag bag = SpearAwsDoctrineManager.GetOrCreateBag(doctrine);
            bag.RefreshCoordinatorOptions(doctrine);

            var category = new TacticalDoctrineCategoryViewModel(AwsCategoryHeaderKey, AwsCategoryIconKey);
            for (int i = 0; i < bag.AllItems.Count; i++)
                category.Items.Add(bag.AllItems[i]);

            int insertIndex = -1;
            for (int i = 0; i < tab.Items.Count; i++)
            {
                if (tab.Items[i].IconKey == "AutoEngage")
                {
                    insertIndex = i + 1;
                    break;
                }
            }
            if (insertIndex < 0)
                insertIndex = tab.Items.Count > 0 ? tab.Items.Count - 1 : 0;

            tab.Items.Insert(insertIndex, category);
        }
    }
}
