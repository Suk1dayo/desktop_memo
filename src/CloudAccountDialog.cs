using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopMemo
{
    public class CloudAccountDialog : Window
    {
        private readonly TrayAndAppController _controller;
        private readonly Action _onStateChanged;
        private readonly ThemePalette _pal;

        private StackPanel _loggedOutPanel;
        private Button _tabEmailBtn;
        private Button _tabWeChatBtn;
        private StackPanel _tabSwitchRow;
        private bool _wxServerEnabled = false;
        private bool _forceWeChatTab = false;
        private StackPanel _emailLoginPanel;
        private TextBox _emailBox;
        private PasswordBox _passwordBox;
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
        private TextBlock _accountSummaryText;
        private Button _bindWeChatBtn;
        private Button _unbindWeChatBtn;
        private TextBlock _statusText;

        private Border _outerCard;
        private Border _shadowBackdrop;
        private bool _isClosingAnim = false;
        private DispatcherTimer _wxPollTimer;
        private string _wxTicket = "";
        private string _wxPurpose = "login";
        private bool _isBindFlowFromLoggedIn = false;

        public CloudAccountDialog(TrayAndAppController controller, Action onStateChanged, bool openWeChatTab = false)
        {
            _controller = controller;
            _onStateChanged = onStateChanged;
            _forceWeChatTab = openWeChatTab;

            AppConfig cfg = _controller.Config;
            _pal = ThemeService.GetPalette(cfg.PanelTheme, Math.Max(0.96, cfg.PanelOpacity));

            Title = "云端账号与同步";
            Width = 480;
            double workH = SystemParameters.WorkArea.Height > 0 ? SystemParameters.WorkArea.Height : 720;
            SizeToContent = SizeToContent.Height;
            MinHeight = 320;
            MaxHeight = Math.Min(640, Math.Max(420, workH - 60));
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;

            Foreground = _pal.TextPrimary;
            FontFamily = ThemeService.AppFontFamily;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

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

            bool loggedIn = !string.IsNullOrWhiteSpace(cfg.CloudAuthToken) && !string.IsNullOrWhiteSpace(cfg.CloudUserEmail);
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

        private void CloseWithAnim()
        {
            if (_isClosingAnim) return;
            StopWeChatPoll();
            if (IsVisible && _outerCard != null)
            {
                _isClosingAnim = true;
                if (_shadowBackdrop != null) SpringAnimationHelper.AnimateOpacity(_shadowBackdrop, 1.0, 0.0, 140);
                SpringAnimationHelper.AnimatePopOut(_outerCard, 150, delegate { try { Close(); } catch { } });
            }
            else
            {
                Close();
            }
        }

        private void BuildUi()
        {
            var hostGrid = new Grid { Margin = new Thickness(12) };

            var shadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 22,
                ShadowDepth = 4,
                Opacity = _pal.IsDark ? 0.42 : 0.16
            };
            shadow.Freeze();

            _shadowBackdrop = new Border
            {
                Background = _pal.CardBg,
                CornerRadius = new CornerRadius(16),
                CacheMode = new BitmapCache { EnableClearType = false },
                Effect = shadow,
                IsHitTestVisible = false
            };

            _outerCard = new Border
            {
                Background = _pal.CardBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(22, 18, 22, 18)
            };

            var root = new DockPanel();

            var header = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 14), Background = Brushes.Transparent };
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };
            var titleTb = new TextBlock
            {
                Text = "云端账号与跨端同步",
                FontSize = 17.5,
                FontWeight = FontWeights.Bold,
                Foreground = _pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(titleTb, Dock.Left);
            header.Children.Add(titleTb);

            var topCloseBtn = GlassControlStyles.CreateGlassButton(
                "×", Brushes.Transparent, _pal.TextSecondary, null, 16, new Thickness(8, 1, 8, 2), 7);
            topCloseBtn.ToolTip = "关闭";
            topCloseBtn.Click += delegate { CloseWithAnim(); };
            DockPanel.SetDock(topCloseBtn, Dock.Right);
            header.Children.Add(topCloseBtn);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var bottomRow = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            var checkUpdBtn = GlassControlStyles.CreateGlassButton(
                "检查软件更新", _pal.SurfaceBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(12, 6, 12, 6), 8);
            checkUpdBtn.Click += async delegate
            {
                SetStatus("正在检查服务端版本...");
                string msg = await _controller.CheckForUpdatesAndPromptAsync(true);
                SetStatus(msg);
            };
            DockPanel.SetDock(checkUpdBtn, Dock.Left);
            bottomRow.Children.Add(checkUpdBtn);

            var closeBtn = GlassControlStyles.CreateGlassButton(
                "关闭", _pal.SurfaceBg, _pal.TextSecondary, _pal.Border, 12, new Thickness(14, 6, 14, 6), 8);
            closeBtn.Click += delegate { CloseWithAnim(); };
            DockPanel.SetDock(closeBtn, Dock.Right);
            bottomRow.Children.Add(closeBtn);
            DockPanel.SetDock(bottomRow, Dock.Bottom);
            root.Children.Add(bottomRow);

            var bodyScroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var body = new StackPanel();

            // Logged-out panel with Email / WeChat QR tabs
            _loggedOutPanel = new StackPanel();

            _tabSwitchRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed };
            _tabEmailBtn = GlassControlStyles.CreateGlassButton(
                "邮箱密码登录", _pal.AccentBg, _pal.AccentFg, null, 12, new Thickness(12, 5, 12, 5), 8);
            _tabEmailBtn.Margin = new Thickness(0, 0, 8, 0);
            _tabEmailBtn.Click += delegate { SwitchLoggedOutTab(false); };

            _tabWeChatBtn = GlassControlStyles.CreateGlassButton(
                "微信扫码登录", _pal.SurfaceBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(12, 5, 12, 5), 8);
            _tabWeChatBtn.Click += delegate { SwitchLoggedOutTab(true); };

            _tabSwitchRow.Children.Add(_tabEmailBtn);
            _tabSwitchRow.Children.Add(_tabWeChatBtn);
            _loggedOutPanel.Children.Add(_tabSwitchRow);

            _emailLoginPanel = new StackPanel();
            _emailLoginPanel.Children.Add(new TextBlock
            {
                Text = "账号邮箱：",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextPrimary,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _emailBox = new TextBox
            {
                Text = _controller.Config.CloudUserEmail ?? "",
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Background = _pal.InputBg,
                Foreground = _pal.TextPrimary,
                BorderBrush = _pal.Border
            };
            _emailLoginPanel.Children.Add(_emailBox);

            _emailLoginPanel.Children.Add(new TextBlock
            {
                Text = "登录密码：",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextPrimary,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _passwordBox = new PasswordBox
            {
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 12),
                Background = _pal.InputBg,
                Foreground = _pal.TextPrimary,
                BorderBrush = _pal.Border
            };
            _passwordBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) PerformLogin();
            };
            _emailLoginPanel.Children.Add(_passwordBox);

            var loginBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            _loginBtn = GlassControlStyles.CreateGlassButton(
                "立即登录并同步", _pal.AccentBg, _pal.AccentFg, null, 13, new Thickness(16, 7, 16, 7), 8);
            _loginBtn.Margin = new Thickness(0, 0, 8, 0);
            _loginBtn.Click += delegate { PerformLogin(); };

            var regBtn = GlassControlStyles.CreateGlassButton(
                "前往官网注册账号", _pal.SurfaceBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(12, 7, 12, 7), 8);
            regBtn.Click += delegate
            {
                string u = _controller.EffectiveCloudServerUrl;
                if (string.IsNullOrEmpty(u))
                {
                    SetStatus("⚠ 未配置内置云端服务器地址。");
                    return;
                }
                try { Process.Start(new ProcessStartInfo(u + "/?auth=register") { UseShellExecute = true }); } catch { }
            };
            loginBtnRow.Children.Add(_loginBtn);
            loginBtnRow.Children.Add(regBtn);
            _emailLoginPanel.Children.Add(loginBtnRow);
            _loggedOutPanel.Children.Add(_emailLoginPanel);
            body.Children.Add(_loggedOutPanel);

            // WeChat QR panel (shared between login and bind flows)
            _wechatQrPanel = new StackPanel { Visibility = Visibility.Collapsed };
            var qrCard = new Border
            {
                Background = _pal.SurfaceBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 14, 14, 14),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var qrInner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var qrWhiteFrame = new Border
            {
                Width = 186,
                Height = 186,
                Background = Brushes.White,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var qrBoxGrid = new Grid();
            _wxQrImage = new Image
            {
                Width = 172,
                Height = 172,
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
                Margin = new Thickness(0, 10, 0, 8)
            };
            qrInner.Children.Add(_wxQrStatusText);

            var qrActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var refreshQrBtn = GlassControlStyles.CreateGlassButton(
                "↻ 刷新二维码", _pal.HoverBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(12, 5, 12, 5), 8);
            refreshQrBtn.Click += delegate { StartWeChatQrAsync(_wxPurpose); };
            qrActions.Children.Add(refreshQrBtn);

            _wxBackToAccountBtn = GlassControlStyles.CreateGlassButton(
                "返回账号信息", _pal.SurfaceBg, _pal.TextSecondary, _pal.Border, 12, new Thickness(12, 5, 12, 5), 8);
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

            _wxNeedsBindPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
            _wxNeedsBindPanel.Children.Add(new TextBlock
            {
                Text = "首次微信扫码成功：请绑定已有邮箱账号，或直接用微信新建账号：",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });
            _wxBindEmailBox = new TextBox
            {
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 0, 6),
                Background = _pal.InputBg,
                Foreground = _pal.TextPrimary,
                BorderBrush = _pal.Border,
                ToolTip = "已有账号邮箱"
            };
            _wxNeedsBindPanel.Children.Add(_wxBindEmailBox);
            _wxBindPasswordBox = new PasswordBox
            {
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 0, 8),
                Background = _pal.InputBg,
                Foreground = _pal.TextPrimary,
                BorderBrush = _pal.Border,
                ToolTip = "已有账号登录密码"
            };
            _wxNeedsBindPanel.Children.Add(_wxBindPasswordBox);

            var bindBtnRow = new StackPanel { Orientation = Orientation.Horizontal };
            var confirmBindBtn = GlassControlStyles.CreateGlassButton(
                "确认绑定并登录", _pal.AccentBg, _pal.AccentFg, null, 12, new Thickness(12, 6, 12, 6), 8);
            confirmBindBtn.Margin = new Thickness(0, 0, 8, 0);
            confirmBindBtn.Click += delegate { CompleteWeChatBindAsync("existing"); };

            var quickCreateBtn = GlassControlStyles.CreateGlassButton(
                "微信直接新建账号", _pal.SurfaceBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(12, 6, 12, 6), 8);
            quickCreateBtn.Click += delegate { CompleteWeChatBindAsync("create"); };
            bindBtnRow.Children.Add(confirmBindBtn);
            bindBtnRow.Children.Add(quickCreateBtn);
            _wxNeedsBindPanel.Children.Add(bindBtnRow);
            _wechatQrPanel.Children.Add(_wxNeedsBindPanel);

            body.Children.Add(_wechatQrPanel);

            // Logged-in panel
            _loggedInPanel = new StackPanel { Visibility = Visibility.Collapsed };
            var infoCard = new Border
            {
                Background = _pal.SurfaceBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 12)
            };
            _accountSummaryText = new TextBlock
            {
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextPrimary,
                TextWrapping = TextWrapping.Wrap
            };
            infoCard.Child = _accountSummaryText;
            _loggedInPanel.Children.Add(infoCard);

            var syncActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            var syncNowBtn = GlassControlStyles.CreateGlassButton(
                "立即双向同步", _pal.AccentBg, _pal.AccentFg, null, 12.5, new Thickness(13, 6, 13, 6), 8);
            syncNowBtn.Margin = new Thickness(0, 0, 8, 8);
            syncNowBtn.Click += async delegate
            {
                SetStatus("正在同步云端数据...");
                string msg = await _controller.CloudSyncNowAsync(true);
                SetStatus(msg);
                RefreshState();
            };

            var pullCfgBtn = GlassControlStyles.CreateGlassButton(
                "拉取云端 AI/MIS 配置", _pal.SurfaceBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(11, 6, 11, 6), 8);
            pullCfgBtn.Margin = new Thickness(0, 0, 8, 8);
            pullCfgBtn.Click += async delegate
            {
                SetStatus("正在拉取云端配置...");
                string msg = await _controller.CloudPullConfigAsync();
                SetStatus(msg);
                RefreshState();
            };

            var pushCfgBtn = GlassControlStyles.CreateGlassButton(
                "上传当前配置到云端", _pal.SurfaceBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(11, 6, 11, 6), 8);
            pushCfgBtn.Margin = new Thickness(0, 0, 8, 8);
            pushCfgBtn.Click += async delegate
            {
                SetStatus("正在加密上传配置...");
                string msg = await _controller.CloudPushConfigAsync();
                SetStatus(msg);
            };

            _bindWeChatBtn = GlassControlStyles.CreateGlassButton(
                "扫码绑定微信", _pal.SurfaceBg, _pal.TextPrimary, _pal.Border, 12, new Thickness(11, 6, 11, 6), 8);
            _bindWeChatBtn.Margin = new Thickness(0, 0, 8, 8);
            _bindWeChatBtn.Visibility = Visibility.Collapsed;
            _bindWeChatBtn.Click += delegate
            {
                _isBindFlowFromLoggedIn = true;
                _loggedInPanel.Visibility = Visibility.Collapsed;
                _wechatQrPanel.Visibility = Visibility.Visible;
                _wxBackToAccountBtn.Visibility = Visibility.Visible;
                StartWeChatQrAsync("bind");
            };

            _unbindWeChatBtn = GlassControlStyles.CreateGlassButton(
                "解绑微信", _pal.SurfaceBg, _pal.TextSecondary, _pal.Border, 12, new Thickness(11, 6, 11, 6), 8);
            _unbindWeChatBtn.Margin = new Thickness(0, 0, 8, 8);
            _unbindWeChatBtn.Visibility = Visibility.Collapsed;
            _unbindWeChatBtn.Click += async delegate
            {
                SetStatus("正在解除微信绑定...");
                string msg = await _controller.CloudUnbindWeChatAsync();
                SetStatus(msg);
                RefreshState();
            };

            var logoutBtn = GlassControlStyles.CreateGlassButton(
                "退出登录(保留本地)",
                ThemeService.BrushFromHex("#FEF2F2"),
                ThemeService.BrushFromHex("#B91C1C"),
                ThemeService.BrushFromHex("#FECACA"),
                12, new Thickness(11, 6, 11, 6), 8);
            logoutBtn.Margin = new Thickness(0, 0, 0, 8);
            logoutBtn.Click += delegate
            {
                StopWeChatPoll();
                _controller.CloudLogout();
                SetStatus("已退出云端登录，当前数据仍安全保留在本机。");
                RefreshState();
            };

            syncActions.Children.Add(syncNowBtn);
            syncActions.Children.Add(pullCfgBtn);
            syncActions.Children.Add(pushCfgBtn);
            syncActions.Children.Add(_bindWeChatBtn);
            syncActions.Children.Add(_unbindWeChatBtn);
            syncActions.Children.Add(logoutBtn);
            _loggedInPanel.Children.Add(syncActions);
            body.Children.Add(_loggedInPanel);

            _statusText = new TextBlock
            {
                FontSize = 12,
                Foreground = _pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed
            };
            body.Children.Add(_statusText);

            bodyScroller.Content = body;
            root.Children.Add(bodyScroller);
            _outerCard.Child = root;
            hostGrid.Children.Add(_shadowBackdrop);
            hostGrid.Children.Add(_outerCard);
            Content = hostGrid;

            Loaded += delegate
            {
                SpringAnimationHelper.AnimateOpacity(_shadowBackdrop, 0.0, 1.0, 200);
                SpringAnimationHelper.AnimatePopIn(_outerCard, 250);
            };
        }

        private void SwitchLoggedOutTab(bool toWeChat)
        {
            if (toWeChat)
            {
                _tabEmailBtn.Background = _pal.SurfaceBg;
                _tabEmailBtn.Foreground = _pal.TextPrimary;
                _tabWeChatBtn.Background = _pal.AccentBg;
                _tabWeChatBtn.Foreground = _pal.AccentFg;
                _emailLoginPanel.Visibility = Visibility.Collapsed;
                _wechatQrPanel.Visibility = Visibility.Visible;
                _wxBackToAccountBtn.Visibility = Visibility.Collapsed;
                StartWeChatQrAsync("login");
            }
            else
            {
                StopWeChatPoll();
                _tabEmailBtn.Background = _pal.AccentBg;
                _tabEmailBtn.Foreground = _pal.AccentFg;
                _tabWeChatBtn.Background = _pal.SurfaceBg;
                _tabWeChatBtn.Foreground = _pal.TextPrimary;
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
            if (!poll.Success) return;

            if (poll.Status == "scanned")
            {
                _wxQrStatusText.Text = "✓ 已扫码，请在手机微信上点击确认";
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
                    SetStatus("✓ 微信绑定成功！");
                    RefreshState();
                }
                else
                {
                    SetStatus("✓ 微信确认成功，正在同步云端数据...");
                    string msg = await _controller.CloudCompleteTokenLoginAsync(
                        _controller.EffectiveCloudServerUrl,
                        poll.Token,
                        poll.Email,
                        poll.Nickname,
                        poll.WeChatBound,
                        poll.WeChatNickname);
                    SetStatus(msg);
                    RefreshState();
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
            if (!res.Success)
            {
                SetStatus("⚠ " + (res.ErrorMessage ?? "绑定失败"));
                return;
            }
            string msg = await _controller.CloudCompleteTokenLoginAsync(
                _controller.EffectiveCloudServerUrl,
                res.Token,
                res.Email,
                res.Nickname,
                res.WeChatBound,
                res.WeChatNickname);
            SetStatus(msg);
            RefreshState();
        }

        private async void CheckWeChatAvailabilityAsync()
        {
            bool enabled = await CloudSyncService.FetchWeChatLoginEnabledAsync(_controller.EffectiveCloudServerUrl);
            _wxServerEnabled = enabled;
            UpdateWeChatControlsVisibility();
        }

        private void UpdateWeChatControlsVisibility()
        {
            AppConfig cfg = _controller.Config;
            bool showWeChat = _wxServerEnabled || _forceWeChatTab || cfg.CloudWeChatBound;
            if (_tabSwitchRow != null)
            {
                _tabSwitchRow.Visibility = showWeChat ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_bindWeChatBtn != null)
            {
                _bindWeChatBtn.Visibility = showWeChat ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private async void RefreshRemoteBindingAsync()
        {
            string msg = await _controller.CloudRefreshBindingStatusAsync();
            if (!string.IsNullOrEmpty(msg))
            {
                RefreshState();
            }
        }

        private void SetStatus(string msg)
        {
            _statusText.Text = msg ?? "";
            _statusText.Visibility = string.IsNullOrWhiteSpace(msg) ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void PerformLogin()
        {
            _loginBtn.IsEnabled = false;
            SetStatus("正在登录并同步云端配置...");
            try
            {
                string msg = await _controller.CloudLoginAndSyncAsync(_controller.EffectiveCloudServerUrl, _emailBox.Text, _passwordBox.Password);
                SetStatus(msg);
                if (!string.IsNullOrWhiteSpace(_controller.Config.CloudAuthToken))
                {
                    _passwordBox.Password = "";
                }
                RefreshState();
            }
            finally
            {
                _loginBtn.IsEnabled = true;
            }
        }

        private void RefreshState()
        {
            AppConfig cfg = _controller.Config;
            bool loggedIn = !string.IsNullOrWhiteSpace(cfg.CloudAuthToken) && !string.IsNullOrWhiteSpace(cfg.CloudUserEmail);
            if (_isBindFlowFromLoggedIn && loggedIn)
            {
                return;
            }
            _loggedOutPanel.Visibility = loggedIn ? Visibility.Collapsed : Visibility.Visible;
            _loggedInPanel.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
            _wechatQrPanel.Visibility = Visibility.Collapsed;

            if (loggedIn)
            {
                string nick = string.IsNullOrWhiteSpace(cfg.CloudUserNickname) ? cfg.CloudUserEmail : cfg.CloudUserNickname;
                string last = string.IsNullOrWhiteSpace(cfg.CloudLastSyncIso) ? "尚未同步" : cfg.CloudLastSyncIso;
                string wxLine = cfg.CloudWeChatBound
                    ? ("✓ 已绑定微信" + (string.IsNullOrWhiteSpace(cfg.CloudWeChatNickname) ? "" : "（" + cfg.CloudWeChatNickname + "）"))
                    : (_wxServerEnabled ? "微信未绑定" : "官方自动同步已永久开启 (gyer.top)");
                _accountSummaryText.Text = string.Format("✓ 已登录账号：{0}\n邮箱：{1}\n状态：{2} · 上次同步：{3}",
                    nick, cfg.CloudUserEmail, wxLine, last);

                bool isSyntheticWx = (cfg.CloudUserEmail ?? "").EndsWith("@wechat.desktopmemo.local", StringComparison.OrdinalIgnoreCase);
                _bindWeChatBtn.Content = cfg.CloudWeChatBound ? "换绑微信" : "扫码绑定微信";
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
