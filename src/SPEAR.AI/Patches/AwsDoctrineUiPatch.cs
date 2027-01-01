#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using SPEAR.Ai.Doctrine;
using SPEAR.Core;
using UnityEngine;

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
        private const string AwsCategoryFullHeaderKey = "Header_" + AwsCategoryHeaderKey;
        private const string AwsCategoryIconKey = "AutoEngage";

        private static readonly AccessTools.FieldRef<TacticalDoctrineViewModel, Taskforce> RefVmTaskforce =
            AccessTools.FieldRefAccess<TacticalDoctrineViewModel, Taskforce>("_taskforce");

        private static readonly AccessTools.FieldRef<TacticalDoctrineViewModel, ObjectBase> RefVmSelectedObject =
            AccessTools.FieldRefAccess<TacticalDoctrineViewModel, ObjectBase>("_selectedObject");

        private static readonly AccessTools.FieldRef<TacticalDoctrineValueViewModel, string> RefValueVmLabelKey =
            AccessTools.FieldRefAccess<TacticalDoctrineValueViewModel, string>("_labelKey");

        private static readonly AccessTools.FieldRef<TacticalDoctrineCategoryViewModel, string> RefCategoryHeaderKey =
            AccessTools.FieldRefAccess<TacticalDoctrineCategoryViewModel, string>("_headerKey");

        private sealed class DoctrineViewIconState
        {
            public bool Hooked;
            public float NextScanTime;
        }

        private static readonly ConditionalWeakTable<TacticalDoctrineContentView, DoctrineViewIconState> ViewIconStates =
            new ConditionalWeakTable<TacticalDoctrineContentView, DoctrineViewIconState>();
        private static readonly ConditionalWeakTable<DependencyObject, object> ReplacedIcons =
            new ConditionalWeakTable<DependencyObject, object>();
        private static readonly object ReplacedIconMarker = new object();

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
              ItemsSource=""{Binding DisplayOptions}""
              SelectedIndex=""{Binding DisplayIndex, Mode=TwoWay}""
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

            AttachBrandIconHook(__instance);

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

        private static void AttachBrandIconHook(TacticalDoctrineContentView view)
        {
            DoctrineViewIconState state = ViewIconStates.GetValue(view, _ => new DoctrineViewIconState());
            if (state.Hooked)
                return;
            state.Hooked = true;

            view.Loaded += (_, _) =>
            {
                state.NextScanTime = 0f;
                TrySwapAwsCategoryIcons(view, state);
            };
            view.LayoutUpdated += (_, _) => TrySwapAwsCategoryIcons(view, state);
        }

        private static void TrySwapAwsCategoryIcons(TacticalDoctrineContentView view, DoctrineViewIconState state)
        {
            if (view == null || view.IsDisposed || !view.IsVisible)
                return;

            float now = Time.unscaledTime;
            if (now < state.NextScanTime)
                return;
            state.NextScanTime = now + 0.15f;

            try
            {
                int visited = 0;
                WalkForAwsCategoryHeaders(view, ref visited);
            }
            catch (Exception ex)
            {
                AiPlugin.Log?.LogWarning($"[AI] Failed to apply SPEAR icon to AWS doctrine category: {ex.Message}");
            }
        }

        private static bool _loggedIconSuccess;
        private static bool _loggedIconMiss;

        private static void WalkForAwsCategoryHeaders(DependencyObject node, ref int visited)
        {
            if (node == null || visited >= 8000 || ReplacedIcons.TryGetValue(node, out _))
                return;
            visited++;

            if (node is FrameworkElement fe &&
                fe.DataContext is TacticalDoctrineCategoryViewModel cat &&
                string.Equals(RefCategoryHeaderKey(cat), AwsCategoryFullHeaderKey, StringComparison.Ordinal))
            {
                TryReplaceCategoryIcon(fe, cat.Header);
            }

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
                WalkForAwsCategoryHeaders(VisualTreeHelper.GetChild(node, i), ref visited);
        }

        private static void TryReplaceCategoryIcon(FrameworkElement categoryRoot, string headerText)
        {
            // Find the header TextBlock matching "Air Defense / AWS", then climb via VisualTreeHelper
            // (never logical .Parent, which breaks inside ControlTemplates like Expander/ToggleButton).
            TextBlock headerTb = FindMatchingHeaderTextBlock(categoryRoot, headerText, depth: 0);
            if (headerTb == null || ReplacedIcons.TryGetValue(headerTb, out _))
                return;

            // Collect candidate visual icons in sibling subtrees to the LEFT of headerTb (within 4 visual levels).
            // Rightmost icon to the left of the text is the category icon (⊕); leftmost is the expander arrow (▼).
            UIElement vanillaIcon = FindCategoryIconLeftOfHeader(headerTb, categoryRoot);
            if (vanillaIcon == null)
            {
                if (!_loggedIconMiss)
                {
                    _loggedIconMiss = true;
                    AiPlugin.Log?.LogInfo("[AI] AWS doctrine header found but no sibling category icon matched: " +
                                          DescribeVisualAncestry(headerTb, categoryRoot));
                }
                return;
            }

            if (ReplacedIcons.TryGetValue(vanillaIcon, out _))
                return;

            // Always tint from headerTb.Foreground (vanilla AutoEngage Path may be stroke-only with Transparent Fill).
            Brush iconBrush = headerTb.Foreground;
            float iconSize = 15f;
            if (vanillaIcon is FrameworkElement vfeSize)
            {
                float measured = (float)Math.Max(vfeSize.ActualWidth, vfeSize.ActualHeight);
                if (measured <= 0f)
                    measured = (float)Math.Max(vfeSize.Width, vfeSize.Height);
                if (!float.IsNaN(measured) && measured >= 10f && measured <= 28f)
                    iconSize = Math.Min(measured, 16f);
            }

            Noesis.Path spearIcon = SPEAR.Game.SpearBrandIcon.CreateNoesisMonoIcon(
                size: iconSize,
                brush: iconBrush,
                opacity: 0.95f,
                tooltip: SPEAR.Core.SpearText.Get("SPEAR — Air Defense / AWS"));
            if (vanillaIcon is FrameworkElement vfe)
            {
                spearIcon.Margin = vfe.Margin;
                spearIcon.HorizontalAlignment = vfe.HorizontalAlignment;
                spearIcon.VerticalAlignment = vfe.VerticalAlignment;
            }
            else
            {
                spearIcon.Margin = new Thickness(0f, 0f, 6f, 0f);
                spearIcon.VerticalAlignment = VerticalAlignment.Center;
            }

            DependencyObject iconParent = VisualTreeHelper.GetParent(vanillaIcon);
            bool replaced = false;
            if (iconParent is StackPanel sp)
            {
                int idx = sp.Children.IndexOf(vanillaIcon);
                if (idx >= 0)
                {
                    vanillaIcon.Visibility = Visibility.Collapsed;
                    sp.Children.Insert(idx, spearIcon);
                    replaced = true;
                }
            }
            else if (iconParent is DockPanel dp)
            {
                int idx = dp.Children.IndexOf(vanillaIcon);
                if (idx >= 0)
                {
                    DockPanel.SetDock(spearIcon, DockPanel.GetDock(vanillaIcon));
                    vanillaIcon.Visibility = Visibility.Collapsed;
                    dp.Children.Insert(idx, spearIcon);
                    replaced = true;
                }
            }
            else if (iconParent is Grid g)
            {
                Grid.SetRow(spearIcon, Grid.GetRow(vanillaIcon));
                Grid.SetColumn(spearIcon, Grid.GetColumn(vanillaIcon));
                Grid.SetRowSpan(spearIcon, Grid.GetRowSpan(vanillaIcon));
                Grid.SetColumnSpan(spearIcon, Grid.GetColumnSpan(vanillaIcon));
                vanillaIcon.Visibility = Visibility.Collapsed;
                g.Children.Add(spearIcon);
                replaced = true;
            }
            else if (iconParent is Border b && ReferenceEquals(b.Child, vanillaIcon))
            {
                b.Child = spearIcon;
                replaced = true;
            }
            else if (iconParent is Viewbox vb && ReferenceEquals(vb.Child, vanillaIcon))
            {
                vb.Child = spearIcon;
                replaced = true;
            }
            else if (iconParent is Canvas canvas)
            {
                Canvas.SetLeft(spearIcon, Canvas.GetLeft(vanillaIcon));
                Canvas.SetTop(spearIcon, Canvas.GetTop(vanillaIcon));
                vanillaIcon.Visibility = Visibility.Collapsed;
                canvas.Children.Add(spearIcon);
                replaced = true;
            }

            if (replaced)
            {
                ReplacedIcons.Add(spearIcon, ReplacedIconMarker);
                ReplacedIcons.Add(vanillaIcon, ReplacedIconMarker);
                ReplacedIcons.Add(headerTb, ReplacedIconMarker);
                if (!_loggedIconSuccess)
                {
                    _loggedIconSuccess = true;
                    AiPlugin.Log?.LogInfo($"[AI] Applied SPEAR brand icon to Air Defense / AWS header (replaced {vanillaIcon.GetType().Name} in {iconParent?.GetType().Name ?? "null"}, size={iconSize:0.#}).");
                }
            }
            else if (!_loggedIconMiss)
            {
                _loggedIconMiss = true;
                AiPlugin.Log?.LogInfo($"[AI] Found AWS doctrine icon {vanillaIcon.GetType().Name} inside unsupported parent {iconParent?.GetType().Name ?? "null"}.");
            }
        }

        private static TextBlock FindMatchingHeaderTextBlock(DependencyObject node, string headerText, int depth)
        {
            if (node == null || depth > 12 || string.IsNullOrEmpty(headerText))
                return null;

            if (node is TextBlock tb && !tb.IsDisposed && string.Equals(tb.Text, headerText, StringComparison.Ordinal))
                return tb;

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                TextBlock found = FindMatchingHeaderTextBlock(VisualTreeHelper.GetChild(node, i), headerText, depth + 1);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static UIElement FindCategoryIconLeftOfHeader(TextBlock headerTb, FrameworkElement categoryRoot)
        {
            DependencyObject branch = headerTb;
            DependencyObject ancestor = VisualTreeHelper.GetParent(headerTb);
            int climb = 0;

            while (ancestor != null && climb < 5)
            {
                int count = VisualTreeHelper.GetChildrenCount(ancestor);
                int branchIdx = -1;
                for (int i = 0; i < count; i++)
                {
                    if (ReferenceEquals(VisualTreeHelper.GetChild(ancestor, i), branch))
                    {
                        branchIdx = i;
                        break;
                    }
                }

                if (branchIdx > 0)
                {
                    var candidates = new List<UIElement>(4);
                    for (int i = 0; i < branchIdx; i++)
                    {
                        CollectIconElements(VisualTreeHelper.GetChild(ancestor, i), candidates, depth: 0);
                    }

                    // Prefer the rightmost (last) icon before headerTb so expander arrows stay untouched.
                    if (candidates.Count > 0)
                        return candidates[candidates.Count - 1];
                }

                // Also handle Grid columns where the icon sits after headerTb in child index order
                // but in an earlier Grid.Column!
                if (ancestor is Grid grid)
                {
                    int headerCol = branch is UIElement bh ? Grid.GetColumn(bh) : 0;
                    var leftColCandidates = new List<UIElement>(4);
                    for (int i = 0; i < count; i++)
                    {
                        DependencyObject child = VisualTreeHelper.GetChild(ancestor, i);
                        if (ReferenceEquals(child, branch))
                            continue;
                        if (child is UIElement uie && Grid.GetColumn(uie) < headerCol)
                            CollectIconElements(child, leftColCandidates, depth: 0);
                    }
                    if (leftColCandidates.Count > 0)
                        return leftColCandidates[leftColCandidates.Count - 1];
                }

                if (ReferenceEquals(ancestor, categoryRoot))
                    break;

                branch = ancestor;
                ancestor = VisualTreeHelper.GetParent(ancestor);
                climb++;
            }

            return null;
        }

        private static void CollectIconElements(DependencyObject node, List<UIElement> results, int depth)
        {
            if (node == null || depth > 6 || ReplacedIcons.TryGetValue(node, out _))
                return;

            if (node is UIElement uie && uie.Visibility != Visibility.Visible)
                return;

            // Stop at leaf icon graphics (prefer actual Path/Image inside Viewbox/Border/Canvas/ContentControl).
            if (node is Noesis.Path || node is Noesis.Image || (node is Noesis.Shape && !(node is Noesis.Rectangle)))
            {
                results.Add((UIElement)node);
                return;
            }

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
                CollectIconElements(VisualTreeHelper.GetChild(node, i), results, depth + 1);
        }

        private static string DescribeVisualAncestry(DependencyObject node, DependencyObject stopAt)
        {
            var sb = new System.Text.StringBuilder(256);
            DependencyObject cur = node;
            int depth = 0;
            while (cur != null && depth < 6)
            {
                if (depth > 0) sb.Append(" <- ");
                sb.Append(cur.GetType().Name);
                int cc = VisualTreeHelper.GetChildrenCount(cur);
                if (cc > 0 && depth > 0)
                {
                    sb.Append('[');
                    for (int i = 0; i < cc && i < 6; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(VisualTreeHelper.GetChild(cur, i)?.GetType().Name ?? "null");
                    }
                    sb.Append(']');
                }
                if (ReferenceEquals(cur, stopAt))
                    break;
                cur = VisualTreeHelper.GetParent(cur);
                depth++;
            }
            return sb.ToString();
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
                __result = SPEAR.Core.SpearText.Get(text);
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
                   ini.doesKeyExist(sectionName, "TacticalDoctrine_" + SpearAwsDoctrineBag.KeyAawCoordinator) ||
                   ini.doesKeyExist(sectionName, "TacticalDoctrine_" + SpearAwsDoctrineBag.KeySupportSelfDefense);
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
            {
                ITacticalDoctrineItem item = bag.AllItems[i];
                if (item != null && item.IsVisible)
                    category.Items.Add(item);
            }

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
