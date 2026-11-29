using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopMemo
{
    public class UpdatePromptWindow : Window
    {
        private readonly UpdateCheckResult _info;
        private readonly Action<string> _onSkipVersion;
        private readonly Action _onInstallerLaunched;

        private ProgressBar _progressBar;
        private TextBlock _statusText;
        private Button _downloadBtn;
        private Button _skipBtn;
        private Button _laterBtn;
        private bool _downloading = false;

        public UpdatePromptWindow(
            UpdateCheckResult info,
            string themeName,
            Action<string> onSkipVersion,
            Action onInstallerLaunched)
        {
            _info = info;
            _onSkipVersion = onSkipVersion;
            _onInstallerLaunched = onInstallerLaunched;

            Title = "发现 DesktopMemo 新版本";
            Width = 480;
            Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;

            ThemePalette pal = ThemeService.GetPalette(themeName, 0.98);
            Background = pal.CardBg;
            Foreground = pal.TextPrimary;
            FontFamily = ThemeService.AppFontFamily;

            var root = new Grid { Margin = new Thickness(22, 18, 22, 18) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var titleTb = new TextBlock
            {
                Text = "✨ 发现新版本可更新",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = pal.TextPrimary,
                Margin = new Thickness(0, 0, 0, 6)
            };
            Grid.SetRow(titleTb, 0);
            root.Children.Add(titleTb);

            var verBorder = new Border
            {
                Background = pal.SurfaceBg,
                BorderBrush = pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 12)
            };
            string sizeLabel = info.FileSize > 0
                ? string.Format(" · {0:0.0} MB", info.FileSize / (1024.0 * 1024.0))
                : "";
            verBorder.Child = new TextBlock
            {
                Text = string.Format("当前版本：{0}   ->   服务端版本：{1}{2}", AppMeta.VersionTag, info.LatestVersion, sizeLabel),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.AccentBg
            };
            Grid.SetRow(verBorder, 1);
            root.Children.Add(verBorder);

            var logBox = new TextBox
            {
                Text = string.IsNullOrWhiteSpace(info.Changelog) ? "暂无详细更新说明。" : info.Changelog,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = pal.SurfaceBg,
                Foreground = pal.TextPrimary,
                BorderBrush = pal.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 12)
            };
            Grid.SetRow(logBox, 2);
            root.Children.Add(logBox);

            var statusPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            _progressBar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Height = 8,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 0, 0, 6)
            };
            _statusText = new TextBlock
            {
                FontSize = 12,
                Foreground = pal.TextSecondary,
                Visibility = Visibility.Collapsed
            };
            statusPanel.Children.Add(_progressBar);
            statusPanel.Children.Add(_statusText);
            Grid.SetRow(statusPanel, 3);
            root.Children.Add(statusPanel);

            var btnRow = new DockPanel { LastChildFill = false };
            _skipBtn = GlassControlStyles.CreateGlassButton("忽略此版本", pal.SurfaceBg, pal.TextSecondary, pal.Border, 12, new Thickness(12, 6, 12, 6), 8);
            _skipBtn.Click += delegate
            {
                if (_downloading) return;
                if (_onSkipVersion != null && !string.IsNullOrEmpty(_info.LatestVersion))
                {
                    _onSkipVersion(_info.LatestVersion);
                }
                Close();
            };
            DockPanel.SetDock(_skipBtn, Dock.Left);
            btnRow.Children.Add(_skipBtn);

            _downloadBtn = GlassControlStyles.CreateGlassButton("立即下载并更新", pal.AccentBg, pal.AccentFg, null, 13, new Thickness(16, 7, 16, 7), 8);
            _downloadBtn.Click += OnDownloadAndInstallClicked;
            DockPanel.SetDock(_downloadBtn, Dock.Right);
            btnRow.Children.Add(_downloadBtn);

            _laterBtn = GlassControlStyles.CreateGlassButton("稍后提醒", pal.SurfaceBg, pal.TextPrimary, pal.Border, 12, new Thickness(12, 6, 12, 6), 8);
            _laterBtn.Margin = new Thickness(0, 0, 8, 0);
            _laterBtn.Click += delegate { if (!_downloading) Close(); };
            DockPanel.SetDock(_laterBtn, Dock.Right);
            btnRow.Children.Add(_laterBtn);

            Grid.SetRow(btnRow, 4);
            root.Children.Add(btnRow);
            Content = root;
        }

        private async void OnDownloadAndInstallClicked(object sender, RoutedEventArgs e)
        {
            if (_downloading) return;
            _downloading = true;
            _downloadBtn.IsEnabled = false;
            _skipBtn.IsEnabled = false;
            _laterBtn.IsEnabled = false;
            _progressBar.Visibility = Visibility.Visible;
            _progressBar.Value = 0;
            _statusText.Visibility = Visibility.Visible;
            _statusText.Text = "正在下载新版安装包...";

            try
            {
                string localPath = await CloudSyncService.DownloadInstallerAsync(
                    _info.DownloadUrl,
                    _info.FileName,
                    _info.Sha256,
                    delegate(int pct)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            _progressBar.Value = pct;
                            _statusText.Text = string.Format("正在下载... {0}%", pct);
                        }));
                    });

                _statusText.Text = "校验通过，正在启动安装程序...";
                Process.Start(new ProcessStartInfo
                {
                    FileName = localPath,
                    UseShellExecute = true
                });

                if (_onInstallerLaunched != null)
                {
                    _onInstallerLaunched();
                }
                Close();
            }
            catch (Exception ex)
            {
                _downloading = false;
                _downloadBtn.IsEnabled = true;
                _skipBtn.IsEnabled = true;
                _laterBtn.IsEnabled = true;
                _statusText.Text = "⚠ 下载失败：" + ex.Message;
            }
        }
    }
}
