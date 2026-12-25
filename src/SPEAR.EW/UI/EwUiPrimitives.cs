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
    }
}
