#nullable disable
using System;
using Noesis;

namespace DynamicEwMod.UI
{
    internal enum EwButtonTone
    {
        Inactive,
        SandActive,
        Green,
        Red,
        Cyan,
        Purple
    }

    internal enum EwPillTone
    {
        Neutral,
        Ok,
        Warn,
        Bad,
        Cyan,
        Purple
    }

    internal enum EwKeyTone
    {
        Off,
        Active,
        Alert
    }

    internal sealed class EwPushKey
    {
        internal Button Button;
        internal Border Led;
        internal Noesis.Path Icon;
        internal TextBlock Label;
        internal TextBlock SubLabel;
        internal EwKeyTone Tone;
        internal bool Hovered;
    }

    internal sealed class EwSegButton
    {
        internal Button Button;
        internal Noesis.Path Icon;
        internal TextBlock Label;
        internal bool Active;
        internal bool Hovered;
    }

    internal sealed class EwEmitterSwitch
    {
        internal Button Button;
        internal Border Pip;
        internal TextBlock Label;
        internal TextBlock Tag;
        internal bool IsJammer;
        internal bool Active;
        internal bool Hovered;
    }

    /// <summary>
    /// Vanilla Sea Power Noesis UI building blocks (sharp 0px corners, 1px hairlines,
    /// compact 9.5-11px typography, and hover tooltips for explanatory prose).
    /// </summary>
    internal static class EwUiPrimitives
    {
        internal static Border MakeCard(string headerTitle, EwIconKind? headerIcon, out StackPanel headerRight, out StackPanel body)
        {
            EwTheme.EnsureInitialized();

            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var headerLeft = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (headerIcon.HasValue)
            {
                Noesis.Path iconPath = EwIcons.Create(headerIcon.Value, 11f, EwTheme.SandActive);
                iconPath.Margin = new Thickness(0f, 0f, 5f, 0f);
                headerLeft.Children.Add(iconPath);
            }

            headerLeft.Children.Add(new TextBlock
            {
                Text = headerTitle ?? string.Empty,
                Foreground = EwTheme.TextLight,
                FontSize = 10.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(headerLeft, 0);
            headerGrid.Children.Add(headerLeft);

            headerRight = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(headerRight, 1);
            headerGrid.Children.Add(headerRight);

            var headerStrip = new Border
            {
                Background = EwTheme.HeaderBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(0f, 0f, 0f, 1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(7f, 4f, 7f, 4f),
                Child = headerGrid
            };

            body = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(7f, 6f, 7f, 6f)
            };

            var rootStack = new StackPanel { Orientation = Orientation.Vertical };
            rootStack.Children.Add(headerStrip);
            rootStack.Children.Add(body);

            return new Border
            {
                Background = EwTheme.CardBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Margin = new Thickness(0f, 0f, 0f, 6f),
                Child = rootStack
            };
        }

        internal static Button MakeButton(
            string label,
            EwIconKind? icon,
            Action onClick,
            string tipTitle,
            string tipBody,
            float minWidth = 0f)
        {
            EwTheme.EnsureInitialized();

            var contentStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            Noesis.Path iconPath = null;
            if (icon.HasValue)
            {
                iconPath = EwIcons.Create(icon.Value, 11f, EwTheme.TextLight);
                if (!string.IsNullOrEmpty(label))
                    iconPath.Margin = new Thickness(0f, 0f, 4f, 0f);
                contentStack.Children.Add(iconPath);
            }

            TextBlock labelBlock = null;
            if (!string.IsNullOrEmpty(label))
            {
                labelBlock = new TextBlock
                {
                    Text = label,
                    Foreground = EwTheme.TextLight,
                    FontSize = 10f,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                contentStack.Children.Add(labelBlock);
            }

            var btn = new Button
            {
                Content = contentStack,
                Background = EwTheme.BtnInactive,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                Foreground = EwTheme.TextLight,
                Padding = new Thickness(6f, 3f, 6f, 3f),
                MinHeight = 22f,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Focusable = false
            };

            if (minWidth > 0f)
                btn.MinWidth = minWidth;

            if (onClick != null)
                btn.Click += (s, e) => onClick();

            btn.MouseEnter += (s, e) =>
            {
                if (ReferenceEquals(btn.Background, EwTheme.BtnInactive))
                    btn.Background = EwTheme.BtnHover;
            };
            btn.MouseLeave += (s, e) =>
            {
                if (ReferenceEquals(btn.Background, EwTheme.BtnHover))
                    btn.Background = EwTheme.BtnInactive;
            };

            if (!string.IsNullOrEmpty(tipTitle) || !string.IsNullOrEmpty(tipBody))
                AttachTooltip(btn, tipTitle, tipBody);

            SetButtonState(btn, EwButtonTone.Inactive, labelBlock, iconPath);
            return btn;
        }

        internal static void SetButtonState(Button btn, EwButtonTone tone, TextBlock label = null, Noesis.Path icon = null)
        {
            if (btn == null)
                return;

            EwTheme.EnsureInitialized();

            if ((label == null || icon == null) && btn.Content is StackPanel stack)
            {
                int count = stack.Children.Count;
                for (int i = 0; i < count; i++)
                {
                    UIElement child = stack.Children[i];
                    if (label == null && child is TextBlock tb)
                        label = tb;
                    else if (icon == null && child is Noesis.Path p)
                        icon = p;
                }
            }

            Brush bg;
            Brush border;
            Brush fg;

            switch (tone)
            {
                case EwButtonTone.SandActive:
                    bg = EwTheme.SandActive;
                    border = EwTheme.SandBorder;
                    fg = EwTheme.SandText;
                    break;
                case EwButtonTone.Green:
                    bg = EwTheme.GreenBg;
                    border = EwTheme.GreenFg;
                    fg = EwTheme.GreenFg;
                    break;
                case EwButtonTone.Red:
                    bg = EwTheme.RedBg;
                    border = EwTheme.RedFg;
                    fg = EwTheme.RedFg;
                    break;
                case EwButtonTone.Cyan:
                    bg = EwTheme.CyanBg;
                    border = EwTheme.CyanFg;
                    fg = EwTheme.CyanFg;
                    break;
                case EwButtonTone.Purple:
                    bg = EwTheme.PurpleBg;
                    border = EwTheme.PurpleFg;
                    fg = EwTheme.PurpleFg;
                    break;
                default:
                    bg = (btn.IsMouseOver && ReferenceEquals(btn.Background, EwTheme.BtnHover))
                        ? EwTheme.BtnHover
                        : EwTheme.BtnInactive;
                    border = EwTheme.BorderPrimary;
                    fg = EwTheme.TextLight;
                    break;
            }

            btn.Background = bg;
            btn.BorderBrush = border;
            btn.Foreground = fg;

            if (label != null)
                label.Foreground = fg;
            if (icon != null)
                icon.Fill = fg;
        }

        internal static Border MakePill(string text, EwPillTone tone)
        {
            EwTheme.EnsureInitialized();

            var txt = new TextBlock
            {
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };

            var pill = new Border
            {
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(5f, 1f, 5f, 1f),
                VerticalAlignment = VerticalAlignment.Center,
                Child = txt
            };

            SetPill(pill, txt, text, tone);
            return pill;
        }

        internal static void SetPill(Border pill, TextBlock txt, string text, EwPillTone tone)
        {
            if (pill == null)
                return;

            EwTheme.EnsureInitialized();

            if (txt == null && pill.Child is TextBlock childTxt)
                txt = childTxt;

            Brush bg;
            Brush border;
            Brush fg;

            switch (tone)
            {
                case EwPillTone.Ok:
                    bg = EwTheme.GreenBg;
                    border = EwTheme.GreenFg;
                    fg = EwTheme.GreenFg;
                    break;
                case EwPillTone.Warn:
                    bg = EwTheme.SandActive;
                    border = EwTheme.SandBorder;
                    fg = EwTheme.SandText;
                    break;
                case EwPillTone.Bad:
                    bg = EwTheme.RedBg;
                    border = EwTheme.RedFg;
                    fg = EwTheme.RedFg;
                    break;
                case EwPillTone.Cyan:
                    bg = EwTheme.CyanBg;
                    border = EwTheme.CyanFg;
                    fg = EwTheme.CyanFg;
                    break;
                case EwPillTone.Purple:
                    bg = EwTheme.PurpleBg;
                    border = EwTheme.PurpleFg;
                    fg = EwTheme.PurpleFg;
                    break;
                default:
                    bg = EwTheme.BtnInactive;
                    border = EwTheme.BorderPrimary;
                    fg = EwTheme.TextMuted;
                    break;
            }

            pill.Background = bg;
            pill.BorderBrush = border;

            if (txt != null)
            {
                string next = text ?? string.Empty;
                if (!string.Equals(txt.Text, next, StringComparison.Ordinal))
                    txt.Text = next;
                txt.Foreground = fg;
            }
        }

        internal static Grid MakeRatioBar(out Border fill, out Border lossFill, float height = 7f)
        {
            EwTheme.EnsureInitialized();

            float safeHeight = height > 3f ? height : 7f;
            var container = new Grid
            {
                Height = safeHeight,
                ClipToBounds = true
            };

            container.Children.Add(new Border
            {
                Background = EwTheme.HeaderBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f)
            });

            var innerGrid = new Grid
            {
                Margin = new Thickness(1f),
                ClipToBounds = true
            };

            fill = new Border
            {
                Background = EwTheme.CyanFg,
                CornerRadius = new CornerRadius(0f),
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 0f
            };
            innerGrid.Children.Add(fill);

            lossFill = new Border
            {
                Background = EwTheme.RedFg,
                CornerRadius = new CornerRadius(0f),
                HorizontalAlignment = HorizontalAlignment.Right,
                Width = 0f
            };
            innerGrid.Children.Add(lossFill);

            container.Children.Add(innerGrid);
            return container;
        }

        internal static StackPanel MakeSignalMeter(int barsActive)
        {
            EwTheme.EnsureInitialized();

            int clamped = barsActive < 0 ? 0 : (barsActive > 4 ? 4 : barsActive);
            Brush activeBrush = clamped <= 1
                ? EwTheme.RedFg
                : (clamped == 2 ? EwTheme.SandActive : EwTheme.GreenFg);

            var meter = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Height = 13f
            };

            for (int i = 0; i < 4; i++)
            {
                float barHeight = 4f + (i * 3f);
                meter.Children.Add(new Border
                {
                    Width = 3f,
                    Height = barHeight,
                    CornerRadius = new CornerRadius(0f),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = i < 3 ? new Thickness(0f, 0f, 1.5f, 0f) : new Thickness(0f),
                    Background = i < clamped ? activeBrush : EwTheme.BorderPrimary
                });
            }

            return meter;
        }

        internal static void AttachTooltip(FrameworkElement target, string title, string body)
        {
            if (target == null)
                return;

            EwTheme.EnsureInitialized();

            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                MaxWidth = 280f
            };

            if (!string.IsNullOrEmpty(title))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = title,
                    Foreground = EwTheme.SandActive,
                    FontSize = 10.5f,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0f, 0f, 0f, string.IsNullOrEmpty(body) ? 0f : 3f),
                    TextWrapping = TextWrapping.Wrap
                });
            }

            if (!string.IsNullOrEmpty(body))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = body,
                    Foreground = EwTheme.TextLight,
                    FontSize = 10f,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            var tipBorder = new Border
            {
                Background = EwTheme.TipBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(8f, 6f, 8f, 6f),
                Child = stack
            };

            ToolTipService.SetToolTip(target, tipBorder);
            ToolTipService.SetShowDuration(target, int.MaxValue);
        }

        // =====================================================================
        // HYBRID CONSOLE PRIMITIVES
        // =====================================================================

        internal static EwPushKey MakePushKey(
            string label,
            EwIconKind? icon,
            Action onClick,
            string tipTitle,
            string tipBody,
            string initialSub = null,
            bool compact = false,
            float minWidth = 0f)
        {
            EwTheme.EnsureInitialized();

            var key = new EwPushKey();
            var outer = new Grid();

            key.Led = new Border
            {
                Height = 2.5f,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = EwTheme.LedOff,
                IsHitTestVisible = false
            };
            outer.Children.Add(key.Led);

            var stack = new StackPanel
            {
                Orientation = compact ? Orientation.Horizontal : Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = compact ? new Thickness(7f, 6f, 7f, 4f) : new Thickness(4f, 7f, 4f, 5f),
                IsHitTestVisible = false
            };

            if (icon.HasValue)
            {
                key.Icon = EwIcons.Create(icon.Value, compact ? 11f : 13f, EwTheme.TextMuted);
                key.Icon.Margin = compact
                    ? new Thickness(0f, 0f, string.IsNullOrEmpty(label) ? 0f : 4f, 0f)
                    : new Thickness(0f, 0f, 0f, 3f);
                stack.Children.Add(key.Icon);
            }

            if (!string.IsNullOrEmpty(label))
            {
                key.Label = new TextBlock
                {
                    Text = label,
                    Foreground = EwTheme.TextMuted,
                    FontSize = 9.5f,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                };
                stack.Children.Add(key.Label);
            }

            if (!compact)
            {
                key.SubLabel = new TextBlock
                {
                    Text = initialSub ?? string.Empty,
                    Foreground = EwTheme.TextMuted,
                    FontSize = 8f,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    Opacity = 0.78f,
                    Margin = new Thickness(0f, 1.5f, 0f, 0f),
                    Visibility = string.IsNullOrEmpty(initialSub) ? Visibility.Collapsed : Visibility.Visible
                };
                stack.Children.Add(key.SubLabel);
            }

            outer.Children.Add(stack);

            key.Button = new Button
            {
                Content = outer,
                Background = EwTheme.BtnInactive,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                Padding = new Thickness(0f),
                MinHeight = compact ? 24f : 42f,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Focusable = false
            };
            if (minWidth > 0f)
                key.Button.MinWidth = minWidth;

            if (onClick != null)
                key.Button.Click += (s, e) => onClick();

            key.Button.MouseEnter += (s, e) =>
            {
                key.Hovered = true;
                ApplyPushKeyVisual(key);
            };
            key.Button.MouseLeave += (s, e) =>
            {
                key.Hovered = false;
                ApplyPushKeyVisual(key);
            };

            if (!string.IsNullOrEmpty(tipTitle) || !string.IsNullOrEmpty(tipBody))
                AttachTooltip(key.Button, tipTitle, tipBody);

            ApplyPushKeyVisual(key);
            return key;
        }

        internal static void SetPushKeyState(EwPushKey key, EwKeyTone tone, string label = null, string sub = null, bool? enabled = null)
        {
            if (key?.Button == null)
                return;

            if (label != null && key.Label != null && !string.Equals(key.Label.Text, label, StringComparison.Ordinal))
                key.Label.Text = label;

            if (sub != null && key.SubLabel != null)
            {
                if (!string.Equals(key.SubLabel.Text, sub, StringComparison.Ordinal))
                    key.SubLabel.Text = sub;
                Visibility vis = sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (key.SubLabel.Visibility != vis)
                    key.SubLabel.Visibility = vis;
            }

            if (enabled.HasValue)
            {
                key.Button.IsEnabled = enabled.Value;
                key.Button.Opacity = enabled.Value ? 1f : 0.50f;
            }

            if (key.Tone != tone)
            {
                key.Tone = tone;
                ApplyPushKeyVisual(key);
            }
        }

        private static void ApplyPushKeyVisual(EwPushKey key)
        {
            if (key?.Button == null)
                return;

            EwTheme.EnsureInitialized();

            Brush bg;
            Brush border;
            Brush led;
            Brush fg;

            switch (key.Tone)
            {
                case EwKeyTone.Active:
                    bg = EwTheme.KeyActiveBg;
                    border = EwTheme.SandBorder;
                    led = EwTheme.SandActive;
                    fg = EwTheme.SandActive;
                    break;
                case EwKeyTone.Alert:
                    bg = EwTheme.RedBg;
                    border = EwTheme.RedFg;
                    led = EwTheme.RedFg;
                    fg = EwTheme.RedFg;
                    break;
                default:
                    bg = key.Hovered ? EwTheme.BtnHover : EwTheme.BtnInactive;
                    border = EwTheme.BorderPrimary;
                    led = EwTheme.LedOff;
                    fg = key.Hovered ? EwTheme.TextLight : EwTheme.TextMuted;
                    break;
            }

            key.Button.Background = bg;
            key.Button.BorderBrush = border;
            if (key.Led != null)
                key.Led.Background = led;
            if (key.Label != null)
                key.Label.Foreground = fg;
            if (key.Icon != null)
                key.Icon.Fill = fg;
            if (key.SubLabel != null)
                key.SubLabel.Foreground = fg;
        }

        internal static EwSegButton MakeSegButton(
            string label,
            EwIconKind? icon,
            Action onClick,
            string tipTitle,
            string tipBody)
        {
            EwTheme.EnsureInitialized();

            var seg = new EwSegButton();
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            if (icon.HasValue)
            {
                seg.Icon = EwIcons.Create(icon.Value, 10.5f, EwTheme.TextMuted);
                if (!string.IsNullOrEmpty(label))
                    seg.Icon.Margin = new Thickness(0f, 0f, 3.5f, 0f);
                content.Children.Add(seg.Icon);
            }

            if (!string.IsNullOrEmpty(label))
            {
                seg.Label = new TextBlock
                {
                    Text = label,
                    Foreground = EwTheme.TextMuted,
                    FontSize = 9.5f,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                content.Children.Add(seg.Label);
            }

            seg.Button = new Button
            {
                Content = content,
                Background = EwTheme.Transparent,
                BorderBrush = EwTheme.Transparent,
                BorderThickness = new Thickness(1f),
                Padding = new Thickness(5f, 3f, 5f, 3f),
                MinHeight = 20f,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Focusable = false
            };

            if (onClick != null)
                seg.Button.Click += (s, e) => onClick();

            seg.Button.MouseEnter += (s, e) =>
            {
                seg.Hovered = true;
                ApplySegButtonVisual(seg);
            };
            seg.Button.MouseLeave += (s, e) =>
            {
                seg.Hovered = false;
                ApplySegButtonVisual(seg);
            };

            if (!string.IsNullOrEmpty(tipTitle) || !string.IsNullOrEmpty(tipBody))
                AttachTooltip(seg.Button, tipTitle, tipBody);

            ApplySegButtonVisual(seg);
            return seg;
        }

        internal static void SetSegButtonState(EwSegButton seg, bool active, string label = null, bool? enabled = null)
        {
            if (seg?.Button == null)
                return;

            if (label != null && seg.Label != null && !string.Equals(seg.Label.Text, label, StringComparison.Ordinal))
                seg.Label.Text = label;

            if (enabled.HasValue)
            {
                seg.Button.IsEnabled = enabled.Value;
                seg.Button.Opacity = enabled.Value ? 1f : 0.35f;
            }

            if (seg.Active != active)
            {
                seg.Active = active;
                ApplySegButtonVisual(seg);
            }
        }

        private static void ApplySegButtonVisual(EwSegButton seg)
        {
            if (seg?.Button == null)
                return;

            EwTheme.EnsureInitialized();

            if (seg.Active)
            {
                seg.Button.Background = EwTheme.SandActive;
                seg.Button.BorderBrush = EwTheme.SandBorder;
                if (seg.Label != null)
                {
                    seg.Label.Foreground = EwTheme.SandText;
                    seg.Label.FontWeight = FontWeights.Bold;
                }
                if (seg.Icon != null)
                    seg.Icon.Fill = EwTheme.SandText;
            }
            else
            {
                seg.Button.Background = seg.Hovered ? EwTheme.BtnHover : EwTheme.Transparent;
                seg.Button.BorderBrush = EwTheme.Transparent;
                Brush fg = seg.Hovered ? EwTheme.TextLight : EwTheme.TextMuted;
                if (seg.Label != null)
                {
                    seg.Label.Foreground = fg;
                    seg.Label.FontWeight = FontWeights.SemiBold;
                }
                if (seg.Icon != null)
                    seg.Icon.Fill = fg;
            }
        }

        internal static Border MakeSegTray(params EwSegButton[] items)
        {
            EwTheme.EnsureInitialized();

            var grid = new Grid();
            for (int i = 0; i < items.Length; i++)
            {
                if (i > 0)
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2f, GridUnitType.Pixel) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                Grid.SetColumn(items[i].Button, i * 2);
                grid.Children.Add(items[i].Button);
            }

            return new Border
            {
                Background = EwTheme.RecessBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(2f),
                Child = grid
            };
        }

        internal static Grid MakeLabeledTrayRow(string label, out TextBlock subLabelText, params EwSegButton[] items)
        {
            EwTheme.EnsureInitialized();

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54f, GridUnitType.Pixel) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            var labelStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Center
            };
            labelStack.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = EwTheme.TextMuted,
                FontSize = 9f,
                FontWeight = FontWeights.Bold
            });
            subLabelText = new TextBlock
            {
                Text = string.Empty,
                Foreground = EwTheme.TextDim,
                FontSize = 8f,
                FontWeight = FontWeights.Bold,
                Visibility = Visibility.Collapsed
            };
            labelStack.Children.Add(subLabelText);
            Grid.SetColumn(labelStack, 0);
            row.Children.Add(labelStack);

            Border tray = MakeSegTray(items);
            Grid.SetColumn(tray, 2);
            row.Children.Add(tray);
            return row;
        }

        internal static EwEmitterSwitch MakeEmitterSwitch(
            string label,
            string tag,
            bool isJammer,
            Action onClick,
            string tipTitle,
            string tipBody)
        {
            EwTheme.EnsureInitialized();

            var sw = new EwEmitterSwitch { IsJammer = isJammer };
            var stack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            sw.Pip = new Border
            {
                Width = 6f,
                Height = 6f,
                CornerRadius = new CornerRadius(3f),
                Margin = new Thickness(0f, 0f, 5f, 0f),
                VerticalAlignment = VerticalAlignment.Center,
                Background = EwTheme.TextDim
            };
            stack.Children.Add(sw.Pip);

            sw.Label = new TextBlock
            {
                Text = label,
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            stack.Children.Add(sw.Label);

            if (!string.IsNullOrEmpty(tag))
            {
                sw.Tag = new TextBlock
                {
                    Text = tag,
                    Foreground = EwTheme.TextDim,
                    FontSize = 8.5f,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(5f, 0f, 0f, 0f),
                    VerticalAlignment = VerticalAlignment.Center
                };
                stack.Children.Add(sw.Tag);
            }

            sw.Button = new Button
            {
                Content = stack,
                Background = EwTheme.BtnInactive,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                Padding = new Thickness(6f, 3f, 6f, 3f),
                Margin = new Thickness(0f, 0f, 4f, 4f),
                Focusable = false
            };

            if (onClick != null)
                sw.Button.Click += (s, e) => onClick();

            sw.Button.MouseEnter += (s, e) =>
            {
                sw.Hovered = true;
                ApplyEmitterSwitchVisual(sw);
            };
            sw.Button.MouseLeave += (s, e) =>
            {
                sw.Hovered = false;
                ApplyEmitterSwitchVisual(sw);
            };

            if (!string.IsNullOrEmpty(tipTitle) || !string.IsNullOrEmpty(tipBody))
                AttachTooltip(sw.Button, tipTitle, tipBody);

            ApplyEmitterSwitchVisual(sw);
            return sw;
        }

        internal static void SetEmitterSwitchState(EwEmitterSwitch sw, bool active)
        {
            if (sw?.Button == null)
                return;
            if (sw.Active != active)
            {
                sw.Active = active;
                ApplyEmitterSwitchVisual(sw);
            }
        }

        private static void ApplyEmitterSwitchVisual(EwEmitterSwitch sw)
        {
            if (sw?.Button == null)
                return;

            EwTheme.EnsureInitialized();

            if (sw.Active)
            {
                sw.Button.Background = EwTheme.KeyActiveBg;
                sw.Button.BorderBrush = EwTheme.SandBorder;
                sw.Pip.Background = sw.IsJammer ? EwTheme.PurpleFg : EwTheme.SandActive;
                sw.Label.Foreground = EwTheme.TextLight;
            }
            else
            {
                sw.Button.Background = sw.Hovered ? EwTheme.BtnHover : EwTheme.BtnInactive;
                sw.Button.BorderBrush = EwTheme.BorderPrimary;
                sw.Pip.Background = EwTheme.TextDim;
                sw.Label.Foreground = sw.Hovered ? EwTheme.TextLight : EwTheme.TextMuted;
            }
        }

        internal static Border MakeLcdStrip(UIElement child)
        {
            EwTheme.EnsureInitialized();
            return new Border
            {
                Background = EwTheme.RecessBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(7f, 4f, 7f, 4f),
                Child = child
            };
        }

        internal static StackPanel MakeStatusReadout(string initialText, EwPillTone tone, out TextBlock dot, out TextBlock text)
        {
            EwTheme.EnsureInitialized();
            dot = new TextBlock
            {
                Text = "●",
                FontSize = 8f,
                Margin = new Thickness(0f, 0f, 4f, 0f),
                VerticalAlignment = VerticalAlignment.Center
            };
            text = new TextBlock
            {
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var stack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            stack.Children.Add(dot);
            stack.Children.Add(text);
            SetStatusReadout(dot, text, initialText, tone);
            return stack;
        }

        internal static void SetStatusReadout(TextBlock dot, TextBlock text, string label, EwPillTone tone)
        {
            EwTheme.EnsureInitialized();
            Brush fg;
            switch (tone)
            {
                case EwPillTone.Ok: fg = EwTheme.GreenFg; break;
                case EwPillTone.Warn: fg = EwTheme.SandActive; break;
                case EwPillTone.Bad: fg = EwTheme.RedFg; break;
                case EwPillTone.Cyan: fg = EwTheme.CyanFg; break;
                case EwPillTone.Purple: fg = EwTheme.PurpleFg; break;
                default: fg = EwTheme.TextMuted; break;
            }
            if (dot != null)
                dot.Foreground = fg;
            if (text != null)
            {
                string next = label ?? string.Empty;
                if (!string.Equals(text.Text, next, StringComparison.Ordinal))
                    text.Text = next;
                text.Foreground = fg;
            }
        }
    }
}
