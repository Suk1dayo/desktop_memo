using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WpfBrush = System.Windows.Media.Brush;

namespace DesktopMemo
{
    public class CloudAccountDialog : Window
    {
        private readonly TrayAndAppController _controller;
        private readonly Action _onStateChanged;
        private readonly ThemePalette _pal;
        private readonly UiScaleMetrics _scale;

        private TextBlock _topContextTitle;
        private StackPanel _loggedOutPanel;
        private Border _tabSwitchTrack;
        private Button _tabEmailBtn;
        private Button _tabWeChatBtn;
        private bool _wxServerEnabled = false;
        private bool _forceWeChatTab = false;
        private StackPanel _emailLoginPanel;
        private TextBox _emailBox;
        private PasswordBox _passwordBox;
        private TextBox _passwordRevealBox;
        private TextBlock _passwordPlaceholder;
        private Button _passwordEyeBtn;
        private bool _isPasswordVisible = false;
        private bool _syncingPasswordText = false;
        private Button _loginBtn;

        private StackPanel _wechatQrPanel;
        private Image _wxQrImage;
        private TextBlock _wxQrPlaceholder;
        private TextBlock _wxQrStatusText;
        private Button _wxBackToAccountBtn;
        private StackPanel _wxNeedsBindPanel;
        private TextBox _wxBindEmailBox;
        private PasswordBox _wxBindPasswordBox;

        private StackPanel _loggedInPanel;
        private TextBlock _avatarInitialText;
        private TextBlock _profileNickText;
        private TextBlock _profileEmailText;
        private TextBlock _profileSyncText;
        private Border _wxActionRowDivider;
        private FrameworkElement _wxActionRow;
        private TextBlock _wxRowSubtitleText;
        private Button _bindWeChatBtn;
        private Button _unbindWeChatBtn;

        private Border _statusBanner;
        private ContentControl _statusIconHost;
        private TextBlock _statusText;

        private Border _outerCard;
        private Border _shadowBackdrop;
        private bool _isClosingAnim = false;
        private bool _autoCloseOnDeactivate = false;
        private bool _suppressDeactivateClose = false;
        private FrameworkElement _anchorElement;
        private bool _userDragged = false;
        private double _anchorBottomDip = double.NaN;
        private double _anchorLeftDip = double.NaN;
        private double _waLeftDip = 0;
        private double _waTopDip = 0;
        private double _waRightDip = 1280;
        private double _waBottomDip = 720;
        private DispatcherTimer _wxPollTimer;

        public event Action ClosingStarted;
        private string _wxTicket = "";
        private string _wxPurpose = "login";
        private bool _isBindFlowFromLoggedIn = false;

        public CloudAccountDialog(TrayAndAppController controller, Action onStateChanged, bool openWeChatTab = false)
        {
            _controller = controller;
            _onStateChanged = onStateChanged;
            _forceWeChatTab = openWeChatTab;

            AppConfig cfg = _controller.Config;
            _pal = ThemeService.GetPalette(cfg.PanelTheme, Math.Max(0.98, cfg.PanelOpacity));
            _scale = ThemeService.GetScaleMetrics(cfg.UiScale, cfg.PanelFontSize);

            Title = "账号与云端同步";
            Width = 440;
            double workH = SystemParameters.WorkArea.Height > 0 ? SystemParameters.WorkArea.Height : 720;
            SizeToContent = SizeToContent.Height;
            MinHeight = 320;
            MaxHeight = Math.Min(680, Math.Max(460, workH - 60));
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;

            Foreground = _pal.TextPrimary;
            FontFamily = ThemeService.AppFontFamily;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            GlassControlStyles.ApplyToResources(Resources, _pal, _scale);

            Deactivated += delegate
            {
                if (_autoCloseOnDeactivate && !_suppressDeactivateClose && !_isClosingAnim)
                {
                    CloseWithAnim();
                }
            };

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    CloseWithAnim();
                    e.Handled = true;
                }
            };

            BuildUi();
            RefreshState();

            Closed += delegate { StopWeChatPoll(); };

