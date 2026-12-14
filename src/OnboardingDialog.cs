using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DesktopMemo
{
    public class OnboardingDialog : Window
    {
        private readonly TrayAndAppController _controller;
        private readonly Action _onOpenCloudLogin;
        private readonly ThemePalette _pal;

        private int _stepIndex = 0;
        private readonly Border[] _dots = new Border[3];
        private TextBlock _badgeText;
        private TextBlock _headingText;
        private TextBlock _leadText;
        private StackPanel _pointsPanel;
        private ScrollViewer _bodyScroller;
        private Border _outerCard;
        private bool _isClosingAnim = false;
        private Button _prevBtn;
        private Button _nextBtn;
        private Button _loginNowBtn;

        public OnboardingDialog(TrayAndAppController controller, Action onOpenCloudLogin)
        {
            _controller = controller;
            _onOpenCloudLogin = onOpenCloudLogin;
            AppConfig cfg = controller != null ? controller.Config : new AppConfig();
            _pal = ThemeService.GetPalette(cfg.PanelTheme, 1.0);

            Title = "欢迎使用 DesktopMemo " + AppMeta.VersionTag;
            Width = 548;
            double workH = SystemParameters.WorkArea.Height > 0 ? SystemParameters.WorkArea.Height : 720;
            Height = Math.Min(500, Math.Max(420, workH - 80));
            MaxHeight = Math.Max(400, workH - 40);
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;

            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    MarkCompletedAndClose(false);
                    e.Handled = true;
                }
            };

            BuildUi();
            RenderStep();
        }

        private void BuildUi()
        {
            var root = new Grid { Margin = new Thickness(12) };

            var shadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 22,
                ShadowDepth = 4,
                Opacity = _pal.IsDark ? 0.42 : 0.16
            };
            shadow.Freeze();

            root.Children.Add(new Border
            {
                Background = _pal.CardBg,
                CornerRadius = new CornerRadius(16),
                CacheMode = new BitmapCache { EnableClearType = false },
                Effect = shadow,
                IsHitTestVisible = false
            });

            var outer = new Border
            {
                Background = _pal.CardBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(24, 20, 24, 20)
            };
            _outerCard = outer;

            var dock = new DockPanel();

            // Header
            var hdr = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 14) };
            hdr.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            var brandStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            brandStack.Children.Add(new Border
            {
                Background = _pal.AccentBg,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock
                {
                    Text = "新手指引 · " + AppMeta.VersionTag,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = _pal.AccentFg
                }
            });
            _badgeText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                Foreground = _pal.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            brandStack.Children.Add(_badgeText);
            DockPanel.SetDock(brandStack, Dock.Left);
            hdr.Children.Add(brandStack);

            var skipBtn = GlassControlStyles.CreateGlassButton("跳过引导", Brushes.Transparent, _pal.TextSecondary, null, 12, new Thickness(8, 3, 8, 3), 7);
            skipBtn.Click += delegate { MarkCompletedAndClose(false); };
            DockPanel.SetDock(skipBtn, Dock.Right);
            hdr.Children.Add(skipBtn);
            DockPanel.SetDock(hdr, Dock.Top);
            dock.Children.Add(hdr);

            // Footer controls
            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 16, 0, 0) };
            var dotsRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 3; i++)
            {
                _dots[i] = new Border
                {
                    Height = 7,
                    Width = 18,
                    CornerRadius = new CornerRadius(3.5),
                    Margin = new Thickness(0, 0, 6, 0)
                };
                dotsRow.Children.Add(_dots[i]);
            }
            DockPanel.SetDock(dotsRow, Dock.Left);
            footer.Children.Add(dotsRow);

            var btnsRow = new StackPanel { Orientation = Orientation.Horizontal };
            _prevBtn = GlassControlStyles.CreateGlassButton("上一步", _pal.SurfaceBg, _pal.TextPrimary, _pal.Border, 12.5, new Thickness(12, 6, 12, 6), 8);
            _prevBtn.Margin = new Thickness(0, 0, 8, 0);
            _prevBtn.Click += delegate
            {
                if (_stepIndex > 0)
                {
                    _stepIndex--;
                    RenderStep();
                }
            };

            _loginNowBtn = GlassControlStyles.CreateGlassButton("立即登录云端账号", _pal.HoverBg, _pal.AccentBg, _pal.Border, 12.5, new Thickness(12, 6, 12, 6), 8);
            _loginNowBtn.Margin = new Thickness(0, 0, 8, 0);
            _loginNowBtn.FontWeight = FontWeights.SemiBold;
            _loginNowBtn.Click += delegate { MarkCompletedAndClose(true); };

            _nextBtn = GlassControlStyles.CreateGlassButton("下一步 →", _pal.AccentBg, _pal.AccentFg, null, 12.5, new Thickness(16, 6, 16, 6), 8);
            _nextBtn.FontWeight = FontWeights.SemiBold;
            _nextBtn.Click += delegate
            {
                if (_stepIndex < 2)
                {
                    _stepIndex++;
                    RenderStep();
                }
                else
                {
                    MarkCompletedAndClose(false);
                }
            };

            btnsRow.Children.Add(_prevBtn);
            btnsRow.Children.Add(_loginNowBtn);
            btnsRow.Children.Add(_nextBtn);
            DockPanel.SetDock(btnsRow, Dock.Right);
            footer.Children.Add(btnsRow);
            DockPanel.SetDock(footer, Dock.Bottom);
            dock.Children.Add(footer);

            // Body card
            var bodyCard = new Border
            {
                Background = _pal.SurfaceBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(18, 16, 18, 16)
            };
            var bodyStack = new StackPanel();
            _headingText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = _pal.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            };
            _leadText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 13,
                Foreground = _pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };
            _pointsPanel = new StackPanel();

            bodyStack.Children.Add(_headingText);
            bodyStack.Children.Add(_leadText);
            bodyStack.Children.Add(_pointsPanel);
            _bodyScroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly,
                Content = bodyStack
            };
            bodyCard.Child = _bodyScroller;
            dock.Children.Add(bodyCard);

            outer.Child = dock;
            root.Children.Add(outer);
            Content = root;

            Loaded += delegate { SpringAnimationHelper.AnimatePopIn(outer, 250); };
        }

        private void RenderStep()
        {
            _badgeText.Text = string.Format("第 {0} / 3 步", _stepIndex + 1);
            for (int i = 0; i < 3; i++)
            {
                bool active = i == _stepIndex;
                _dots[i].Background = active ? _pal.AccentBg : _pal.Border;
                _dots[i].Width = active ? 24 : 10;
            }

            _prevBtn.Visibility = _stepIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
            _loginNowBtn.Visibility = _stepIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            _nextBtn.Content = _stepIndex < 2 ? "下一步 →" : "开始使用 DesktopMemo";

            _pointsPanel.Children.Clear();
            if (_bodyScroller != null) _bodyScroller.ScrollToTop();

            if (_stepIndex == 0)
            {
                _headingText.Text = "贴在桌面，随时抬眼确认安排";
                _leadText.Text = "支持三种轻量贴合方式：";
                AddPoint("大面板 / 独立便签 / 混合共存", "右上角一键切换视图，既看四象限与周课表，也能贴出半透明便签。");
                AddPoint("贴在桌面 · 锁定防误触", "默认安静停在桌面底层不挡视线，可切换置顶或锁定位置。");
                AddPoint("高刷引擎已自动适配", "已匹配当前显示器刷新率（" + SpringAnimationHelper.TargetFrameRate + " Hz），切换与拖动顺滑跟手。");
            }
            else if (_stepIndex == 1)
            {
                _headingText.Text = "官方自动云同步 · 多端实时互通";
                _leadText.Text = "不登录也可离线使用；登录后多端自动保持同步：";
                AddPoint("弹窗一键登录与注册", "点击顶部「登录云端」即可弹出登录窗，支持电脑与网页端互通。");
                AddPoint("改动即同步 · 密钥加密托管", "修改日程、课表或便签后自动同步，AI 密钥全程加密保存。");
                AddPoint("托盘常驻守候提醒", "关闭主面板不会退出程序，托盘图标持续守候 DDL 到期提醒。");
            }
            else
            {
                _headingText.Text = "常用快捷键与 AI 识图提取";
                _leadText.Text = "记住几个顺手热键，日常记录几秒搞定：";
                AddPoint("Ctrl+Alt+N 新建待办 · Ctrl+Alt+S 新建便签", "任意界面随时记事，可在「AI 与设置」自定义热键。");
                AddPoint("Ctrl+Alt+V 语音速记 · AI 识图提取", "按热键语音记录，或粘贴通知截图、课表自动识别 DDL。");
                AddPoint("随时重温指引", "点击主面板右上角「?」或到设置里可随时重新打开本窗口。");
            }
        }

        private void AddPoint(string title, string desc)
        {
            var card = new Border
            {
                Background = _pal.CardBg,
                BorderBrush = _pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var st = new StackPanel();
            st.Children.Add(new TextBlock
            {
                Text = title,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = _pal.TextPrimary
            });
            st.Children.Add(new TextBlock
            {
                Text = desc,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.8,
                Foreground = _pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
            card.Child = st;
            _pointsPanel.Children.Add(card);
        }

        private void MarkCompletedAndClose(bool openLoginAfter)
        {
            if (_isClosingAnim) return;
            if (_controller != null && _controller.Config != null)
            {
                _controller.Config.HasCompletedOnboarding = true;
                _controller.Storage.SaveConfig(_controller.Config);
            }
            Action finish = delegate
            {
                try { Close(); } catch { }
                if (openLoginAfter && _onOpenCloudLogin != null)
                {
                    _onOpenCloudLogin();
                }
            };
            if (IsVisible && _outerCard != null)
            {
                _isClosingAnim = true;
                SpringAnimationHelper.AnimatePopOut(_outerCard, 150, finish);
            }
            else
            {
                finish();
            }
        }
    }
}
