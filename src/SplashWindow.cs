using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace DesktopMemo
{
    public class SplashWindow : Window
    {
        private readonly Border _shadowBackdrop;
        private readonly Border _card;
        private readonly ScaleTransform _progressScale;
        private readonly DispatcherTimer _dismissTimer;
        private readonly Action _onFinished;
        private bool _closing = false;

        public SplashWindow(AppConfig cfg, Action onFinished)
        {
            _onFinished = onFinished;

            string themeKey = cfg != null ? cfg.PanelTheme : "claude_warm";
            ThemePalette pal = ThemeService.GetPalette(themeKey, 1.0);

            Title = "DesktopMemo " + AppMeta.VersionTag;
            Width = 460;
            Height = 286;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;

            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var root = new Grid { Margin = new Thickness(12) };

            var shadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 22,
                ShadowDepth = 4,
                Opacity = pal.IsDark ? 0.42 : 0.16
            };
            shadow.Freeze();

            _shadowBackdrop = new Border
            {
                Background = pal.CardBg,
                CornerRadius = new CornerRadius(18),
                CacheMode = new BitmapCache { EnableClearType = false },
                Effect = shadow,
                IsHitTestVisible = false
            };
            root.Children.Add(_shadowBackdrop);

            _card = new Border
            {
                Background = pal.CardBg,
                BorderBrush = pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(28, 24, 28, 22)
            };

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

            // Top Brand Row
            var brandRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 14)
            };

            var iconBox = new Border
            {
                Width = 48,
                Height = 48,
                CornerRadius = new CornerRadius(13),
                Background = pal.AccentBg,
                Margin = new Thickness(0, 0, 14, 0),
                Child = new TextBlock
                {
                    Text = "✦",
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 24,
                    FontWeight = FontWeights.Bold,
                    Foreground = pal.AccentFg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            brandRow.Children.Add(iconBox);

            var titleCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = "DesktopMemo",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                Foreground = pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });
            titleRow.Children.Add(new Border
            {
                Background = pal.HoverBg,
                BorderBrush = pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(10, 2, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = AppMeta.VersionTag + " 正式版",
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.AccentBg
                }
            });
            titleCol.Children.Add(titleRow);
            titleCol.Children.Add(new TextBlock
            {
                Text = "把每天的待办与课表，安静地收进桌面角落",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 13,
                Foreground = pal.TextSecondary,
                Margin = new Thickness(0, 4, 0, 0)
            });
            brandRow.Children.Add(titleCol);
            stack.Children.Add(brandRow);

            // Status strip
            var statusPill = new Border
            {
                Background = pal.SurfaceBg,
                BorderBrush = pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 2, 0, 14)
            };
            var statusGrid = new Grid();
            statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string syncHint = (cfg != null && !string.IsNullOrWhiteSpace(cfg.CloudAuthToken))
                ? "● 官方云同步已开启 · gyer.top"
                : "○ 本地即开即用 · 支持 gyer.top 云端同步";
            var leftInfo = new TextBlock
            {
                Text = syncHint,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                Foreground = pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(leftInfo, 0);
            statusGrid.Children.Add(leftInfo);

            var hzTag = new TextBlock
            {
                Text = SpringAnimationHelper.TargetFrameRate + " Hz 自适应",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(hzTag, 1);
            statusGrid.Children.Add(hzTag);
            statusPill.Child = statusGrid;
            stack.Children.Add(statusPill);

            // Progress Track (GPU ScaleTransform only)
            var track = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = pal.HoverBg,
                ClipToBounds = true
            };
            _progressScale = new ScaleTransform(0.05, 1.0);
            var fillBar = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = pal.AccentBg,
                RenderTransformOrigin = new Point(0, 0.5),
                RenderTransform = _progressScale
            };
            track.Child = fillBar;
            stack.Children.Add(track);

            stack.Children.Add(new TextBlock
            {
                Text = "正在唤醒桌面工作区...",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                Foreground = pal.TextSecondary,
                Margin = new Thickness(0, 8, 0, 0)
            });

            _card.Child = stack;
            root.Children.Add(_card);
            Content = root;

            _dismissTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
            _dismissTimer.Tick += delegate
            {
                _dismissTimer.Stop();
                CloseSmoothly();
            };

            Loaded += delegate
            {
                SpringAnimationHelper.AnimatePopIn(_card, 260);
                var sweep = new DoubleAnimation(0.05, 1.0, new Duration(TimeSpan.FromMilliseconds(850)))
                {
                    EasingFunction = SpringAnimationHelper.CreateIosFluid()
                };
                Timeline.SetDesiredFrameRate(sweep, SpringAnimationHelper.TargetFrameRate);
                _progressScale.BeginAnimation(ScaleTransform.ScaleXProperty, sweep);
                _dismissTimer.Start();
            };
        }

        private void CloseSmoothly()
        {
            if (_closing) return;
            _closing = true;
            var fade = new DoubleAnimation(Opacity, 0.0, new Duration(TimeSpan.FromMilliseconds(220)))
            {
                EasingFunction = SpringAnimationHelper.CreateIosFluid()
            };
            Timeline.SetDesiredFrameRate(fade, SpringAnimationHelper.TargetFrameRate);
            fade.Completed += delegate
            {
                try { Close(); } catch { }
                if (_onFinished != null) _onFinished();
            };
            BeginAnimation(Window.OpacityProperty, fade);
        }
    }
}