            bool loggedIn = IsLoggedIn();
            if (!loggedIn && openWeChatTab)
            {
                _wxServerEnabled = true;
                UpdateWeChatControlsVisibility();
                SwitchLoggedOutTab(true);
            }
            else if (loggedIn)
            {
                RefreshRemoteBindingAsync();
            }
            CheckWeChatAvailabilityAsync();
        }

        private bool IsLoggedIn()
        {
            AppConfig cfg = _controller.Config;
            return !string.IsNullOrWhiteSpace(cfg.CloudAuthToken) && !string.IsNullOrWhiteSpace(cfg.CloudUserEmail);
        }

        public void SetBottomLeftAnchor(FrameworkElement anchorElement)
        {
            _anchorElement = anchorElement;
        }

        public void EnablePopoverAutoDismiss()
        {
            _autoCloseOnDeactivate = true;
        }

        public void ClosePopup()
        {
            CloseWithAnim();
        }

        public void CloseImmediate()
        {
            if (_isClosingAnim) return;
            _isClosingAnim = true;
            StopWeChatPoll();
            try { Close(); } catch { }
        }

        private static double ClampVal(double val, double min, double max)
        {
            if (max < min) return min;
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        private void ComputeAndApplyBottomLeftPosition()
        {
            double dpiScaleX = 1.0;
            double dpiScaleY = 1.0;
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                Matrix m = src.CompositionTarget.TransformFromDevice;
                dpiScaleX = m.M11;
                dpiScaleY = m.M22;
            }

            System.Windows.Forms.Screen screen = System.Windows.Forms.Screen.PrimaryScreen;
            bool anchored = false;

            if (_anchorElement != null && _anchorElement.IsVisible && PresentationSource.FromVisual(_anchorElement) != null)
            {
                try
                {
                    Point physPt = _anchorElement.PointToScreen(new Point(0, 0));
                    double dipX = physPt.X * dpiScaleX;
                    double dipY = physPt.Y * dpiScaleY;
                    _anchorLeftDip = dipX - 14.0;
                    _anchorBottomDip = dipY - 6.0 + 14.0;
                    screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)Math.Round(physPt.X), (int)Math.Round(physPt.Y)));
                    anchored = true;
                }
                catch { }
            }

            if (!anchored && Owner != null && Owner.IsVisible)
            {
                try
                {
                    double ownerCenterPhysX = (Owner.Left + Owner.ActualWidth * 0.5) / dpiScaleX;
                    double ownerCenterPhysY = (Owner.Top + Owner.ActualHeight * 0.5) / dpiScaleY;
                    screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)Math.Round(ownerCenterPhysX), (int)Math.Round(ownerCenterPhysY)));
                    _anchorLeftDip = Owner.Left + 8.0;
                    _anchorBottomDip = Owner.Top + Owner.ActualHeight - 16.0;
                    anchored = true;
                }
                catch { }
            }

            if (screen == null) screen = System.Windows.Forms.Screen.PrimaryScreen;
            _waLeftDip = screen.WorkingArea.Left * dpiScaleX;
            _waTopDip = screen.WorkingArea.Top * dpiScaleY;
            _waRightDip = screen.WorkingArea.Right * dpiScaleX;
            _waBottomDip = screen.WorkingArea.Bottom * dpiScaleY;

            if (!anchored)
            {
                _anchorLeftDip = _waLeftDip + 10.0;
                _anchorBottomDip = _waBottomDip - 10.0;
            }

            double w = ActualWidth > 0 ? ActualWidth : Width;
            double h = ActualHeight > 0 ? ActualHeight : 420.0;
            Left = ClampVal(_anchorLeftDip, _waLeftDip - 8.0, _waRightDip - w + 8.0);
            Top = ClampVal(_anchorBottomDip - h, _waTopDip - 8.0, _waBottomDip - h + 8.0);
        }

        private void CloseWithAnim()
        {
            if (_isClosingAnim) return;
            StopWeChatPoll();
            if (ClosingStarted != null)
            {
                try { ClosingStarted(); } catch { }
            }
            if (IsVisible && _outerCard != null)
            {
                _isClosingAnim = true;
                if (_shadowBackdrop != null) SpringAnimationHelper.AnimateOpacity(_shadowBackdrop, 1.0, 0.0, 120);
                SpringAnimationHelper.AnimateCornerPopOut(_outerCard, new Point(0.08, 1.0), 130, delegate { try { Close(); } catch { } });
            }
            else
            {
                Close();
            }
        }

        private void BuildUi()
        {
            var hostGrid = new Grid { Margin = new Thickness(14) };

            var shadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 26,
                ShadowDepth = 6,
                Opacity = _pal.IsDark ? 0.50 : 0.16
            };
            shadow.Freeze();

            _shadowBackdrop = new Border
            {
                Background = _pal.CardBg,
                CornerRadius = new CornerRadius(18),
                CacheMode = new BitmapCache { EnableClearType = false },
                Effect = shadow,
                IsHitTestVisible = false,
                Opacity = 0.0
            };

            _outerCard = new Border
            {
                Background = _pal.CardBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(24, 14, 24, 22),
                Opacity = 0.0
            };

            var root = new DockPanel();

            // Minimal draggable top bar
            var header = new DockPanel
            {
                LastChildFill = false,
                Margin = new Thickness(0, 0, 0, 4),
                Background = Brushes.Transparent
            };
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    _userDragged = true;
                    try { DragMove(); } catch { }
                }
            };

            _topContextTitle = new TextBlock
            {
                Text = "账号与云端同步",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            DockPanel.SetDock(_topContextTitle, Dock.Left);
            header.Children.Add(_topContextTitle);

            var topCloseBtn = GlassControlStyles.CreateIconButton(
                Icons.Make("close", 13.5, _pal.TextSecondary),
                Brushes.Transparent, _pal.TextSecondary, null, new Thickness(7, 6, 7, 6), 8);
            topCloseBtn.ToolTip = "关闭 (Esc)";
            topCloseBtn.Margin = new Thickness(0, 0, -6, 0);
            topCloseBtn.Click += delegate { CloseWithAnim(); };
            DockPanel.SetDock(topCloseBtn, Dock.Right);
            header.Children.Add(topCloseBtn);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var bodyScroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var body = new StackPanel();

            // Inline status banner (shown across flows when needed)
            BuildLoggedOutView(body);
            BuildWeChatQrView(body);
            BuildLoggedInView(body);

            _statusBanner = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 12, 0, 0),
                Visibility = Visibility.Collapsed
            };
            var statusRow = new Grid();
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _statusIconHost = new ContentControl
            {
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1.5, 7, 0)
            };
            Grid.SetColumn(_statusIconHost, 0);
            statusRow.Children.Add(_statusIconHost);
            _statusText = new TextBlock
            {
                FontSize = 12,
                Foreground = _pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_statusText, 1);
            statusRow.Children.Add(_statusText);
            _statusBanner.Child = statusRow;
            body.Children.Add(_statusBanner);

            bodyScroller.Content = body;
            root.Children.Add(bodyScroller);
            _outerCard.Child = root;
            hostGrid.Children.Add(_shadowBackdrop);
            hostGrid.Children.Add(_outerCard);
            Content = hostGrid;

            SizeChanged += delegate
            {
                if (IsLoaded && !_userDragged && !double.IsNaN(_anchorBottomDip))
                {
                    double h = ActualHeight > 0 ? ActualHeight : 420.0;
                    Top = ClampVal(_anchorBottomDip - h, _waTopDip - 8.0, _waBottomDip - h + 8.0);
                }
            };

            Loaded += delegate
            {
                UpdateLayout();
                ComputeAndApplyBottomLeftPosition();
                SpringAnimationHelper.AnimateOpacity(_shadowBackdrop, 0.0, 1.0, 180);
                SpringAnimationHelper.AnimateCornerPopIn(_outerCard, new Point(0.08, 1.0), 195);
            };
        }

        private void BuildLoggedOutView(StackPanel body)
        {
            _loggedOutPanel = new StackPanel();

            // Centered Brand Hero
            var hero = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 18)
            };
            var logoBadge = new Border
            {
                Width = 48,
                Height = 48,
                CornerRadius = new CornerRadius(14),
                Background = ThemeService.BrushFromHexAlpha(_pal.AccentBgHex, _pal.IsDark ? (byte)42 : (byte)24),
                BorderBrush = ThemeService.BrushFromHexAlpha(_pal.AccentBgHex, 76),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12),
                Child = Icons.Make("logo", 24, _pal.AccentBg, 1.9)
            };
            hero.Children.Add(logoBadge);

            hero.Children.Add(new TextBlock
            {
                Text = "登录 DesktopMemo",
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = _pal.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            });

            hero.Children.Add(new TextBlock
            {
                Text = "开启跨设备端到端加密同步，实时漫游待办与课表",
                FontSize = 12.5,
                Foreground = _pal.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            });
            _loggedOutPanel.Children.Add(hero);

            // Segmented Pill Tab Switcher (shown only when WeChat enabled)
            _tabSwitchTrack = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = _pal.SurfaceBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 0, 14),
                Visibility = Visibility.Collapsed
            };
            var segGrid = new UniformGrid { Columns = 2 };
            _tabEmailBtn = GlassControlStyles.CreateGlassButton(
                "邮箱密码", _pal.CardBg, _pal.TextPrimary, _pal.Border, 12.5, new Thickness(8, 6, 8, 6), 8);
            _tabEmailBtn.FontWeight = FontWeights.SemiBold;
            _tabEmailBtn.Click += delegate { SwitchLoggedOutTab(false); };

            _tabWeChatBtn = GlassControlStyles.CreateGlassButton(
                "微信扫码", Brushes.Transparent, _pal.TextSecondary, null, 12.5, new Thickness(8, 6, 8, 6), 8);
            _tabWeChatBtn.Click += delegate { SwitchLoggedOutTab(true); };

            segGrid.Children.Add(_tabEmailBtn);
            segGrid.Children.Add(_tabWeChatBtn);
            _tabSwitchTrack.Child = segGrid;
            _loggedOutPanel.Children.Add(_tabSwitchTrack);

            // Email form panel
            _emailLoginPanel = new StackPanel();

            _emailLoginPanel.Children.Add(CreateFieldLabel("账号邮箱"));
            var emailField = CreateUnifiedTextField("user", "name@example.com", _controller.Config.CloudUserEmail ?? "", 40, out _emailBox);
            emailField.Margin = new Thickness(0, 0, 0, 12);
            _emailBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    if (_isPasswordVisible) _passwordRevealBox.Focus();
                    else _passwordBox.Focus();
                }
            };
            _emailLoginPanel.Children.Add(emailField);

            _emailLoginPanel.Children.Add(CreateFieldLabel("登录密码"));
            var pwdField = CreateUnifiedPasswordField("输入登录密码", 40);
            pwdField.Margin = new Thickness(0, 0, 0, 16);
            _emailLoginPanel.Children.Add(pwdField);

            _loginBtn = GlassControlStyles.CreateGlassButton(
                "登录并同步", _pal.AccentBg, _pal.AccentFg, null, 14, new Thickness(16, 8, 16, 8), 10);
            _loginBtn.Height = 42;
            _loginBtn.FontWeight = FontWeights.Bold;
            _loginBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            _loginBtn.Click += delegate { PerformLogin(); };
            _emailLoginPanel.Children.Add(_loginBtn);

            // Clean divider + footer links
            _emailLoginPanel.Children.Add(new Border
            {
                Height = 1,
                Background = _pal.Border,
                Margin = new Thickness(0, 18, 0, 12)
            });

            var footerDock = new DockPanel { LastChildFill = false };
            var regRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            regRow.Children.Add(new TextBlock
            {
                Text = "还没有账号？",
                FontSize = 12,
                Foreground = _pal.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            });
            var regContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            regContent.Children.Add(new TextBlock
            {
                Text = "前往官网注册",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.AccentBg,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 3, 0)
            });
            regContent.Children.Add(Icons.Make("external", 11.5, _pal.AccentBg));
            var regBtn = GlassControlStyles.CreateIconButton(
                regContent, Brushes.Transparent, _pal.AccentBg, null, new Thickness(4, 2, 4, 2), 6);
            regBtn.Click += delegate
            {
                string u = _controller.EffectiveCloudServerUrl;
                if (string.IsNullOrEmpty(u))
                {
                    SetStatus("未配置内置云端服务器地址。");
                    return;
                }
                try { Process.Start(new ProcessStartInfo(u + "/?auth=register") { UseShellExecute = true }); } catch { }
            };
            regRow.Children.Add(regBtn);
            DockPanel.SetDock(regRow, Dock.Left);
            footerDock.Children.Add(regRow);

            var trustChip = Icons.MakeIconText("lock", "AES-256 加密 · gyer.top", _pal.TextSecondary, 11.5, 11, 4);
            trustChip.Opacity = 0.85;
            trustChip.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(trustChip, Dock.Right);
            footerDock.Children.Add(trustChip);

            _emailLoginPanel.Children.Add(footerDock);
            _loggedOutPanel.Children.Add(_emailLoginPanel);
            body.Children.Add(_loggedOutPanel);
        }

        private void BuildWeChatQrView(StackPanel body)
        {
            _wechatQrPanel = new StackPanel { Visibility = Visibility.Collapsed };
            var qrCard = new Border
            {
                Background = _pal.SurfaceBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 18, 16, 16)
            };
            var qrInner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };

            var qrWhiteFrame = new Border
            {
                Width = 194,
                Height = 194,
                Background = Brushes.White,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var qrBoxGrid = new Grid();
            _wxQrImage = new Image
            {
                Width = 176,
                Height = 176,
                Stretch = Stretch.Uniform,
                Visibility = Visibility.Collapsed
            };
            _wxQrPlaceholder = new TextBlock
            {
                Text = "正在加载小程序码...",
                FontSize = 12,
                Foreground = ThemeService.BrushFromHex("#6B665E"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            qrBoxGrid.Children.Add(_wxQrImage);
            qrBoxGrid.Children.Add(_wxQrPlaceholder);
            qrWhiteFrame.Child = qrBoxGrid;
            qrInner.Children.Add(qrWhiteFrame);

            _wxQrStatusText = new TextBlock
            {
                Text = "请使用微信扫描上方小程序码",
                FontSize = 12.5,
                Foreground = _pal.TextSecondary,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 12)
            };
            qrInner.Children.Add(_wxQrStatusText);

            var qrActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var refreshQrBtn = GlassControlStyles.CreateIconButton(
                Icons.MakeIconText("refresh", "刷新二维码", _pal.TextPrimary, 13, 12, 5),
                _pal.CardBg, _pal.TextPrimary, _pal.Border, new Thickness(12, 6, 12, 6), 8);
            refreshQrBtn.Click += delegate { StartWeChatQrAsync(_wxPurpose); };
            qrActions.Children.Add(refreshQrBtn);

            _wxBackToAccountBtn = GlassControlStyles.CreateGlassButton(
                "返回账号", _pal.CardBg, _pal.TextSecondary, _pal.Border, 12, new Thickness(12, 6, 12, 6), 8);
            _wxBackToAccountBtn.Margin = new Thickness(8, 0, 0, 0);
            _wxBackToAccountBtn.Visibility = Visibility.Collapsed;
            _wxBackToAccountBtn.Click += delegate
            {
                StopWeChatPoll();
                _isBindFlowFromLoggedIn = false;
                RefreshState();
            };
            qrActions.Children.Add(_wxBackToAccountBtn);
            qrInner.Children.Add(qrActions);
            qrCard.Child = qrInner;
            _wechatQrPanel.Children.Add(qrCard);

            // First-time WeChat bind panel
            _wxNeedsBindPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
            _wxNeedsBindPanel.Children.Add(new TextBlock
            {
                Text = "首次微信扫码成功：请绑定已有邮箱账号，或直接用微信新建账号",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });
            var bindEmailField = CreateUnifiedTextField("user", "已有账号邮箱", "", 38, out _wxBindEmailBox);
            bindEmailField.Margin = new Thickness(0, 0, 0, 8);
            _wxNeedsBindPanel.Children.Add(bindEmailField);

            var bindPwdField = CreateSimplePasswordField("已有账号登录密码", 38, out _wxBindPasswordBox);
            bindPwdField.Margin = new Thickness(0, 0, 0, 10);
            _wxNeedsBindPanel.Children.Add(bindPwdField);

            var bindBtnGrid = new UniformGrid { Columns = 2 };
            var confirmBindBtn = GlassControlStyles.CreateGlassButton(
                "确认绑定并登录", _pal.AccentBg, _pal.AccentFg, null, 12.5, new Thickness(10, 7, 10, 7), 9);
            confirmBindBtn.FontWeight = FontWeights.SemiBold;
            confirmBindBtn.Margin = new Thickness(0, 0, 4, 0);
            confirmBindBtn.Click += delegate { CompleteWeChatBindAsync("existing"); };

            var quickCreateBtn = GlassControlStyles.CreateGlassButton(
                "微信直接新建账号", _pal.SurfaceBg, _pal.TextPrimary, _pal.Border, 12.5, new Thickness(10, 7, 10, 7), 9);
            quickCreateBtn.Margin = new Thickness(4, 0, 0, 0);
            quickCreateBtn.Click += delegate { CompleteWeChatBindAsync("create"); };

            bindBtnGrid.Children.Add(confirmBindBtn);
            bindBtnGrid.Children.Add(quickCreateBtn);
            _wxNeedsBindPanel.Children.Add(bindBtnGrid);
            _wechatQrPanel.Children.Add(_wxNeedsBindPanel);

            body.Children.Add(_wechatQrPanel);
        }

        private void BuildLoggedInView(StackPanel body)
        {
            _loggedInPanel = new StackPanel { Visibility = Visibility.Collapsed };

            // Profile Hero Card
            var profileCard = new Border
            {
                Background = _pal.SurfaceBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16),
                Margin = new Thickness(0, 4, 0, 12)
            };
            var profileGrid = new Grid();
            profileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            profileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            profileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var avatarHost = new Grid { Width = 46, Height = 46, VerticalAlignment = VerticalAlignment.Center };
            var avatarCircle = new Border
            {
                Width = 46,
                Height = 46,
                CornerRadius = new CornerRadius(23),
                Background = _pal.AccentBg
            };
            _avatarInitialText = new TextBlock
            {
                Text = "U",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = _pal.AccentFg,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            avatarCircle.Child = _avatarInitialText;
            avatarHost.Children.Add(avatarCircle);

            var statusDot = new Ellipse
            {
                Width = 11,
                Height = 11,
                Fill = ThemeService.BrushFromHex("#10B981"),
                Stroke = _pal.SurfaceBg,
                StrokeThickness = 2,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -1, -1)
            };
            avatarHost.Children.Add(statusDot);
            Grid.SetColumn(avatarHost, 0);
            profileGrid.Children.Add(avatarHost);

            var profileMeta = new StackPanel
            {
                Margin = new Thickness(12, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _profileNickText = new TextBlock
            {
                FontSize = 15.5,
                FontWeight = FontWeights.Bold,
                Foreground = _pal.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _profileEmailText = new TextBlock
            {
                FontSize = 12,
                Foreground = _pal.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 3)
            };
            _profileSyncText = new TextBlock
            {
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeService.BrushFromHex("#10B981"),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            profileMeta.Children.Add(_profileNickText);
            profileMeta.Children.Add(_profileEmailText);
            profileMeta.Children.Add(_profileSyncText);
            Grid.SetColumn(profileMeta, 1);
            profileGrid.Children.Add(profileMeta);

            var syncNowBtn = GlassControlStyles.CreateIconButton(
                Icons.MakeIconText("sync", "立即同步", _pal.AccentFg, 13.5, 12, 5),
                _pal.AccentBg, _pal.AccentFg, null, new Thickness(11, 7, 12, 7), 9);
            syncNowBtn.VerticalAlignment = VerticalAlignment.Center;
            syncNowBtn.Click += async delegate
            {
                SetStatus("正在同步云端数据...");
                string msg = await _controller.CloudSyncNowAsync(true);
                SetStatus(msg);
                RefreshState();
            };
            Grid.SetColumn(syncNowBtn, 2);
            profileGrid.Children.Add(syncNowBtn);

            profileCard.Child = profileGrid;
            _loggedInPanel.Children.Add(profileCard);

            // Structured Action Rows Card
            var actionsCard = new Border
            {
                Background = _pal.SurfaceBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Margin = new Thickness(0, 0, 0, 14)
            };
            var rowsStack = new StackPanel();

            // Row 1: AI & Timetable config sync
            var cfgBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var pullCfgBtn = GlassControlStyles.CreateGlassButton(
                "拉取", _pal.CardBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(11, 5, 11, 5), 7);
            pullCfgBtn.Margin = new Thickness(0, 0, 6, 0);
            pullCfgBtn.ToolTip = "从云端拉取 AI 与课表配置";
            pullCfgBtn.Click += async delegate
            {
                SetStatus("正在拉取云端配置...");
                string msg = await _controller.CloudPullConfigAsync();
                SetStatus(msg);
                RefreshState();
            };
            var pushCfgBtn = GlassControlStyles.CreateGlassButton(
                "上传", _pal.CardBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(11, 5, 11, 5), 7);
            pushCfgBtn.ToolTip = "将本地 AI 与课表配置加密上传到云端";
            pushCfgBtn.Click += async delegate
            {
                SetStatus("正在加密上传配置...");
                string msg = await _controller.CloudPushConfigAsync();
                SetStatus(msg);
            };
            cfgBtns.Children.Add(pullCfgBtn);
            cfgBtns.Children.Add(pushCfgBtn);
            rowsStack.Children.Add(CreateActionRow("cloud", "AI 与课表配置", "在多台设备间加密同步模型与课表设置", cfgBtns, out _profileSyncTextPlaceholderDummy));

            // Row 2: WeChat binding
            _wxActionRowDivider = new Border { Height = 1, Background = _pal.Border, Margin = new Thickness(14, 0, 14, 0), Visibility = Visibility.Collapsed };
            rowsStack.Children.Add(_wxActionRowDivider);

            var wxBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _bindWeChatBtn = GlassControlStyles.CreateGlassButton(
                "扫码绑定", _pal.CardBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(10, 5, 10, 5), 7);
            _bindWeChatBtn.Click += delegate
            {
                _isBindFlowFromLoggedIn = true;
                _loggedInPanel.Visibility = Visibility.Collapsed;
                _wechatQrPanel.Visibility = Visibility.Visible;
                _wxBackToAccountBtn.Visibility = Visibility.Visible;
                StartWeChatQrAsync("bind");
            };
            _unbindWeChatBtn = GlassControlStyles.CreateGlassButton(
                "解绑", _pal.CardBg, _pal.TextSecondary, _pal.Border, 12, new Thickness(10, 5, 10, 5), 7);
            _unbindWeChatBtn.Margin = new Thickness(6, 0, 0, 0);
            _unbindWeChatBtn.Visibility = Visibility.Collapsed;
            _unbindWeChatBtn.Click += async delegate
            {
                SetStatus("正在解除微信绑定...");
                string msg = await _controller.CloudUnbindWeChatAsync();
                SetStatus(msg);
                RefreshState();
            };
            wxBtns.Children.Add(_bindWeChatBtn);
            wxBtns.Children.Add(_unbindWeChatBtn);
            _wxActionRow = CreateActionRow("globe", "微信快捷登录", "绑定后支持微信扫码免密登录", wxBtns, out _wxRowSubtitleText);
            _wxActionRow.Visibility = Visibility.Collapsed;
            rowsStack.Children.Add(_wxActionRow);

            // Row 3: Version & updates
            rowsStack.Children.Add(new Border { Height = 1, Background = _pal.Border, Margin = new Thickness(14, 0, 14, 0) });
            var checkUpdBtn = GlassControlStyles.CreateGlassButton(
                "检查更新", _pal.CardBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(10, 5, 10, 5), 7);
            checkUpdBtn.Click += async delegate
            {
                _suppressDeactivateClose = true;
                try
                {
                    SetStatus("正在检查服务端版本...");
                    string msg = await _controller.CheckForUpdatesAndPromptAsync(true);
                    SetStatus(msg);
                }
                finally
                {
                    _suppressDeactivateClose = false;
                }
            };
            TextBlock updSubDummy;
            rowsStack.Children.Add(CreateActionRow("download", "桌面端版本", "DesktopMemo " + AppMeta.VersionTag + " · gyer.top", checkUpdBtn, out updSubDummy));

            actionsCard.Child = rowsStack;
            _loggedInPanel.Children.Add(actionsCard);

            // Full-width subtle danger-ghost logout button
            var logoutBg = _pal.IsDark ? ThemeService.BrushFromHexAlpha("#EF4444", 30) : ThemeService.BrushFromHex("#FEF2F2");
            var logoutFg = _pal.IsDark ? ThemeService.BrushFromHex("#FCA5A5") : ThemeService.BrushFromHex("#B91C1C");
            var logoutBd = _pal.IsDark ? ThemeService.BrushFromHexAlpha("#EF4444", 72) : ThemeService.BrushFromHex("#FECACA");
            var logoutBtn = GlassControlStyles.CreateGlassButton(
                "退出登录（本地数据保留）", logoutBg, logoutFg, logoutBd, 12.5, new Thickness(12, 8, 12, 8), 10);
            logoutBtn.Height = 38;
            logoutBtn.FontWeight = FontWeights.SemiBold;
            logoutBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            logoutBtn.Click += delegate
            {
                StopWeChatPoll();
                _controller.CloudLogout();
                SetStatus("已退出云端登录，当前数据仍安全保留在本机。");
                RefreshState();
            };
            _loggedInPanel.Children.Add(logoutBtn);

            body.Children.Add(_loggedInPanel);
        }

        private TextBlock _profileSyncTextPlaceholderDummy;

        private FrameworkElement CreateActionRow(string iconKey, string title, string subtitle, UIElement rightControls, out TextBlock subtitleOut)
        {
            var row = new Grid { Margin = new Thickness(14, 12, 14, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icBox = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(8),
                Background = _pal.CardBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Icons.Make(iconKey, 15, _pal.TextSecondary)
            };
            Grid.SetColumn(icBox, 0);
            row.Children.Add(icBox);

            var textStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            textStack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextPrimary
            });
            subtitleOut = new TextBlock
            {
                Text = subtitle,
                FontSize = 11.5,
                Foreground = _pal.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1.5, 0, 0)
            };
            textStack.Children.Add(subtitleOut);
            Grid.SetColumn(textStack, 1);
            row.Children.Add(textStack);

            Grid.SetColumn(rightControls, 2);
            row.Children.Add(rightControls);
            return row;
        }

        private TextBlock CreateFieldLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextPrimary,
                Margin = new Thickness(2, 0, 0, 5)
            };
        }

        private Border CreateUnifiedTextField(string iconKey, string placeholder, string initialValue, double height, out TextBox textBoxOut)
        {
            var border = new Border
            {
                Height = height,
                CornerRadius = new CornerRadius(10),
                Background = _pal.InputBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 0, 11, 0)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var ic = Icons.Make(iconKey, 15, _pal.TextSecondary);
            ic.Margin = new Thickness(0, 0, 9, 0);
            ic.Opacity = 0.85;
            Grid.SetColumn(ic, 0);
            grid.Children.Add(ic);

            var inputHost = new Grid();
            var ph = new TextBlock
            {
                Text = placeholder,
                FontSize = 13,
                Foreground = _pal.TextSecondary,
                Opacity = 0.6,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Visibility = string.IsNullOrEmpty(initialValue) ? Visibility.Visible : Visibility.Collapsed
            };
            var tb = new TextBox
            {
                Text = initialValue ?? "",
                FontSize = 13,
                Foreground = _pal.TextPrimary,
                CaretBrush = _pal.AccentBg,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            tb.TextChanged += delegate
            {
                ph.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            tb.GotKeyboardFocus += delegate { border.BorderBrush = _pal.AccentBg; };
            tb.LostKeyboardFocus += delegate { border.BorderBrush = _pal.Border; };

            inputHost.Children.Add(ph);
            inputHost.Children.Add(tb);
            Grid.SetColumn(inputHost, 1);
            grid.Children.Add(inputHost);

            border.Child = grid;
            textBoxOut = tb;
            return border;
        }

        private Border CreateSimplePasswordField(string placeholder, double height, out PasswordBox pwdOut)
        {
            var border = new Border
            {
                Height = height,
                CornerRadius = new CornerRadius(10),
                Background = _pal.InputBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 0, 11, 0)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var ic = Icons.Make("lock", 15, _pal.TextSecondary);
            ic.Margin = new Thickness(0, 0, 9, 0);
            ic.Opacity = 0.85;
            Grid.SetColumn(ic, 0);
            grid.Children.Add(ic);

            var inputHost = new Grid();
            var ph = new TextBlock
            {
                Text = placeholder,
                FontSize = 13,
                Foreground = _pal.TextSecondary,
                Opacity = 0.6,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            var pb = new PasswordBox
            {
                FontSize = 13,
                Foreground = _pal.TextPrimary,
                CaretBrush = _pal.AccentBg,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            pb.PasswordChanged += delegate
            {
                ph.Visibility = string.IsNullOrEmpty(pb.Password) ? Visibility.Visible : Visibility.Collapsed;
            };
            pb.GotKeyboardFocus += delegate { border.BorderBrush = _pal.AccentBg; };
            pb.LostKeyboardFocus += delegate { border.BorderBrush = _pal.Border; };

            inputHost.Children.Add(ph);
            inputHost.Children.Add(pb);
            Grid.SetColumn(inputHost, 1);
            grid.Children.Add(inputHost);

            border.Child = grid;
            pwdOut = pb;
            return border;
        }

        private Border CreateUnifiedPasswordField(string placeholder, double height)
        {
            var border = new Border
            {
                Height = height,
                CornerRadius = new CornerRadius(10),
                Background = _pal.InputBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 0, 5, 0)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var ic = Icons.Make("lock", 15, _pal.TextSecondary);
            ic.Margin = new Thickness(0, 0, 9, 0);
            ic.Opacity = 0.85;
            Grid.SetColumn(ic, 0);
            grid.Children.Add(ic);

            var inputHost = new Grid();
            _passwordPlaceholder = new TextBlock
            {
                Text = placeholder,
                FontSize = 13,
                Foreground = _pal.TextSecondary,
                Opacity = 0.6,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _passwordBox = new PasswordBox
            {
                FontSize = 13,
                Foreground = _pal.TextPrimary,
                CaretBrush = _pal.AccentBg,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _passwordRevealBox = new TextBox
            {
                FontSize = 13,
                Foreground = _pal.TextPrimary,
                CaretBrush = _pal.AccentBg,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };

            _passwordBox.PasswordChanged += delegate
            {
                UpdatePasswordPlaceholder();
                if (_syncingPasswordText) return;
                _syncingPasswordText = true;
                _passwordRevealBox.Text = _passwordBox.Password;
                _syncingPasswordText = false;
            };
            _passwordRevealBox.TextChanged += delegate
            {
                UpdatePasswordPlaceholder();
                if (_syncingPasswordText) return;
                _syncingPasswordText = true;
                _passwordBox.Password = _passwordRevealBox.Text;
                _syncingPasswordText = false;
            };

            _passwordBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) PerformLogin();
            };
            _passwordRevealBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) PerformLogin();
            };

            _passwordBox.GotKeyboardFocus += delegate { border.BorderBrush = _pal.AccentBg; };
            _passwordBox.LostKeyboardFocus += delegate { border.BorderBrush = _pal.Border; };
            _passwordRevealBox.GotKeyboardFocus += delegate { border.BorderBrush = _pal.AccentBg; };
            _passwordRevealBox.LostKeyboardFocus += delegate { border.BorderBrush = _pal.Border; };

            inputHost.Children.Add(_passwordPlaceholder);
            inputHost.Children.Add(_passwordBox);
            inputHost.Children.Add(_passwordRevealBox);
            Grid.SetColumn(inputHost, 1);
            grid.Children.Add(inputHost);

            _passwordEyeBtn = GlassControlStyles.CreateIconButton(
                Icons.Make("eye", 15, _pal.TextSecondary),
                Brushes.Transparent, _pal.TextSecondary, null, new Thickness(6, 5, 6, 5), 7);
            _passwordEyeBtn.ToolTip = "显示 / 隐藏密码";
            _passwordEyeBtn.VerticalAlignment = VerticalAlignment.Center;
            _passwordEyeBtn.Click += delegate { TogglePasswordVisibility(); };
            Grid.SetColumn(_passwordEyeBtn, 2);
            grid.Children.Add(_passwordEyeBtn);

            border.Child = grid;
            return border;
        }

        private void UpdatePasswordPlaceholder()
        {
            if (_passwordPlaceholder == null) return;
            string val = _isPasswordVisible ? _passwordRevealBox.Text : _passwordBox.Password;
            _passwordPlaceholder.Visibility = string.IsNullOrEmpty(val) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TogglePasswordVisibility()
        {
            _isPasswordVisible = !_isPasswordVisible;
            _syncingPasswordText = true;
            if (_isPasswordVisible)
            {
                _passwordRevealBox.Text = _passwordBox.Password;
                _passwordBox.Visibility = Visibility.Collapsed;
                _passwordRevealBox.Visibility = Visibility.Visible;
                _passwordRevealBox.CaretIndex = _passwordRevealBox.Text.Length;
                _passwordEyeBtn.Content = Icons.Make("eye_off", 15, _pal.TextSecondary);
                _passwordRevealBox.Focus();
            }
            else
            {
                _passwordBox.Password = _passwordRevealBox.Text;
                _passwordRevealBox.Visibility = Visibility.Collapsed;
                _passwordBox.Visibility = Visibility.Visible;
                _passwordEyeBtn.Content = Icons.Make("eye", 15, _pal.TextSecondary);
                _passwordBox.Focus();
            }
            _syncingPasswordText = false;
            UpdatePasswordPlaceholder();
        }

        private void SwitchLoggedOutTab(bool toWeChat)
        {
            if (toWeChat)
            {
                _tabEmailBtn.Background = Brushes.Transparent;
                _tabEmailBtn.Foreground = _pal.TextSecondary;
                _tabEmailBtn.BorderBrush = null;
                _tabEmailBtn.BorderThickness = new Thickness(0);
                _tabEmailBtn.FontWeight = FontWeights.Normal;

                _tabWeChatBtn.Background = _pal.CardBg;
                _tabWeChatBtn.Foreground = _pal.TextPrimary;
                _tabWeChatBtn.BorderBrush = _pal.Border;
                _tabWeChatBtn.BorderThickness = new Thickness(1);
                _tabWeChatBtn.FontWeight = FontWeights.SemiBold;

                _emailLoginPanel.Visibility = Visibility.Collapsed;
                _wechatQrPanel.Visibility = Visibility.Visible;
                _wxBackToAccountBtn.Visibility = Visibility.Collapsed;
                StartWeChatQrAsync("login");
            }
            else
            {
                StopWeChatPoll();
                _tabEmailBtn.Background = _pal.CardBg;
                _tabEmailBtn.Foreground = _pal.TextPrimary;
                _tabEmailBtn.BorderBrush = _pal.Border;
                _tabEmailBtn.BorderThickness = new Thickness(1);
                _tabEmailBtn.FontWeight = FontWeights.SemiBold;

                _tabWeChatBtn.Background = Brushes.Transparent;
                _tabWeChatBtn.Foreground = _pal.TextSecondary;
                _tabWeChatBtn.BorderBrush = null;
                _tabWeChatBtn.BorderThickness = new Thickness(0);
                _tabWeChatBtn.FontWeight = FontWeights.Normal;

                _wechatQrPanel.Visibility = Visibility.Collapsed;
                _emailLoginPanel.Visibility = Visibility.Visible;
            }
        }

        private async void StartWeChatQrAsync(string purpose)
        {
            StopWeChatPoll();
            _wxPurpose = purpose == "bind" ? "bind" : "login";
            _wxTicket = "";
            _wxNeedsBindPanel.Visibility = Visibility.Collapsed;
            _wxQrImage.Visibility = Visibility.Collapsed;
            _wxQrPlaceholder.Text = "正在加载小程序码...";
            _wxQrPlaceholder.Visibility = Visibility.Visible;
            _wxQrStatusText.Text = _wxPurpose == "bind" ? "正在生成微信绑定二维码..." : "正在加载微信小程序登录码...";

            WeChatQrCreateResult res = await CloudSyncService.CreateWeChatQrAsync(
                _controller.EffectiveCloudServerUrl,
                _wxPurpose,
                _controller.Config.CloudAuthToken);

            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { ApplyWeChatQrCreateResult(res); })); } catch { }
                return;
            }
            ApplyWeChatQrCreateResult(res);
        }

        private void ApplyWeChatQrCreateResult(WeChatQrCreateResult res)
        {
            if (Dispatcher.HasShutdownStarted) return;
            if (!res.Success)
            {
                _wxQrPlaceholder.Text = res.ErrorCode == "WECHAT_NOT_CONFIGURED" ? "后台尚未启用" : "加载失败";
                _wxQrStatusText.Text = res.ErrorMessage ?? "获取小程序码失败";
                return;
            }

            _wxTicket = res.Ticket ?? "";
            if (res.QrPngBytes != null && res.QrPngBytes.Length > 0)
            {
                try
                {
                    var bmp = new BitmapImage();
                    using (var ms = new MemoryStream(res.QrPngBytes))
                    {
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                    }
                    _wxQrImage.Source = bmp;
                    _wxQrImage.Visibility = Visibility.Visible;
                    _wxQrPlaceholder.Visibility = Visibility.Collapsed;
                }
                catch
                {
                    _wxQrPlaceholder.Text = "图片解码失败";
                }
            }

            _wxQrStatusText.Text = _wxPurpose == "bind"
                ? "请用手机微信扫描小程序码，确认绑定到当前账号"
                : "请用手机微信扫描上方小程序码登录";

            _wxPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _wxPollTimer.Tick += async delegate { await PollWeChatOnceAsync(); };
            _wxPollTimer.Start();
        }

        private void StopWeChatPoll()
        {
            if (_wxPollTimer != null)
            {
                _wxPollTimer.Stop();
                _wxPollTimer = null;
            }
        }

        private async System.Threading.Tasks.Task PollWeChatOnceAsync()
        {
            if (string.IsNullOrWhiteSpace(_wxTicket)) return;
            WeChatQrPollResult poll = await CloudSyncService.PollWeChatQrAsync(_controller.EffectiveCloudServerUrl, _wxTicket);
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { ApplyWeChatPollResult(poll); })); } catch { }
                return;
            }
            ApplyWeChatPollResult(poll);
        }

        private async void ApplyWeChatPollResult(WeChatQrPollResult poll)
        {
            if (Dispatcher.HasShutdownStarted || !poll.Success) return;

            if (poll.Status == "scanned")
            {
                _wxQrStatusText.Text = "已扫码，请在手机微信上点击确认";
                return;
            }
            if (poll.Status == "needs_bind")
            {
                StopWeChatPoll();
                _wxQrStatusText.Text = string.IsNullOrWhiteSpace(poll.WxNickname)
                    ? "扫码成功，请选择绑定或新建账号"
                    : ("已识别微信「" + poll.WxNickname + "」，请选择绑定或新建账号");
                _wxNeedsBindPanel.Visibility = Visibility.Visible;
                return;
            }
            if (poll.Status == "confirmed")
            {
                StopWeChatPoll();
                _isBindFlowFromLoggedIn = false;
                if (_wxPurpose == "bind")
                {
                    _controller.Config.CloudWeChatBound = poll.WeChatBound;
                    _controller.Config.CloudWeChatNickname = poll.WeChatNickname ?? "";
                    _controller.Storage.SaveConfig(_controller.Config);
                    SetStatus("微信绑定成功");
                    RefreshState();
                }
                else
                {
                    SetStatus("微信确认成功，正在同步云端数据…");
                    string msg = await _controller.CloudCompleteTokenLoginAsync(
                        _controller.EffectiveCloudServerUrl,
                        poll.Token,
                        poll.Email,
                        poll.Nickname,
                        poll.WeChatBound,
                        poll.WeChatNickname);
                    if (!Dispatcher.HasShutdownStarted)
                    {
                        SetStatus(msg);
                        RefreshState();
                    }
                }
                return;
            }
            if (poll.Status == "expired" || poll.Status == "consumed")
            {
                StopWeChatPoll();
                _wxQrStatusText.Text = "二维码已过期，请点击刷新重试";
            }
        }

        private async void CompleteWeChatBindAsync(string mode)
        {
            if (string.IsNullOrWhiteSpace(_wxTicket)) return;
            SetStatus(mode == "create" ? "正在通过微信创建云端账号..." : "正在验证账号密码并绑定微信...");
            WeChatQrPollResult res = await CloudSyncService.CompleteWeChatBindAsync(
                _controller.EffectiveCloudServerUrl,
                _wxTicket,
                mode,
                _wxBindEmailBox.Text,
                _wxBindPasswordBox.Password,
                "");
            if (Dispatcher.HasShutdownStarted) return;
            if (!res.Success)
            {
                SetStatus(res.ErrorMessage ?? "绑定失败");
                return;
            }
            string msg = await _controller.CloudCompleteTokenLoginAsync(
                _controller.EffectiveCloudServerUrl,
                res.Token,
                res.Email,
                res.Nickname,
                res.WeChatBound,
                res.WeChatNickname);
            if (Dispatcher.HasShutdownStarted) return;
            SetStatus(msg);
            RefreshState();
        }

        private async void CheckWeChatAvailabilityAsync()
        {
            bool enabled = await CloudSyncService.FetchWeChatLoginEnabledAsync(_controller.EffectiveCloudServerUrl);
            _wxServerEnabled = enabled;
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(UpdateWeChatControlsVisibility)); } catch { }
                return;
            }
            UpdateWeChatControlsVisibility();
        }

        private void UpdateWeChatControlsVisibility()
        {
            if (Dispatcher.HasShutdownStarted) return;
            AppConfig cfg = _controller.Config;
            bool showWeChat = _wxServerEnabled || _forceWeChatTab || cfg.CloudWeChatBound;
            if (_tabSwitchTrack != null)
            {
                _tabSwitchTrack.Visibility = showWeChat ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_wxActionRowDivider != null)
            {
                _wxActionRowDivider.Visibility = showWeChat ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_wxActionRow != null)
            {
                _wxActionRow.Visibility = showWeChat ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private async void RefreshRemoteBindingAsync()
        {
            string msg = await _controller.CloudRefreshBindingStatusAsync();
            if (string.IsNullOrEmpty(msg)) return;
            if (!Dispatcher.CheckAccess())
            {
                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (!Dispatcher.HasShutdownStarted) RefreshState();
                    }));
                }
                catch { }
                return;
            }
            if (!Dispatcher.HasShutdownStarted) RefreshState();
        }

        private void SetStatus(string msg)
        {
            if (_statusBanner == null || _statusText == null || _statusIconHost == null) return;
            if (string.IsNullOrWhiteSpace(msg))
            {
                _statusBanner.Visibility = Visibility.Collapsed;
                return;
            }

            _statusText.Text = msg;
            bool isErr = msg.IndexOf("失败", StringComparison.Ordinal) >= 0
                || msg.IndexOf("错误", StringComparison.Ordinal) >= 0
                || msg.IndexOf("未配置", StringComparison.Ordinal) >= 0
                || msg.IndexOf("异常", StringComparison.Ordinal) >= 0;
            bool isOk = !isErr && (msg.IndexOf("成功", StringComparison.Ordinal) >= 0
                || msg.IndexOf("已同步", StringComparison.Ordinal) >= 0
                || msg.IndexOf("最新", StringComparison.Ordinal) >= 0
                || msg.IndexOf("完成", StringComparison.Ordinal) >= 0);

            if (isErr)
            {
                WpfBrush fg = _pal.IsDark ? ThemeService.BrushFromHex("#FCA5A5") : ThemeService.BrushFromHex("#B91C1C");
                _statusBanner.Background = _pal.IsDark ? ThemeService.BrushFromHexAlpha("#EF4444", 30) : ThemeService.BrushFromHex("#FEF2F2");
                _statusBanner.BorderBrush = _pal.IsDark ? ThemeService.BrushFromHexAlpha("#EF4444", 70) : ThemeService.BrushFromHex("#FECACA");
                _statusText.Foreground = fg;
                _statusIconHost.Content = Icons.Make("alert", 13.5, fg);
            }
            else if (isOk)
            {
                WpfBrush fg = _pal.IsDark ? ThemeService.BrushFromHex("#6EE7B7") : ThemeService.BrushFromHex("#047857");
                _statusBanner.Background = _pal.IsDark ? ThemeService.BrushFromHexAlpha("#10B981", 28) : ThemeService.BrushFromHex("#ECFDF5");
                _statusBanner.BorderBrush = _pal.IsDark ? ThemeService.BrushFromHexAlpha("#10B981", 68) : ThemeService.BrushFromHex("#A7F3D0");
                _statusText.Foreground = fg;
                _statusIconHost.Content = Icons.Make("check", 13.5, fg);
            }
            else
            {
                _statusBanner.Background = _pal.SurfaceBg;
                _statusBanner.BorderBrush = _pal.Border;
                _statusText.Foreground = _pal.TextSecondary;
                _statusIconHost.Content = Icons.Make("info", 13.5, _pal.TextSecondary);
            }

            _statusBanner.Visibility = Visibility.Visible;
        }

        private async void PerformLogin()
        {
            _loginBtn.IsEnabled = false;
            SetStatus("正在登录并同步云端配置...");
            try
            {
                string pwd = _isPasswordVisible ? _passwordRevealBox.Text : _passwordBox.Password;
                string msg = await _controller.CloudLoginAndSyncAsync(_controller.EffectiveCloudServerUrl, _emailBox.Text, pwd);
                if (Dispatcher.HasShutdownStarted) return;
                SetStatus(msg);
                if (!string.IsNullOrWhiteSpace(_controller.Config.CloudAuthToken))
                {
                    _syncingPasswordText = true;
                    _passwordBox.Password = "";
                    _passwordRevealBox.Text = "";
                    _syncingPasswordText = false;
                    UpdatePasswordPlaceholder();
                }
                RefreshState();
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted) _loginBtn.IsEnabled = true;
            }
        }

        private void RefreshState()
        {
            AppConfig cfg = _controller.Config;
            bool loggedIn = IsLoggedIn();
            if (_isBindFlowFromLoggedIn && loggedIn)
            {
                return;
            }

            if (_topContextTitle != null)
            {
                _topContextTitle.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
            }
            _loggedOutPanel.Visibility = loggedIn ? Visibility.Collapsed : Visibility.Visible;
            _loggedInPanel.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
            _wechatQrPanel.Visibility = Visibility.Collapsed;

            if (loggedIn)
            {
                string nick = string.IsNullOrWhiteSpace(cfg.CloudUserNickname) ? cfg.CloudUserEmail : cfg.CloudUserNickname;
                string initial = !string.IsNullOrWhiteSpace(nick) ? nick.Substring(0, 1).ToUpperInvariant() : "U";
                string last = string.IsNullOrWhiteSpace(cfg.CloudLastSyncIso) ? "尚未同步" : cfg.CloudLastSyncIso;

                _avatarInitialText.Text = initial;
                _profileNickText.Text = nick;
                _profileEmailText.Text = cfg.CloudUserEmail;
                _profileSyncText.Text = "已连接 · 上次同步 " + last;

                string wxSub = cfg.CloudWeChatBound
                    ? ("已绑定" + (string.IsNullOrWhiteSpace(cfg.CloudWeChatNickname) ? "" : "：" + cfg.CloudWeChatNickname))
                    : "绑定后支持微信扫码免密登录";
                if (_wxRowSubtitleText != null) _wxRowSubtitleText.Text = wxSub;

                bool isSyntheticWx = (cfg.CloudUserEmail ?? "").EndsWith("@wechat.desktopmemo.local", StringComparison.OrdinalIgnoreCase);
                _bindWeChatBtn.Content = cfg.CloudWeChatBound ? "换绑" : "扫码绑定";
                _unbindWeChatBtn.Visibility = (cfg.CloudWeChatBound && !isSyntheticWx) ? Visibility.Visible : Visibility.Collapsed;
                UpdateWeChatControlsVisibility();
            }
            else
            {
                SwitchLoggedOutTab(false);
            }

            if (_onStateChanged != null)
            {
                _onStateChanged();
            }
        }
    }
}
