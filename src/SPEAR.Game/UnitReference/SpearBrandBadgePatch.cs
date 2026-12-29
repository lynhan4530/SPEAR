#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Game.UnitReference
{
    /// <summary>
    /// Marker subclass of <see cref="MuseumDetailFact"/> used by <see cref="SpearBrandBadgePatch"/>
    /// to identify SPEAR-added or SPEAR-enriched rows inside Sea Power's native Unit Reference view.
    /// </summary>
    internal sealed class SpearMuseumDetailFact : MuseumDetailFact
    {
        internal SpearMuseumDetailFact(string label, string value)
        {
            Label = label;
            Value = value;
        }
    }

    /// <summary>
    /// Non-destructively decorates Sea Power's native <see cref="ObjectInformationView"/> (Unit Reference
    /// stat cards) and <see cref="SensorInfoContentView"/> (in-mission Sensor Info) with the monochrome
    /// SPEAR vector mark whenever a view displays SPEAR-authored sections or facts.
    /// Original bound TextBlocks stay attached (Visibility.Collapsed while split) so live bindings and
    /// subsequent tab/unit switches never break.
    /// </summary>
    [HarmonyPatch]
    internal static class SpearBrandBadgePatch
    {
        private const float ScanIntervalSeconds = 0.15f;
        private const int MaxWalkNodes = 1600;

        private sealed class ViewDecoratorState
        {
            public bool Hooked;
            public float NextScanTime;
            public bool ForceScan = true;
            public SensorInfoTabViewModel LastSensorTab;
            public string LastSensorInfoText;
        }

        private sealed class SplitBlockState
        {
            public StackPanel Wrapper;
            public string LastRawText;
            public bool IsActive;
            public FrameworkElement VanillaHost;
            public Grid DividerRow;
            public TextBlock DividerLabel;
            public FrameworkElement SpearHost;
        }

        private sealed class FactBadgeState
        {
            public UIElement Icon;
            public StackPanel Wrapper;
            public TextBlock Clone;
            public bool IsSpearFact;
            public string LastLabel;
        }

        private static readonly ConditionalWeakTable<FrameworkElement, ViewDecoratorState> ViewStates =
            new ConditionalWeakTable<FrameworkElement, ViewDecoratorState>();
        private static readonly ConditionalWeakTable<DependencyObject, SplitBlockState> SplitStates =
            new ConditionalWeakTable<DependencyObject, SplitBlockState>();
        private static readonly ConditionalWeakTable<FrameworkElement, FactBadgeState> FactBadgeStates =
            new ConditionalWeakTable<FrameworkElement, FactBadgeState>();
        private static readonly ConditionalWeakTable<DependencyObject, object> OwnedElements =
            new ConditionalWeakTable<DependencyObject, object>();
        private static readonly object OwnedMarker = new object();

        [HarmonyPatch(typeof(ObjectInformationView), "InitializeComponent")]
        [HarmonyPostfix]
        private static void ObjectInfo_InitPostfix(ObjectInformationView __instance)
        {
            if (__instance == null)
                return;

            AttachViewHooks(__instance, isSensorInfo: false);
        }

        [HarmonyPatch(typeof(SensorInfoContentView), "InitializeComponent")]
        [HarmonyPostfix]
        private static void SensorInfo_InitPostfix(SensorInfoContentView __instance)
        {
            if (__instance == null)
                return;

            AttachViewHooks(__instance, isSensorInfo: true);
        }

        private static void AttachViewHooks(FrameworkElement view, bool isSensorInfo)
        {
            ViewDecoratorState state = ViewStates.GetValue(view, _ => new ViewDecoratorState());
            if (state.Hooked)
                return;
            state.Hooked = true;

            view.Loaded += (_, _) =>
            {
                state.ForceScan = true;
                TryScanView(view, state, isSensorInfo);
            };

            view.DataContextChanged += (_, _) =>
            {
                state.ForceScan = true;
                state.NextScanTime = 0f;
            };

            view.LayoutUpdated += (_, _) =>
            {
                TryScanView(view, state, isSensorInfo);
            };
        }

        private static void TryScanView(FrameworkElement view, ViewDecoratorState state, bool isSensorInfo)
        {
            if (view == null || view.IsDisposed || !view.IsVisible)
                return;

            float now = Time.unscaledTime;
            if (!state.ForceScan && now < state.NextScanTime)
                return;

            state.ForceScan = false;
            state.NextScanTime = now + ScanIntervalSeconds;

            try
            {
                if (isSensorInfo)
                    DecorateSensorInfoView(view, state);
                else
                    DecorateObjectInfoView(view);
            }
            catch (Exception ex)
            {
                UnitReferencePlugin.Log?.LogWarning($"[SPEAR][UI] Brand badge decoration skipped: {ex.Message}");
            }
        }

        private static void DecorateSensorInfoView(FrameworkElement view, ViewDecoratorState state)
        {
            if (view.DataContext is SensorInfoTabViewModel tab)
            {
                string currentText = tab.InfoText;
                if (ReferenceEquals(tab, state.LastSensorTab) &&
                    string.Equals(currentText, state.LastSensorInfoText, StringComparison.Ordinal))
                {
                    return;
                }

                state.LastSensorTab = tab;
                state.LastSensorInfoText = currentText;
            }
            else
            {
                // DataContext may be a parent container VM (e.g. SensorInfoViewModel); keep scanning throttled.
                state.LastSensorTab = null;
                state.LastSensorInfoText = null;
            }

            int visited = 0;
            WalkSensorInfo(view, ref visited);
        }

        private static void WalkSensorInfo(DependencyObject node, ref int visited)
        {
            if (node == null || visited >= MaxWalkNodes || IsOwned(node))
                return;
            visited++;

            if (node is TextBlock tb && !(node is FormatBindableTextBlock))
            {
                if (tb.IsDisposed)
                    return;

                string text = tb.Text;
                if (SpearBrandMark.TrySplitSensorInfoBlock(text, out string vanillaText, out string spearText))
                {
                    ApplySplitBlock(tb, text, isFormattedXml: false, vanillaText, "SPEAR", spearText);
                    return;
                }

                if (SplitStates.TryGetValue(tb, out SplitBlockState existing) && existing.IsActive)
                {
                    RestoreOriginalTextBlock(tb, existing);
                    return;
                }
            }

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
                WalkSensorInfo(VisualTreeHelper.GetChild(node, i), ref visited);
        }

        private static void DecorateObjectInfoView(FrameworkElement view)
        {
            int visited = 0;
            WalkObjectInfo(view, ref visited);
        }

        private static void WalkObjectInfo(DependencyObject node, ref int visited)
        {
            if (node == null || visited >= MaxWalkNodes || IsOwned(node))
                return;
            visited++;

            // 1. Decorate Unit Reference section blocks inside FormatBindableTextBlock or plain TextBlock.
            if (node is FormatBindableTextBlock fbtb)
            {
                if (!fbtb.IsDisposed)
                {
                    string raw = fbtb.FormattedContent;
                    if (SpearBrandMark.TrySplitSectionBlock(raw, out string vanillaXml, out string header, out string spearXml))
                    {
                        string badgeLabel = SpearBrandMark.StripSectionDashes(header);
                        ApplySplitBlock(fbtb, raw, isFormattedXml: true, vanillaXml, badgeLabel, spearXml);
                    }
                    else if (SplitStates.TryGetValue(fbtb, out SplitBlockState existing) && existing.IsActive)
                    {
                        RestoreOriginalTextBlock(fbtb, existing);
                    }
                }
                return;
            }

            if (node is TextBlock tb)
            {
                if (!tb.IsDisposed)
                {
                    string raw = tb.Text;
                    if (SpearBrandMark.TrySplitSectionBlock(raw, out string vanillaText, out string header, out string spearText))
                    {
                        string badgeLabel = SpearBrandMark.StripSectionDashes(header);
                        ApplySplitBlock(tb, raw, isFormattedXml: false, vanillaText, badgeLabel, spearText);
                    }
                    else if (SplitStates.TryGetValue(tb, out SplitBlockState existing) && existing.IsActive)
                    {
                        RestoreOriginalTextBlock(tb, existing);
                    }
                    else if (tb.DataContext is MuseumDetailFact fact &&
                             !string.IsNullOrEmpty(raw) &&
                             string.Equals(raw.Trim(), fact.Label?.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        bool isSpear = fact is SpearMuseumDetailFact;
                        ApplyFactRowBadge(tb, isSpear);
                    }
                }
                return;
            }

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
                WalkObjectInfo(VisualTreeHelper.GetChild(node, i), ref visited);
        }

        private static void ApplyFactRowBadge(TextBlock labelTb, bool isSpearFact)
        {
            string currentLabel = labelTb.Text ?? string.Empty;
            if (FactBadgeStates.TryGetValue(labelTb, out FactBadgeState state))
            {
                if (state.IsSpearFact == isSpearFact &&
                    string.Equals(state.LastLabel, currentLabel, StringComparison.Ordinal))
                {
                    return;
                }

                state.IsSpearFact = isSpearFact;
                state.LastLabel = currentLabel;

                if (state.Wrapper != null && !state.Wrapper.IsDisposed)
                {
                    if (state.Clone != null && !state.Clone.IsDisposed)
                        state.Clone.Text = currentLabel;
                    state.Wrapper.Visibility = isSpearFact ? Visibility.Visible : Visibility.Collapsed;
                    labelTb.Visibility = isSpearFact ? Visibility.Collapsed : Visibility.Visible;
                }
                else if (state.Icon != null && !state.Icon.IsDisposed)
                {
                    state.Icon.Visibility = isSpearFact ? Visibility.Visible : Visibility.Collapsed;
                }
                return;
            }

            if (!isSpearFact)
                return;

            DependencyObject parent = labelTb.Parent;
            if (parent == null)
                return;

            Noesis.Path icon = SpearBrandIcon.CreateNoesisMonoIcon(
                size: 8.5f,
                brush: labelTb.Foreground,
                opacity: 0.72f,
                tooltip: "SPEAR");
            icon.Margin = new Thickness(0f, 0f, 4f, 0f);
            MarkOwned(icon);

            if (parent is StackPanel sp && sp.Orientation == Orientation.Horizontal)
            {
                int idx = sp.Children.IndexOf(labelTb);
                if (idx >= 0)
                {
                    sp.Children.Insert(idx, icon);
                    FactBadgeStates.Add(labelTb, new FactBadgeState
                    {
                        Icon = icon,
                        IsSpearFact = true,
                        LastLabel = currentLabel
                    });
                }
                return;
            }

            // Wrap into a sibling Horizontal StackPanel inside Grid without breaking bindings.
            var host = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = labelTb.VerticalAlignment,
                HorizontalAlignment = labelTb.HorizontalAlignment,
                IsHitTestVisible = false
            };
            MarkOwned(host);

            if (parent is Grid grid)
            {
                CopyGridPlacement(labelTb, host);
                host.Margin = labelTb.Margin;
                host.Children.Add(icon);
                var clone = (TextBlock)CloneTypography(labelTb, isFormattedXml: false);
                clone.Text = currentLabel;
                MarkOwned(clone);
                host.Children.Add(clone);
                labelTb.Visibility = Visibility.Collapsed;
                grid.Children.Add(host);
                FactBadgeStates.Add(labelTb, new FactBadgeState
                {
                    Icon = icon,
                    Wrapper = host,
                    Clone = clone,
                    IsSpearFact = true,
                    LastLabel = currentLabel
                });
            }
        }

        private static void ApplySplitBlock(
            TextBlock origTb,
            string rawText,
            bool isFormattedXml,
            string vanillaContent,
            string badgeLabel,
            string spearContent)
        {
            if (!SplitStates.TryGetValue(origTb, out SplitBlockState state))
            {
                state = BuildSplitContainer(origTb, isFormattedXml);
                if (state == null)
                    return;
                SplitStates.Add(origTb, state);
            }

            if (state.IsActive && string.Equals(state.LastRawText, rawText, StringComparison.Ordinal))
                return;

            state.LastRawText = rawText;
            state.IsActive = true;

            SetBlockContent(state.VanillaHost, vanillaContent, isFormattedXml);
            state.VanillaHost.Visibility = string.IsNullOrWhiteSpace(vanillaContent)
                ? Visibility.Collapsed
                : Visibility.Visible;

            if (state.DividerLabel != null && !state.DividerLabel.IsDisposed)
                state.DividerLabel.Text = badgeLabel;

            SetBlockContent(state.SpearHost, spearContent, isFormattedXml);
            state.SpearHost.Visibility = string.IsNullOrWhiteSpace(spearContent)
                ? Visibility.Collapsed
                : Visibility.Visible;

            state.Wrapper.Visibility = Visibility.Visible;
            origTb.Visibility = Visibility.Collapsed;
        }

        private static void RestoreOriginalTextBlock(TextBlock origTb, SplitBlockState state)
        {
            state.IsActive = false;
            state.LastRawText = null;
            if (state.Wrapper != null && !state.Wrapper.IsDisposed)
                state.Wrapper.Visibility = Visibility.Collapsed;
            if (origTb != null && !origTb.IsDisposed)
                origTb.Visibility = Visibility.Visible;
        }

        private static SplitBlockState BuildSplitContainer(TextBlock origTb, bool isFormattedXml)
        {
            DependencyObject parent = origTb.Parent;
            if (parent == null)
                return null;

            var wrapper = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = origTb.Margin,
                HorizontalAlignment = origTb.HorizontalAlignment,
                VerticalAlignment = origTb.VerticalAlignment
            };
            MarkOwned(wrapper);

            FrameworkElement vanillaHost = CloneTypography(origTb, isFormattedXml);
            vanillaHost.Margin = new Thickness(0f);
            MarkOwned(vanillaHost);

            Grid dividerRow = SpearBrandIcon.CreateNoesisDividerBadge("SPEAR", origTb.Foreground);
            MarkOwned(dividerRow);
            TextBlock dividerLabel = null;
            for (int i = 0; i < dividerRow.Children.Count; i++)
            {
                if (dividerRow.Children[i] is StackPanel sp)
                {
                    for (int j = 0; j < sp.Children.Count; j++)
                    {
                        if (sp.Children[j] is TextBlock tb)
                        {
                            dividerLabel = tb;
                            break;
                        }
                    }
                }
            }

            FrameworkElement spearHost = CloneTypography(origTb, isFormattedXml);
            spearHost.Margin = new Thickness(0f);
            MarkOwned(spearHost);

            wrapper.Children.Add(vanillaHost);
            wrapper.Children.Add(dividerRow);
            wrapper.Children.Add(spearHost);

            if (parent is StackPanel spParent)
            {
                int idx = spParent.Children.IndexOf(origTb);
                if (idx < 0)
                    return null;
                spParent.Children.Insert(idx + 1, wrapper);
            }
            else if (parent is Grid gridParent)
            {
                CopyGridPlacement(origTb, wrapper);
                gridParent.Children.Add(wrapper);
            }
            else if (parent is DockPanel dockParent)
            {
                DockPanel.SetDock(wrapper, DockPanel.GetDock(origTb));
                int idx = dockParent.Children.IndexOf(origTb);
                if (idx < 0)
                    return null;
                dockParent.Children.Insert(idx + 1, wrapper);
            }
            else if (parent is Border borderParent && ReferenceEquals(borderParent.Child, origTb))
            {
                // Preserve origTb in the live visual tree so bindings keep updating.
                borderParent.Child = null;
                var innerGrid = new Grid();
                MarkOwned(innerGrid);
                innerGrid.Children.Add(origTb);
                innerGrid.Children.Add(wrapper);
                borderParent.Child = innerGrid;
            }
            else
            {
                return null;
            }

            return new SplitBlockState
            {
                Wrapper = wrapper,
                VanillaHost = vanillaHost,
                DividerRow = dividerRow,
                DividerLabel = dividerLabel,
                SpearHost = spearHost
            };
        }

        private static FrameworkElement CloneTypography(TextBlock source, bool isFormattedXml)
        {
            TextBlock clone = isFormattedXml ? new FormatBindableTextBlock() : new TextBlock();
            clone.FontFamily = source.FontFamily;
            clone.FontSize = source.FontSize;
            clone.FontStyle = source.FontStyle;
            clone.FontWeight = source.FontWeight;
            clone.Foreground = source.Foreground;
            clone.TextWrapping = source.TextWrapping;
            clone.TextAlignment = source.TextAlignment;
            clone.LineHeight = source.LineHeight;
            clone.Opacity = source.Opacity;
            clone.IsHitTestVisible = false;
            return clone;
        }

        private static void SetBlockContent(FrameworkElement host, string content, bool isFormattedXml)
        {
            if (isFormattedXml && host is FormatBindableTextBlock fbtb)
                fbtb.FormattedContent = content ?? string.Empty;
            else if (host is TextBlock tb)
                tb.Text = content ?? string.Empty;
        }

        private static void CopyGridPlacement(UIElement source, UIElement target)
        {
            Grid.SetRow(target, Grid.GetRow(source));
            Grid.SetColumn(target, Grid.GetColumn(source));
            Grid.SetRowSpan(target, Grid.GetRowSpan(source));
            Grid.SetColumnSpan(target, Grid.GetColumnSpan(source));
        }

        private static void MarkOwned(DependencyObject element)
        {
            if (element != null && !OwnedElements.TryGetValue(element, out _))
                OwnedElements.Add(element, OwnedMarker);
        }

        private static bool IsOwned(DependencyObject element)
        {
            return element != null && OwnedElements.TryGetValue(element, out _);
        }
    }
}
