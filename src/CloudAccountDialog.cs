using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopMemo
{
    public class CloudAccountDialog : Window
    {
        private readonly TrayAndAppController _controller;
        private readonly Action _onStateChanged;

        private StackPanel _loggedOutPanel;
        private TextBox _emailBox;
        private PasswordBox _passwordBox;

        private StackPanel _loggedInPanel;
        private TextBlock _accountSummaryText;
        private TextBlock _statusText;
        private Button _loginBtn;

        public CloudAccountDialog(TrayAndAppController controller, Action onStateChanged)
        {
            _controller = controller;
            _onStateChanged = onStateChanged;

            AppConfig cfg = _controller.Config;
            ThemePalette pal = ThemeService.GetPalette(cfg.PanelTheme, Math.Max(0.96, cfg.PanelOpacity));

            Title = "云端账号与同步 · DesktopMemo " + AppMeta.VersionTag;
            Width = 460;
            Height = 360;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;

            Background = pal.CardBg;
            Foreground = pal.TextPrimary;
            FontFamily = ThemeService.AppFontFamily;

            var root = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };

            var header = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 14) };
            var titleTb = new TextBlock
            {
                Text = "☁ 云端账号与跨端同步",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = pal.TextPrimary
            };
            DockPanel.SetDock(titleTb, Dock.Left);
            header.Children.Add(titleTb);

            var verPill = new Border
            {
                Background = pal.SurfaceBg,
                BorderBrush = pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = AppMeta.VersionTag,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.TextSecondary
                }
            };
            DockPanel.SetDock(verPill, Dock.Right);
            header.Children.Add(verPill);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var bottomRow = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            var checkUpdBtn = GlassControlStyles.CreateGlassButton(
                "检查软件更新", pal.SurfaceBg, pal.TextPrimary, pal.Border, 12, new Thickness(12, 6, 12, 6), 8);
            checkUpdBtn.Click += async delegate
            {
                SetStatus("正在检查服务端版本...");
                string msg = await _controller.CheckForUpdatesAndPromptAsync(true);
                SetStatus(msg);
            };
            DockPanel.SetDock(checkUpdBtn, Dock.Left);
            bottomRow.Children.Add(checkUpdBtn);

            var closeBtn = GlassControlStyles.CreateGlassButton(
                "关闭", pal.SurfaceBg, pal.TextSecondary, pal.Border, 12, new Thickness(14, 6, 14, 6), 8);
            closeBtn.Click += delegate { Close(); };
            DockPanel.SetDock(closeBtn, Dock.Right);
            bottomRow.Children.Add(closeBtn);
            DockPanel.SetDock(bottomRow, Dock.Bottom);
            root.Children.Add(bottomRow);

            var body = new StackPanel();

            // Logged-out panel
            _loggedOutPanel = new StackPanel();
            _loggedOutPanel.Children.Add(new TextBlock
            {
                Text = "账号邮箱：",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.TextPrimary,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _emailBox = new TextBox
            {
                Text = cfg.CloudUserEmail ?? "",
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Background = pal.InputBg,
                Foreground = pal.TextPrimary,
                BorderBrush = pal.Border
            };
            _loggedOutPanel.Children.Add(_emailBox);

            _loggedOutPanel.Children.Add(new TextBlock
            {
                Text = "登录密码：",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.TextPrimary,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _passwordBox = new PasswordBox
            {
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 12),
                Background = pal.InputBg,
                Foreground = pal.TextPrimary,
                BorderBrush = pal.Border
            };
            _passwordBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) PerformLogin();
            };
            _loggedOutPanel.Children.Add(_passwordBox);

            var loginBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            _loginBtn = GlassControlStyles.CreateGlassButton(
                "立即登录并同步", pal.AccentBg, pal.AccentFg, null, 13, new Thickness(16, 7, 16, 7), 8);
            _loginBtn.Margin = new Thickness(0, 0, 8, 0);
            _loginBtn.Click += delegate { PerformLogin(); };

            var regBtn = GlassControlStyles.CreateGlassButton(
                "前往官网注册账号", pal.SurfaceBg, pal.TextPrimary, pal.Border, 12, new Thickness(12, 7, 12, 7), 8);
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
            _loggedOutPanel.Children.Add(loginBtnRow);

            _loggedOutPanel.Children.Add(new TextBlock
            {
                Text = "提示：不登录也能离线把所有日程与课表保存在本机；登录后自动合并云端设置。",
                FontSize = 11.5,
                Foreground = pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap
            });
            body.Children.Add(_loggedOutPanel);

            // Logged-in panel
            _loggedInPanel = new StackPanel { Visibility = Visibility.Collapsed };
            var infoCard = new Border
            {
                Background = pal.SurfaceBg,
                BorderBrush = pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 12)
            };
            _accountSummaryText = new TextBlock
            {
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.TextPrimary,
                TextWrapping = TextWrapping.Wrap
            };
            infoCard.Child = _accountSummaryText;
            _loggedInPanel.Children.Add(infoCard);

            var syncActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            var syncNowBtn = GlassControlStyles.CreateGlassButton(
                "立即双向同步", pal.AccentBg, pal.AccentFg, null, 12.5, new Thickness(13, 6, 13, 6), 8);
            syncNowBtn.Margin = new Thickness(0, 0, 8, 8);
            syncNowBtn.Click += async delegate
            {
                SetStatus("正在同步云端数据...");
                string msg = await _controller.CloudSyncNowAsync(true);
                SetStatus(msg);
                RefreshState();
            };

            var pullCfgBtn = GlassControlStyles.CreateGlassButton(
                "拉取云端 AI/MIS 配置", pal.SurfaceBg, pal.TextPrimary, pal.Border, 12, new Thickness(11, 6, 11, 6), 8);
            pullCfgBtn.Margin = new Thickness(0, 0, 8, 8);
            pullCfgBtn.Click += async delegate
            {
                SetStatus("正在拉取云端配置...");
                string msg = await _controller.CloudPullConfigAsync();
                SetStatus(msg);
                RefreshState();
            };

            var pushCfgBtn = GlassControlStyles.CreateGlassButton(
                "上传当前配置到云端", pal.SurfaceBg, pal.TextPrimary, pal.Border, 12, new Thickness(11, 6, 11, 6), 8);
            pushCfgBtn.Margin = new Thickness(0, 0, 8, 8);
            pushCfgBtn.Click += async delegate
            {
                SetStatus("正在加密上传配置...");
                string msg = await _controller.CloudPushConfigAsync();
                SetStatus(msg);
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
                _controller.CloudLogout();
                SetStatus("已退出云端登录，当前数据仍安全保留在本机。");
                RefreshState();
            };

            syncActions.Children.Add(syncNowBtn);
            syncActions.Children.Add(pullCfgBtn);
            syncActions.Children.Add(pushCfgBtn);
            syncActions.Children.Add(logoutBtn);
            _loggedInPanel.Children.Add(syncActions);
            body.Children.Add(_loggedInPanel);

            _statusText = new TextBlock
            {
                FontSize = 12,
                Foreground = pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed
            };
            body.Children.Add(_statusText);

            root.Children.Add(body);
            Content = root;

            RefreshState();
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
            _loggedOutPanel.Visibility = loggedIn ? Visibility.Collapsed : Visibility.Visible;
            _loggedInPanel.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;

            if (loggedIn)
            {
                string nick = string.IsNullOrWhiteSpace(cfg.CloudUserNickname) ? cfg.CloudUserEmail : cfg.CloudUserNickname;
                string last = string.IsNullOrWhiteSpace(cfg.CloudLastSyncIso) ? "尚未同步" : cfg.CloudLastSyncIso;
                _accountSummaryText.Text = string.Format("✓ 已登录账号：{0}\n邮箱：{1}\n云端版本：v{2} · 上次同步：{3}",
                    nick, cfg.CloudUserEmail, cfg.CloudSyncVersion, last);
            }

            if (_onStateChanged != null)
            {
                _onStateChanged();
            }
        }
    }
}
