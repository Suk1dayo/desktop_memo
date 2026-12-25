using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using WinForms = System.Windows.Forms;
using WpfBrush = System.Windows.Media.Brush;

namespace DesktopMemo
{
    public class TrayMenuWindow : Window
    {
        private readonly TrayAndAppController _controller;
        private readonly ThemePalette _pal;
        private Border _outerCard;
        private bool _isClosing = false;

        public TrayMenuWindow(TrayAndAppController controller)
        {
            _controller = controller;
            _pal = ThemeService.GetPalette(controller.Config.PanelTheme, 0.99);

            Title = "DesktopMemo 托盘菜单";
            Width = 286;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            FontFamily = ThemeService.AppFontFamily;
            Foreground = _pal.TextPrimary;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            Deactivated += delegate { SafeClose(); };
            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    SafeClose();
                    e.Handled = true;
                }
            };

            BuildUi();
        }

        public void SafeClose()
        {
            if (_isClosing) return;
            _isClosing = true;
            try { Close(); } catch { }
        }

        public void ShowAtCursor()
        {
            Win32Native.POINT pt;
            Win32Native.GetCursorPos(out pt);

            Left = -10000;
            Top = -10000;
            Show();
            UpdateLayout();

            double dpiScaleX = 1.0;
            double dpiScaleY = 1.0;
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                Matrix m = src.CompositionTarget.TransformFromDevice;
                dpiScaleX = m.M11;
                dpiScaleY = m.M22;
            }

            double curX = pt.X * dpiScaleX;
            double curY = pt.Y * dpiScaleY;

            WinForms.Screen screen = WinForms.Screen.FromPoint(new System.Drawing.Point(pt.X, pt.Y));
            double waLeft = screen.WorkingArea.Left * dpiScaleX;
            double waTop = screen.WorkingArea.Top * dpiScaleY;
            double waRight = screen.WorkingArea.Right * dpiScaleX;
            double waBottom = screen.WorkingArea.Bottom * dpiScaleY;

            double w = ActualWidth > 0 ? ActualWidth : Width;
            double h = ActualHeight > 0 ? ActualHeight : 420;
            const double shadowMargin = 10.0;
            const double edgePad = 6.0;

            double targetX = curX - w * 0.5;
            double minX = waLeft - shadowMargin + edgePad;
            double maxX = waRight - w + shadowMargin - edgePad;
            if (targetX > maxX) targetX = maxX;
            if (targetX < minX) targetX = minX;

            double targetY;
            if (curY >= waBottom - 2.0)
            {
                // Cursor on bottom taskbar: dock visible card bottom 4px snugly above taskbar
                targetY = waBottom - h + shadowMargin - 4.0;
            }
            else
            {
                targetY = curY - h + shadowMargin - 6.0;
                double minY = waTop - shadowMargin + edgePad;
                double maxY = waBottom - h + shadowMargin - 4.0;
                if (targetY < minY) targetY = minY;
                if (targetY > maxY) targetY = maxY;
            }

            double originX = Math.Max(0.15, Math.Min(0.92, (curX - targetX) / Math.Max(1.0, w)));
            Left = targetX;
            Top = targetY;

            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero) Win32Native.SetForegroundWindow(hwnd);
                Activate();
            }
            catch { }

            SpringAnimationHelper.AnimateCornerPopIn(_outerCard, new Point(originX, 1.0), 145);
        }

        private void BuildUi()
        {
            AppConfig cfg = _controller.Config;
            bool loggedIn = !string.IsNullOrWhiteSpace(cfg.CloudAuthToken) && !string.IsNullOrWhiteSpace(cfg.CloudUserEmail);

            var host = new Grid { Margin = new Thickness(10) };
            var shadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = 4,
                Opacity = _pal.IsDark ? 0.50 : 0.20
            };
            shadow.Freeze();

            _outerCard = new Border
            {
                Background = _pal.PopupBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(6),
                Effect = shadow,
                Opacity = 0.0
            };

            var stack = new StackPanel();

            // Mini branded header
            var header = new DockPanel
            {
                Margin = new Thickness(8, 5, 8, 6),
                LastChildFill = false
            };
            var brandLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var logo = Icons.Make("logo", 14, _pal.AccentBg, 1.9);
            logo.Margin = new Thickness(0, 0, 6, 0);
            brandLeft.Children.Add(logo);
            brandLeft.Children.Add(new TextBlock
            {
                Text = "DesktopMemo",
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = _pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });
            brandLeft.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = _pal.HoverBg,
                Padding = new Thickness(4, 0.5, 4, 0.5),
                Margin = new Thickness(5, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = AppMeta.VersionTag,
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = _pal.TextSecondary
                }
            });
            DockPanel.SetDock(brandLeft, Dock.Left);
            header.Children.Add(brandLeft);

            var connPill = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = loggedIn
                    ? ThemeService.BrushFromHexAlpha("#10B981", _pal.IsDark ? (byte)42 : (byte)26)
                    : _pal.HoverBg,
                Padding = new Thickness(6, 1.5, 6, 1.5),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = loggedIn ? "云端已连" : "本地模式",
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = loggedIn ? ThemeService.BrushFromHex(_pal.IsDark ? "#6EE7B7" : "#047857") : _pal.TextSecondary
                }
            };
            DockPanel.SetDock(connPill, Dock.Right);
            header.Children.Add(connPill);
            stack.Children.Add(header);
            stack.Children.Add(CreateDivider());

            // Group 1: Main actions
            stack.Children.Add(CreateMenuRow("window", "打开主面板", cfg.HotkeyShowPanel, false, delegate { _controller.ShowDashboardWindow(); }));
            stack.Children.Add(CreateMenuRow("search", "极速召唤浮窗", cfg.HotkeyNewTask, false, delegate { _controller.OpenSpotlightCaptureWindow(); }));
            stack.Children.Add(CreateMenuRow("plus", "新建日程弹窗", "", false, delegate { _controller.OpenNewTaskDialog(new MemoTask(), null); }));
            stack.Children.Add(CreateMenuRow("sticky", "新建独立便签", cfg.HotkeyNewSticky, false, delegate { _controller.CreateNewStickyNote("custom", false); }));
            if (cfg.VoiceMemoEnabled)
            {
                stack.Children.Add(CreateMenuRow("mic", "语音快捷备忘", cfg.HotkeyVoiceMemo, false, delegate { _controller.ToggleOrStartVoiceMemoFromMenu(); }));
            }
            if (cfg.MisEnabled)
            {
                stack.Children.Add(CreateMenuRow("calendar", "打开课表便签", "", false, delegate { _controller.OpenOrFocusTimetableStickyNote(); }));
            }
            stack.Children.Add(CreateMenuRow("image", "AI 文本 / 识图提取", "", false, delegate { _controller.OpenChatExtractDialog("", null); }));
            stack.Children.Add(CreateMenuRow("sparkles", "AI 智能排序", "", false, delegate
            {
                _controller.ShowDashboardWindow();
                var dash = Application.Current != null ? Application.Current.MainWindow as DashboardWindow : null;
                if (dash != null) dash.TriggerAiSortFromOutside();
            }));

            stack.Children.Add(CreateDivider());

            // Group 2: Inline Display Mode Pill Bar
            var modeHeader = new TextBlock
            {
                Text = "桌面展示模式",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextSecondary,
                Margin = new Thickness(9, 2, 8, 4)
            };
            stack.Children.Add(modeHeader);

            var modeTrack = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = _pal.SurfaceBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2.5),
                Margin = new Thickness(6, 0, 6, 4)
            };
            var modeGrid = new UniformGrid { Columns = 3 };
            string curMode = cfg.DisplayMode ?? "both";
            modeGrid.Children.Add(CreateModePill("仅面板", curMode == "panel", delegate { _controller.SetDisplayMode("panel"); }));
            modeGrid.Children.Add(CreateModePill("仅便签", curMode == "sticky", delegate { _controller.SetDisplayMode("sticky"); }));
            modeGrid.Children.Add(CreateModePill("混合", curMode == "both", delegate { _controller.SetDisplayMode("both"); }));
            modeTrack.Child = modeGrid;
            stack.Children.Add(modeTrack);

            // Group 3: Visibility & Sticky controls
            stack.Children.Add(CreateMenuRow("eye", "显示 / 隐藏全部", cfg.HotkeyToggleAll, false, delegate { _controller.ToggleShowHideAll(); }));
            stack.Children.Add(CreateMenuRow("pin", "全部贴在桌面", "", false, delegate { _controller.SetAllPinToDesktop(); }));
            stack.Children.Add(CreateMenuRow("lock", "锁定全部独立便签", "", false, delegate { _controller.SetAllStickiesLocked(true); }));
            stack.Children.Add(CreateMenuRow("unlock", "解锁全部独立便签", "", false, delegate { _controller.SetAllStickiesLocked(false); }));

            stack.Children.Add(CreateDivider());

            // Group 4: System & Utility
            bool autoStart = Win32Native.IsAutoStartEnabled();
            stack.Children.Add(CreateMenuRow(
                "check",
                "Windows 开机自动启动",
                autoStart ? "已开启" : "未开启",
                false,
                delegate
                {
                    bool target = !Win32Native.IsAutoStartEnabled();
                    string err;
                    if (!_controller.SetAutoStart(target, out err))
                    {
                        GlassControlStyles.ShowNoticeDialog(null, "提示", "设置开机自启失败：" + err, _pal, ThemeService.GetScaleMetrics(cfg.UiScale, cfg.PanelFontSize), true);
                    }
                    else
                    {
                        _controller.RefreshAllViews();
                    }
                },
                autoStart ? ThemeService.BrushFromHex(_pal.IsDark ? "#6EE7B7" : "#047857") : _pal.TextSecondary));

            stack.Children.Add(CreateMenuRow("download", "检查软件更新", "", false, async delegate
            {
                await _controller.CheckForUpdatesAndPromptAsync(true);
            }));
            stack.Children.Add(CreateMenuRow("folder", "打开便携数据目录", "", false, delegate { _controller.OpenDataDirectory(); }));
            stack.Children.Add(CreateMenuRow("copy", "立即备份数据", "", false, delegate
            {
                string path = _controller.Storage.CreateBackup();
                if (!string.IsNullOrEmpty(path))
                {
                    GlassControlStyles.ShowNoticeDialog(null, "备份完成", "已备份到：\n" + path, _pal, ThemeService.GetScaleMetrics(cfg.UiScale, cfg.PanelFontSize), false);
                }
            }));

            stack.Children.Add(CreateDivider());

            // Group 5: Quit
            stack.Children.Add(CreateMenuRow("close", "退出桌面备忘录", "", true, delegate
            {
                _controller.Shutdown();
                if (Application.Current != null) Application.Current.Shutdown();
            }));

            _outerCard.Child = stack;
            host.Children.Add(_outerCard);
            Content = host;
        }

        private Border CreateDivider()
        {
            return new Border
            {
                Height = 1,
                Background = _pal.Border,
                Margin = new Thickness(8, 4, 8, 4)
            };
        }

        private Button CreateModePill(string label, bool active, Action onClick)
        {
            var btn = GlassControlStyles.CreateGlassButton(
                label,
                active ? _pal.AccentBg : Brushes.Transparent,
                active ? _pal.AccentFg : _pal.TextSecondary,
                null,
                11.5,
                new Thickness(4, 4, 4, 4),
                6);
            btn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            btn.Click += delegate
            {
                SafeClose();
                if (onClick != null) onClick();
            };
            return btn;
        }

        private Border CreateMenuRow(string iconKey, string label, string rightHint, bool isDanger, Action onClick)
        {
            return CreateMenuRow(iconKey, label, rightHint, isDanger, onClick, null);
        }

        private Border CreateMenuRow(string iconKey, string label, string rightHint, bool isDanger, Action onClick, WpfBrush rightHintBrush)
        {
            WpfBrush fg = isDanger
                ? (_pal.IsDark ? ThemeService.BrushFromHex("#FCA5A5") : ThemeService.BrushFromHex("#B91C1C"))
                : _pal.TextPrimary;
            WpfBrush icBrush = isDanger ? fg : _pal.TextSecondary;
            WpfBrush hoverBg = isDanger
                ? (_pal.IsDark ? ThemeService.BrushFromHexAlpha("#EF4444", 36) : ThemeService.BrushFromHex("#FEF2F2"))
                : _pal.HoverBg;

            var row = new Border
            {
                Height = 30,
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                Padding = new Thickness(9, 0, 9, 0),
                Cursor = Cursors.Hand
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var ic = Icons.Make(iconKey, 14, icBrush, 1.75);
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            ic.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(ic, 0);
            grid.Children.Add(ic);

            var tb = new TextBlock
            {
                Text = label ?? "",
                FontSize = 12.5,
                FontWeight = isDanger ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(tb, 1);
            grid.Children.Add(tb);

            if (!string.IsNullOrWhiteSpace(rightHint))
            {
                var hintTb = new TextBlock
                {
                    Text = rightHint,
                    FontSize = 10.5,
                    FontWeight = rightHintBrush != null ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = rightHintBrush ?? _pal.TextSecondary,
                    Opacity = rightHintBrush != null ? 1.0 : 0.78,
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(hintTb, 2);
                grid.Children.Add(hintTb);
            }

            row.Child = grid;
            row.MouseEnter += delegate { row.Background = hoverBg; };
            row.MouseLeave += delegate { row.Background = Brushes.Transparent; };
            row.MouseLeftButtonUp += delegate
            {
                SafeClose();
                if (onClick != null) onClick();
            };

            return row;
        }
    }
}
