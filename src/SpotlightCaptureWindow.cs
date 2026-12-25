using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DesktopMemo
{
    public class SpotlightCaptureWindow : Window
    {
        private readonly TrayAndAppController _controller;
        private readonly ThemePalette _pal;
        private Border _outerCard;
        private TextBox _inputBox;
        private TextBlock _placeholder;
        private Border _modePill;
        private TextBlock _modePillText;
        private WrapPanel _taskOptionsRow;
        private readonly Button[] _quadBtns = new Button[4];
        private readonly Button[] _ddlBtns = new Button[4];
        private int _selectedQuad = 1;
        private int _selectedDdl = 0; // 0=none, 1=1h, 2=tonight, 3=tomorrow
        private ParcelSmsParseResult _detectedParcel;
        private bool _isClosing = false;

        public bool IsParcelModeDetected { get { return _detectedParcel != null && !string.IsNullOrEmpty(_detectedParcel.Code); } }

        public SpotlightCaptureWindow(TrayAndAppController controller)
        {
            _controller = controller;
            _pal = ThemeService.GetPalette(controller.Config.PanelTheme, 0.99);

            Title = "极速速记";
            Width = 560;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            Rect wa = SystemParameters.WorkArea;
            Left = wa.Left + Math.Max(20, (wa.Width - Width) * 0.5);
            Top = wa.Top + Math.Max(48, wa.Height * 0.22);

            BuildUi();

            Loaded += delegate
            {
                SpringAnimationHelper.AnimatePopIn(_outerCard, 150);
                _inputBox.Focus();
            };
            Deactivated += delegate { SafeClose(); };
            PreviewKeyDown += OnPreviewKeyDownHandler;
        }

        private void BuildUi()
        {
            var host = new Grid { Margin = new Thickness(14) };
            var shadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 28,
                ShadowDepth = 6,
                Opacity = _pal.IsDark ? 0.52 : 0.22
            };
            shadow.Freeze();

            var shadowBackdrop = new Border
            {
                CornerRadius = new CornerRadius(15),
                Background = ThemeService.BrushFromHexAlpha(_pal.PopupBgHexSafe(), 80),
                Effect = shadow,
                IsHitTestVisible = false
            };

            _outerCard = new Border
            {
                Background = _pal.PopupBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(15),
                Padding = new Thickness(14, 12, 14, 11)
            };

            var stack = new StackPanel();

            // Row 1: Hero Input Bar
            var topRow = new Grid();
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leadIcon = Icons.Make("sparkles", 19, _pal.AccentBg, 1.9);
            leadIcon.Margin = new Thickness(2, 0, 10, 0);
            Grid.SetColumn(leadIcon, 0);
            topRow.Children.Add(leadIcon);

            var inputHost = new Grid();
            _placeholder = new TextBlock
            {
                Text = "记一条待办、粘贴取件短信或 Ctrl+V 贴图…",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 14.5,
                Foreground = _pal.TextSecondary,
                Opacity = 0.72,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _inputBox = new TextBox
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 15,
                Foreground = _pal.TextPrimary,
                CaretBrush = _pal.AccentBg,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0, 4, 4, 4)
            };
            _inputBox.TextChanged += OnInputTextChanged;
            inputHost.Children.Add(_placeholder);
            inputHost.Children.Add(_inputBox);
            Grid.SetColumn(inputHost, 1);
            topRow.Children.Add(inputHost);

            _modePillText = new TextBlock
            {
                Text = "Enter 添加",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextSecondary
            };
            _modePill = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = _pal.HoverBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = _modePillText
            };
            Grid.SetColumn(_modePill, 2);
            topRow.Children.Add(_modePill);
            stack.Children.Add(topRow);

            // Hairline separator
            stack.Children.Add(new Border
            {
                Height = 1,
                Background = _pal.Border,
                Margin = new Thickness(0, 9, 0, 8)
            });

            // Row 2: Quick options + superpower actions
            var footDock = new DockPanel();
            var rightActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var aiBtn = GlassControlStyles.CreateIconButton(
                Icons.MakeIconText("sparkles", "AI 拆解", _pal.TextPrimary, 12.5, 11.5, 4),
                _pal.HoverBg, _pal.TextPrimary, _pal.Border, new Thickness(9, 4, 9, 4), 7);
            aiBtn.Margin = new Thickness(0, 0, 5, 0);
            aiBtn.ToolTip = "Ctrl+Enter 打开 AI 提取窗";
            aiBtn.Click += delegate { LaunchAiExtract(); };

            var voiceBtn = GlassControlStyles.CreateIconButton(
                Icons.MakeIconText("mic", "语音", _pal.TextPrimary, 12.5, 11.5, 4),
                _pal.HoverBg, _pal.TextPrimary, _pal.Border, new Thickness(9, 4, 9, 4), 7);
            voiceBtn.Margin = new Thickness(0, 0, 5, 0);
            voiceBtn.Click += delegate
            {
                SafeClose();
                _controller.ToggleOrStartVoiceMemoFromMenu();
            };

            var dashBtn = GlassControlStyles.CreateIconButton(
                Icons.MakeIconText("window", "主面板", _pal.TextPrimary, 12.5, 11.5, 4),
                _pal.HoverBg, _pal.TextPrimary, _pal.Border, new Thickness(9, 4, 9, 4), 7);
            dashBtn.Click += delegate
            {
                SafeClose();
                _controller.ShowDashboardWindow();
            };

            rightActions.Children.Add(aiBtn);
            rightActions.Children.Add(voiceBtn);
            rightActions.Children.Add(dashBtn);
            DockPanel.SetDock(rightActions, Dock.Right);
            footDock.Children.Add(rightActions);

            _taskOptionsRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            string[] qLabels = new string[] { "Q1", "Q2", "Q3", "Q4" };
            for (int i = 0; i < 4; i++)
            {
                int qv = i + 1;
                var qb = GlassControlStyles.CreateGlassButton(qLabels[i], Brushes.Transparent, _pal.TextSecondary, _pal.Border, 11, new Thickness(7, 2.5, 7, 2.5), 6);
                qb.Margin = new Thickness(0, 0, 4, 0);
                qb.Click += delegate { _selectedQuad = qv; RefreshQuickPills(); };
                _quadBtns[i] = qb;
                _taskOptionsRow.Children.Add(qb);
            }

            var sepDot = new TextBlock { Text = "|", Foreground = _pal.Border, Margin = new Thickness(3, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            _taskOptionsRow.Children.Add(sepDot);

            string[] dLabels = new string[] { "无", "1h", "今晚", "明晚" };
            for (int i = 0; i < 4; i++)
            {
                int dv = i;
                var db = GlassControlStyles.CreateGlassButton(dLabels[i], Brushes.Transparent, _pal.TextSecondary, _pal.Border, 11, new Thickness(7, 2.5, 7, 2.5), 6);
                db.Margin = new Thickness(0, 0, 4, 0);
                db.Click += delegate { _selectedDdl = dv; RefreshQuickPills(); };
                _ddlBtns[i] = db;
                _taskOptionsRow.Children.Add(db);
            }
            footDock.Children.Add(_taskOptionsRow);
            stack.Children.Add(footDock);

            _outerCard.Child = stack;
            host.Children.Add(shadowBackdrop);
            host.Children.Add(_outerCard);
            Content = host;
            RefreshQuickPills();
        }

        private void RefreshQuickPills()
        {
            for (int i = 0; i < 4; i++)
            {
                int qv = i + 1;
                bool activeQ = _selectedQuad == qv;
                QuadrantVisual visual = ThemeService.GetQuadrantVisual(qv, _pal.IsDark);
                _quadBtns[i].Background = activeQ ? ThemeService.BrushFromHex(visual.AccentHex) : _pal.HoverBg;
                _quadBtns[i].Foreground = activeQ ? Brushes.White : _pal.TextSecondary;
                _quadBtns[i].BorderBrush = activeQ ? ThemeService.BrushFromHex(visual.AccentHex) : _pal.Border;

                bool activeD = _selectedDdl == i;
                _ddlBtns[i].Background = activeD ? _pal.AccentBg : _pal.HoverBg;
                _ddlBtns[i].Foreground = activeD ? _pal.AccentFg : _pal.TextSecondary;
                _ddlBtns[i].BorderBrush = activeD ? _pal.AccentBg : _pal.Border;
            }
        }

        private void OnInputTextChanged(object sender, TextChangedEventArgs e)
        {
            string txt = _inputBox.Text ?? "";
            _placeholder.Visibility = string.IsNullOrEmpty(txt) ? Visibility.Visible : Visibility.Collapsed;

            _detectedParcel = ParcelSmsParser.Parse(txt);
            if (IsParcelModeDetected)
            {
                _modePillText.Text = "取件码 " + _detectedParcel.Code + " · 回车入盒";
                _modePillText.Foreground = ThemeService.BrushFromHex("#8A5A2B");
                _modePill.Background = ThemeService.BrushFromHex(_pal.IsDark ? "#3B2D1F" : "#FEF3E7");
                _modePill.BorderBrush = ThemeService.BrushFromHex("#C59B6D");
                _taskOptionsRow.Visibility = Visibility.Collapsed;
            }
            else
            {
                _modePillText.Text = "Enter 添加";
                _modePillText.Foreground = _pal.TextSecondary;
                _modePill.Background = _pal.HoverBg;
                _modePill.BorderBrush = _pal.Border;
                _taskOptionsRow.Visibility = Visibility.Visible;
            }
        }

        private void OnPreviewKeyDownHandler(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                SafeClose();
            }
            else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                LaunchAiExtract();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (SubmitCurrentInput())
                {
                    SafeClose();
                }
            }
            else if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                try
                {
                    if (Clipboard.ContainsImage() && !Clipboard.ContainsText())
                    {
                        e.Handled = true;
                        LaunchAiExtract();
                    }
                }
                catch { }
            }
        }

        public void SetInputTextForTest(string text)
        {
            _inputBox.Text = text ?? "";
        }

        public bool SubmitCurrentInput()
        {
            string raw = (_inputBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return false;

            if (IsParcelModeDetected)
            {
                _controller.AddParcel(new ParcelItem
                {
                    Code = _detectedParcel.Code,
                    Courier = _detectedParcel.Courier ?? "",
                    Station = _detectedParcel.Station ?? "",
                    Note = ""
                });
                _inputBox.Text = "";
                return true;
            }

            DateTime? ddl = null;
            if (_selectedDdl == 1) ddl = DateTime.Now.AddHours(1);
            else if (_selectedDdl == 2) ddl = DateTime.Today.AddHours(23).AddMinutes(59);
            else if (_selectedDdl == 3) ddl = DateTime.Today.AddDays(1).AddHours(23).AddMinutes(59);

            _controller.AddTask(new MemoTask
            {
                Title = raw,
                Quadrant = _selectedQuad,
                DeadlineIso = MemoTask.FormatIso(ddl)
            });
            _inputBox.Text = "";
            return true;
        }

        private void LaunchAiExtract()
        {
            SafeClose();
            _controller.OpenChatExtractDialog("", null);
        }

        public void SafeClose()
        {
            if (_isClosing) return;
            _isClosing = true;
            try { Close(); } catch { }
        }
    }

    internal static class ThemePaletteExtensions
    {
        public static string PopupBgHexSafe(this ThemePalette pal)
        {
            return (pal != null && !string.IsNullOrEmpty(pal.SurfaceBgHex)) ? pal.SurfaceBgHex : "#FFFFFF";
        }
    }
}
