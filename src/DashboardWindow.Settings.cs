using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopMemo
{
    public partial class DashboardWindow
    {
        private CheckBox _misEnabledBox;
        private CheckBox _showCoursesQuadBox;
        private TextBlock _misSummaryText;
        private Border _misOptionsPanel;

        private CheckBox _voiceEnabledBox;
        private ComboBox _voiceModeCombo;
        private CheckBox _voiceAutoCommitBox;
        private CheckBox _hotkeysBox;
        private TextBlock _hotkeyStatusText;
        private readonly List<Action> _refreshHotkeyPills = new List<Action>();

        private CheckBox _showInTaskbarBox;
        private CheckBox _slashAnimBox;
        private CheckBox _autoStartBox;
        private TextBlock _autoStartStatusText;
        private TextBlock _shortcutStatusText;
        private CheckBox _soundBox;
        private ComboBox _panelThemeCombo;
        private ComboBox _uiScaleCombo;
        private Slider _panelFontSlider;
        private TextBlock _panelFontText;
        private Slider _panelOpacitySlider;
        private TextBlock _panelOpacityText;

        private StackPanel _cloudLoginRow;
        private StackPanel _cloudLoggedInPanel;
        private TextBlock _cloudAccountInfoText;
        private Button _cloudWxLoginBtn;
        private Button _cloudWxManageBtn;
        private CheckBox _autoCheckUpdatesBox;
        private TextBlock _cloudStatusText;
        private bool _settingsInputsDirty = true;

        private void BuildSettingsView()
        {
            _settingsView = new ScrollViewer
            {
                Visibility = Visibility.Collapsed,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            var stack = new StackPanel { Margin = new Thickness(0, 0, 6, 12) };

            // Card 1: Appearance & Window Behavior
            var sysCard = CreateThemedCard("sliders", "外观与窗口行为");
            var sysStack = (StackPanel)sysCard.Child;

            _showInTaskbarBox = new CheckBox
            {
                Content = "在任务栏显示主窗口（支持 Alt+Tab 切换；关闭则仅驻留托盘并紧贴壁纸）",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 8)
            };
            _showInTaskbarBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.ShowMainWindowInTaskbar = _showInTaskbarBox.IsChecked == true;
                ApplyPinModeNow();
                _controller.ScheduleConfigSave();
            };
            sysStack.Children.Add(_showInTaskbarBox);

            _autoStartBox = new CheckBox
            {
                Content = "开机自动启动",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 2)
            };
            _autoStartBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                bool desired = _autoStartBox.IsChecked == true;
                string err;
                if (_controller.SetAutoStart(desired, out err))
                {
                    _autoStartStatusText.Text = desired ? "已开启开机自动启动" : "已关闭开机自动启动";
                    _autoStartStatusText.Foreground = ThemeService.BrushFromHex(desired ? "#059669" : "#64748B");
                }
                else
                {
                    _autoStartBox.IsChecked = !desired;
                    _autoStartStatusText.Text = "设置开机自启失败：" + err;
                    _autoStartStatusText.Foreground = ThemeService.BrushFromHex("#DC2626");
                }
            };
            sysStack.Children.Add(_autoStartBox);

            _autoStartStatusText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                Margin = new Thickness(24, 0, 0, 8)
            };
            sysStack.Children.Add(_autoStartStatusText);

            var shortcutRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var createShortcutBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("创建桌面快捷方式",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 5, 12, 5), 8));
            createShortcutBtn.Click += delegate
            {
                string exePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DesktopMemo.exe");
                if (!File.Exists(exePath))
                {
                    try { exePath = Process.GetCurrentProcess().MainModule.FileName; } catch { }
                }
                string createdPath;
                string err;
                if (Win32Native.CreateDesktopShortcut(exePath, "桌面备忘录", "DesktopMemo " + AppMeta.VersionTag, out createdPath, out err))
                {
                    _shortcutStatusText.Text = "已创建";
                    _shortcutStatusText.Foreground = ThemeService.BrushFromHex("#059669");
                }
                else
                {
                    _shortcutStatusText.Text = "创建失败：" + err;
                    _shortcutStatusText.Foreground = ThemeService.BrushFromHex("#DC2626");
                }
            };
            _shortcutStatusText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            _themedLabels.Add(_shortcutStatusText);
            shortcutRow.Children.Add(createShortcutBtn);
            shortcutRow.Children.Add(_shortcutStatusText);
            sysStack.Children.Add(shortcutRow);

            var soundRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            _soundBox = new CheckBox
            {
                Content = "到期提醒播放提示音",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            _soundBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.ReminderSoundEnabled = _soundBox.IsChecked == true;
                _controller.ScheduleConfigSave();
            };
            var replayGuideBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("重新查看新手引导",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 11.5, new Thickness(10, 4, 10, 4), 7));
            replayGuideBtn.Click += delegate { _controller.OpenOnboardingDialog(); };
            soundRow.Children.Add(_soundBox);
            soundRow.Children.Add(replayGuideBtn);
            sysStack.Children.Add(soundRow);

            _slashAnimBox = new CheckBox
            {
                Content = "完成待办与取件时播放斜光划开与细雾消散动效",
                Margin = new Thickness(0, 0, 0, 10)
            };
            _slashAnimBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.EnableSlashAnimation = _slashAnimBox.IsChecked == true;
                _controller.ScheduleConfigSave();
            };
            sysStack.Children.Add(_slashAnimBox);

            var lookRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            lookRow.Children.Add(MakeSettingLabel("外观主题："));
            _panelThemeCombo = new ComboBox { Width = 148, Margin = new Thickness(0, 0, 14, 4) };
            for (int i = 0; i < ThemeService.ThemeKeys.Length; i++)
            {
                string key = ThemeService.ThemeKeys[i];
                _panelThemeCombo.Items.Add(new ComboBoxItem { Content = ThemeService.GetThemeDisplayName(key), Tag = key });
            }
            _panelThemeCombo.SelectionChanged += delegate
            {
                if (_suppressSettingEvents) return;
                var sel = _panelThemeCombo.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null)
                {
                    _controller.Config.PanelTheme = sel.Tag.ToString();
                    ApplyThemeWithCircularReveal(_panelThemeCombo);
                    _controller.ScheduleConfigSave();
                }
            };
            lookRow.Children.Add(_panelThemeCombo);

            lookRow.Children.Add(MakeSettingLabel("按钮与界面尺度："));
            _uiScaleCombo = new ComboBox { Width = 128, Margin = new Thickness(0, 0, 14, 4) };
            _uiScaleCombo.Items.Add(new ComboBoxItem { Content = "紧凑小巧 (S)", Tag = "compact" });
            _uiScaleCombo.Items.Add(new ComboBoxItem { Content = "标准舒适 (M)", Tag = "standard" });
            _uiScaleCombo.Items.Add(new ComboBoxItem { Content = "大按钮易点 (L)", Tag = "large" });
            _uiScaleCombo.SelectionChanged += delegate
            {
                if (_suppressSettingEvents) return;
                var sel = _uiScaleCombo.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null)
                {
                    _controller.Config.UiScale = sel.Tag.ToString();
                    _controller.ApplyAppearanceToAllWindows();
                    _controller.ScheduleConfigSave();
                }
            };
            lookRow.Children.Add(_uiScaleCombo);
            sysStack.Children.Add(lookRow);

            var sliderRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
            _panelFontText = MakeSettingLabel("全局字号(13px)：");
            sliderRow.Children.Add(_panelFontText);
            _panelFontSlider = new Slider { Minimum = 11, Maximum = 18, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 130, Margin = new Thickness(0, 0, 16, 4), VerticalAlignment = VerticalAlignment.Center };
            _panelFontSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(delegate
            {
                _isDraggingFontSlider = true;
                if (_fontApplyTimer != null) _fontApplyTimer.Stop();
            }));
            _panelFontSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(delegate
            {
                _isDraggingFontSlider = false;
                if (_fontApplyTimer != null) _fontApplyTimer.Stop();
                _controller.ApplyAppearanceToAllWindows();
            }));
            _panelFontSlider.ValueChanged += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.PanelFontSize = Math.Round(_panelFontSlider.Value);
                _panelFontText.Text = string.Format("全局字号({0}px)：", (int)_controller.Config.PanelFontSize);
                ApplyFontPreviewOnly();
                _controller.ScheduleConfigSave();
                if (!_isDraggingFontSlider && _fontApplyTimer != null)
                {
                    _fontApplyTimer.Stop();
                    _fontApplyTimer.Start();
                }
            };
            sliderRow.Children.Add(_panelFontSlider);

            _panelOpacityText = MakeSettingLabel("窗口不透明度(96%)：");
            sliderRow.Children.Add(_panelOpacityText);
            _panelOpacitySlider = new Slider { Minimum = 0.60, Maximum = 1.00, Width = 140, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            _panelOpacitySlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(delegate
            {
                _isDraggingOpacitySlider = true;
                if (_opacityRefreshTimer != null) _opacityRefreshTimer.Stop();
            }));
            _panelOpacitySlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(delegate
            {
                _isDraggingOpacitySlider = false;
                if (_opacityRefreshTimer != null) _opacityRefreshTimer.Stop();
                RefreshTaskViews();
                RefreshStickiesManagerView();
            }));
            _panelOpacitySlider.ValueChanged += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.PanelOpacity = _panelOpacitySlider.Value;
                _panelOpacityText.Text = string.Format("窗口不透明度({0}%)：", (int)Math.Round(_panelOpacitySlider.Value * 100));
                ApplyOpacityBrushesOnly();
                _controller.ScheduleConfigSave();
                if (!_isDraggingOpacitySlider && _opacityRefreshTimer != null)
                {
                    _opacityRefreshTimer.Stop();
                    _opacityRefreshTimer.Start();
                }
            };
            sliderRow.Children.Add(_panelOpacitySlider);
            sysStack.Children.Add(sliderRow);

            stack.Children.Add(sysCard);

            // Card 2: Cloud Account & Updates
            var cloudCard = CreateThemedCard("cloud", "云端账号与版本更新");
            var cloudStack = (StackPanel)cloudCard.Child;

            _cloudLoginRow = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var loginBtnRow = new StackPanel { Orientation = Orientation.Horizontal };
            var openLoginModalBtn = RegisterPrimaryBtn(GlassControlStyles.CreateGlassButton("打开云端登录弹窗",
                Brushes.Gray, Brushes.White, null, 12, new Thickness(14, 6, 14, 6), 8));
            openLoginModalBtn.FontWeight = FontWeights.SemiBold;
            openLoginModalBtn.Margin = new Thickness(0, 0, 8, 0);
            openLoginModalBtn.Click += delegate
            {
                OpenOrToggleAccountPopover(false, false);
            };
            var openSiteRegBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("前往官网注册账号",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 6, 12, 6), 8));
            openSiteRegBtn.Margin = new Thickness(0, 0, 8, 0);
            openSiteRegBtn.Click += delegate
            {
                string u = _controller.EffectiveCloudServerUrl;
                if (string.IsNullOrEmpty(u))
                {
                    _cloudStatusText.Text = "未配置内置云端服务器地址。";
                    _cloudStatusText.Visibility = Visibility.Visible;
                    return;
                }
                try { Process.Start(new ProcessStartInfo(u + "/?auth=register") { UseShellExecute = true }); } catch { }
            };
            _cloudWxLoginBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("微信扫码登录",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 6, 12, 6), 8));
            _cloudWxLoginBtn.Visibility = Visibility.Collapsed;
            _cloudWxLoginBtn.Click += delegate
            {
                OpenOrToggleAccountPopover(true, false);
            };
            loginBtnRow.Children.Add(openLoginModalBtn);
            loginBtnRow.Children.Add(openSiteRegBtn);
            loginBtnRow.Children.Add(_cloudWxLoginBtn);
            _cloudLoginRow.Children.Add(loginBtnRow);
            cloudStack.Children.Add(_cloudLoginRow);

            _cloudLoggedInPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
            _cloudAccountInfoText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6),
                TextWrapping = TextWrapping.Wrap
            };
            _themedLabels.Add(_cloudAccountInfoText);
            _cloudLoggedInPanel.Children.Add(_cloudAccountInfoText);

            var loggedBtns = new WrapPanel();
            var cloudSyncNowBtn = RegisterPrimaryBtn(GlassControlStyles.CreateGlassButton("立即双向同步",
                Brushes.Gray, Brushes.White, null, 12, new Thickness(11, 5, 11, 5), 8));
            cloudSyncNowBtn.Margin = new Thickness(0, 0, 8, 6);
            cloudSyncNowBtn.Click += async delegate
            {
                _cloudStatusText.Text = "正在同步…";
                _cloudStatusText.Visibility = Visibility.Visible;
                _cloudStatusText.Text = await _controller.CloudSyncNowAsync(true);
                LoadSettingsInputs();
            };
            var pullCfgBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("拉取云端 AI/MIS 配置",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(11, 5, 11, 5), 8));
            pullCfgBtn.Margin = new Thickness(0, 0, 8, 6);
            pullCfgBtn.Click += async delegate
            {
                _cloudStatusText.Text = "正在拉取云端配置…";
                _cloudStatusText.Visibility = Visibility.Visible;
                _cloudStatusText.Text = await _controller.CloudPullConfigAsync();
                LoadSettingsInputs();
            };
            var pushCfgBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("推送当前 AI 配置到云端",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(11, 5, 11, 5), 8));
            pushCfgBtn.Margin = new Thickness(0, 0, 8, 6);
            pushCfgBtn.Click += async delegate
            {
                _cloudStatusText.Text = "正在加密上传配置…";
                _cloudStatusText.Visibility = Visibility.Visible;
                _cloudStatusText.Text = await _controller.CloudPushConfigAsync();
            };
            _cloudWxManageBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("微信绑定管理",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(11, 5, 11, 5), 8));
            _cloudWxManageBtn.Margin = new Thickness(0, 0, 8, 6);
            _cloudWxManageBtn.Visibility = Visibility.Collapsed;
            _cloudWxManageBtn.Click += delegate
            {
                OpenOrToggleAccountPopover(false, false);
            };
            var cloudLogoutBtn = GlassControlStyles.CreateGlassButton("退出登录(保留本地)",
                ThemeService.BrushFromHex("#FEF2F2"), ThemeService.BrushFromHex("#B91C1C"), ThemeService.BrushFromHex("#FECACA"),
                12, new Thickness(11, 5, 11, 5), 8);
            cloudLogoutBtn.Margin = new Thickness(0, 0, 0, 6);
            cloudLogoutBtn.Click += delegate
            {
                _controller.CloudLogout();
                _cloudStatusText.Text = "已退出云端账号，当前切换为纯本地模式。";
                _cloudStatusText.Visibility = Visibility.Visible;
                UpdateHeaderButtons();
                LoadSettingsInputs();
            };
            loggedBtns.Children.Add(cloudSyncNowBtn);
            loggedBtns.Children.Add(pullCfgBtn);
            loggedBtns.Children.Add(pushCfgBtn);
            loggedBtns.Children.Add(_cloudWxManageBtn);
            loggedBtns.Children.Add(cloudLogoutBtn);
            _cloudLoggedInPanel.Children.Add(loggedBtns);
            cloudStack.Children.Add(_cloudLoggedInPanel);

            var updateRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 2) };
            _autoCheckUpdatesBox = new CheckBox
            {
                Content = "启动时自动检查服务端新版本",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            _autoCheckUpdatesBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.AutoCheckUpdates = _autoCheckUpdatesBox.IsChecked == true;
                _controller.ScheduleConfigSave();
            };
            var checkUpdateBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("立即检查更新",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 5, 12, 5), 8));
            checkUpdateBtn.Click += async delegate
            {
                _cloudStatusText.Text = "正在检查服务端版本…";
                _cloudStatusText.Visibility = Visibility.Visible;
                _cloudStatusText.Text = await _controller.CheckForUpdatesAndPromptAsync(true);
            };
            updateRow.Children.Add(_autoCheckUpdatesBox);
            updateRow.Children.Add(checkUpdateBtn);
            cloudStack.Children.Add(updateRow);

            _cloudStatusText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            _themedLabels.Add(_cloudStatusText);
            cloudStack.Children.Add(_cloudStatusText);
            stack.Children.Add(cloudCard);

            // Card 3: Timetable & Teaching Week
            var misCard = CreateThemedCard("calendar", "课程表与教学周");
            var misStack = (StackPanel)misCard.Child;

            _misEnabledBox = new CheckBox
            {
                Content = "启用课程表功能（左侧导航显示「每周课表」）",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 6)
            };
            _misEnabledBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                bool enabled = _misEnabledBox.IsChecked == true;
                _controller.Config.MisEnabled = enabled;
                _controller.ScheduleConfigSave();
                _controller.RebuildTrayMenu();
                UpdateMisTabVisibility();
                if (_misOptionsPanel != null) _misOptionsPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
                RefreshTaskViews();
            };
            misStack.Children.Add(_misEnabledBox);

            _misOptionsPanel = new Border
            {
                Margin = new Thickness(20, 2, 0, 0),
                Visibility = Visibility.Collapsed
            };
            var misOptStack = new StackPanel();

            _misSummaryText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 8)
            };
            _themedLabels.Add(_misSummaryText);
            misOptStack.Children.Add(_misSummaryText);

            var misBtnRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            var openTabBtn = RegisterPrimaryBtn(GlassControlStyles.CreateGlassButton("打开课程表",
                Brushes.Gray, Brushes.White, null, 12, new Thickness(12, 5, 12, 5), 8));
            openTabBtn.Margin = new Thickness(0, 0, 8, 6);
            openTabBtn.Click += delegate { SwitchTab(1); };

            var addCourseSettingsBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("手动添加课程",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 5, 12, 5), 8));
            addCourseSettingsBtn.Margin = new Thickness(0, 0, 8, 6);
            addCourseSettingsBtn.Click += delegate
            {
                var draft = new CourseItem { DayOfWeek = 1, StartSection = 1, EndSection = 2 };
                if (MisImportDialog.OpenCourseEditorDialog(this, _controller.Data.Timetable, _controller.Config, draft, true))
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };

            var openMisDlgBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("从学校 MIS 导入",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 5, 12, 5), 8));
            openMisDlgBtn.Margin = new Thickness(0, 0, 8, 6);
            openMisDlgBtn.Click += delegate { _controller.OpenMisImportDialog(this); };

            var pinCourseStickyBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("贴桌面课表便签",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 5, 12, 5), 8));
            pinCourseStickyBtn.Margin = new Thickness(0, 0, 8, 6);
            pinCourseStickyBtn.Click += delegate { _controller.OpenOrFocusTimetableStickyNote(); };

            misBtnRow.Children.Add(openTabBtn);
            misBtnRow.Children.Add(addCourseSettingsBtn);
            misBtnRow.Children.Add(openMisDlgBtn);
            misBtnRow.Children.Add(pinCourseStickyBtn);
            misOptStack.Children.Add(misBtnRow);

            _showCoursesQuadBox = new CheckBox
            {
                Content = "四象限顶部显示今日课程",
                Margin = new Thickness(0, 2, 0, 2)
            };
            _showCoursesQuadBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.ShowTodayCoursesInQuadrants = _showCoursesQuadBox.IsChecked == true;
                _controller.ScheduleConfigSave();
                RefreshTaskViews();
            };
            misOptStack.Children.Add(_showCoursesQuadBox);
            _misOptionsPanel.Child = misOptStack;
            misStack.Children.Add(_misOptionsPanel);
            stack.Children.Add(misCard);

            // Card 4: Voice Quick Memo & Global Hotkeys
            var hkCard = CreateThemedCard("keyboard", "语音快捷备忘与全局快捷键");
            var hkStack = (StackPanel)hkCard.Child;

            _voiceEnabledBox = new CheckBox
            {
                Content = "启用语音快捷备忘（需已配置 AI）",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 6)
            };
            _voiceEnabledBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.VoiceMemoEnabled = _voiceEnabledBox.IsChecked == true;
                _controller.RefreshGlobalHotkeys();
                _controller.ScheduleConfigSave();
                UpdateHotkeyStatusLabel();
            };
            hkStack.Children.Add(_voiceEnabledBox);

            var voiceCfgRow = new WrapPanel { Margin = new Thickness(20, 0, 0, 8) };
            voiceCfgRow.Children.Add(MakeSettingLabel("触发方式："));
            _voiceModeCombo = new ComboBox { Width = 165, Margin = new Thickness(0, 0, 14, 4) };
            _voiceModeCombo.Items.Add(new ComboBoxItem { Content = "点按两次发送", Tag = "toggle" });
            _voiceModeCombo.Items.Add(new ComboBoxItem { Content = "长按松手直接发送", Tag = "hold" });
            _voiceModeCombo.SelectionChanged += delegate
            {
                if (_suppressSettingEvents) return;
                var sel = _voiceModeCombo.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null)
                {
                    _controller.Config.VoiceTriggerMode = sel.Tag.ToString();
                    _controller.ScheduleConfigSave();
                }
            };
            voiceCfgRow.Children.Add(_voiceModeCombo);

            _voiceAutoCommitBox = new CheckBox
            {
                Content = "解析后直接添加日程",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            };
            _voiceAutoCommitBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.VoiceAutoCommit = _voiceAutoCommitBox.IsChecked == true;
                _controller.ScheduleConfigSave();
            };
            voiceCfgRow.Children.Add(_voiceAutoCommitBox);
            hkStack.Children.Add(voiceCfgRow);

            _hotkeysBox = new CheckBox
            {
                Content = "启用全局快捷键",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 6)
            };
            _hotkeysBox.Click += delegate
            {
                if (_suppressSettingEvents) return;
                _controller.Config.HotkeysEnabled = _hotkeysBox.IsChecked == true;
                _controller.RefreshGlobalHotkeys();
                _controller.ScheduleConfigSave();
                UpdateHotkeyStatusLabel();
            };
            hkStack.Children.Add(_hotkeysBox);

            _refreshHotkeyPills.Clear();
            BuildHotkeyRecorderRow(hkStack, "语音备忘：", delegate { return _controller.Config.HotkeyVoiceMemo; }, delegate(string v) { _controller.Config.HotkeyVoiceMemo = v; });
            BuildHotkeyRecorderRow(hkStack, "新建日程：", delegate { return _controller.Config.HotkeyNewTask; }, delegate(string v) { _controller.Config.HotkeyNewTask = v; });
            BuildHotkeyRecorderRow(hkStack, "显隐全部：", delegate { return _controller.Config.HotkeyToggleAll; }, delegate(string v) { _controller.Config.HotkeyToggleAll = v; });
            BuildHotkeyRecorderRow(hkStack, "打开主面板：", delegate { return _controller.Config.HotkeyShowPanel; }, delegate(string v) { _controller.Config.HotkeyShowPanel = v; });
            BuildHotkeyRecorderRow(hkStack, "新建便签：", delegate { return _controller.Config.HotkeyNewSticky; }, delegate(string v) { _controller.Config.HotkeyNewSticky = v; });

            var hkFooter = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var resetHkBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("恢复默认快捷键",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 11.5, new Thickness(10, 4, 10, 4), 7));
            resetHkBtn.Click += delegate
            {
                _controller.Config.HotkeyNewTask = "Ctrl+Alt+N";
                _controller.Config.HotkeyToggleAll = "Ctrl+Alt+M";
                _controller.Config.HotkeyShowPanel = "Ctrl+Alt+P";
                _controller.Config.HotkeyNewSticky = "Ctrl+Alt+S";
                _controller.Config.HotkeyVoiceMemo = "Ctrl+Alt+V";
                for (int i = 0; i < _refreshHotkeyPills.Count; i++) _refreshHotkeyPills[i]();
                _controller.RefreshGlobalHotkeys();
                _controller.ScheduleConfigSave();
                UpdateHotkeyStatusLabel();
            };
            hkFooter.Children.Add(resetHkBtn);

            _hotkeyStatusText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            hkFooter.Children.Add(_hotkeyStatusText);
            hkStack.Children.Add(hkFooter);
            stack.Children.Add(hkCard);

            // Card 5: Storage & Version
            var dataCard = CreateThemedCard("folder", "版本与数据目录");
            var dataStack = (StackPanel)dataCard.Child;
            var versionTb = new TextBlock
            {
                Text = "当前版本：DesktopMemo " + AppMeta.VersionTag + " (" + AppMeta.Version + ")",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            };
            _themedLabels.Add(versionTb);
            dataStack.Children.Add(versionTb);

            var exeDirTb = new TextBlock
            {
                Text = "程序安装目录：" + AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'),
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4)
            };
            _themedLabels.Add(exeDirTb);
            dataStack.Children.Add(exeDirTb);

            var pathTb = new TextBlock
            {
                Text = "配置与数据目录：" + _controller.Storage.DataDirectory,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            _themedLabels.Add(pathTb);
            dataStack.Children.Add(pathTb);

            var dataBtns = new StackPanel { Orientation = Orientation.Horizontal };
            var openDirBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("打开数据目录",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 5, 12, 5), 8));
            openDirBtn.Margin = new Thickness(0, 0, 8, 0);
            openDirBtn.Click += delegate { _controller.OpenDataDirectory(); };

            var backupBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("立即备份 data.json",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 5, 12, 5), 8));
            backupBtn.Click += delegate
            {
                string path = _controller.Storage.CreateBackup();
                ThemePalette bp = ThemeService.GetPalette(_controller.Config.PanelTheme, 0.98);
                UiScaleMetrics bs = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);
                GlassControlStyles.ShowNoticeDialog(this, "便携备份完成", string.IsNullOrEmpty(path) ? "当前暂无可备份文件。" : "已创建备份：\n" + path, bp, bs, false);
            };
            dataBtns.Children.Add(openDirBtn);
            dataBtns.Children.Add(backupBtn);
            dataStack.Children.Add(dataBtns);
            stack.Children.Add(dataCard);

            _settingsView.Content = stack;
        }

        private void BuildHotkeyRecorderRow(StackPanel parent, string label, Func<string> getter, Action<string> setter)
        {
            var row = new DockPanel { Margin = new Thickness(20, 0, 0, 6) };
            var lbl = MakeSettingLabel(label);
            lbl.Width = 92;
            lbl.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(lbl, Dock.Left);
            row.Children.Add(lbl);

            var actionWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var keyBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton(getter(),
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 11.5, new Thickness(12, 3, 12, 3), 7));
            keyBtn.Focusable = true;
            keyBtn.MinWidth = 148;
            keyBtn.Margin = new Thickness(0, 0, 6, 0);

            var saveBtn = RegisterPrimaryBtn(GlassControlStyles.CreateGlassButton("保存",
                Brushes.Gray, Brushes.White, null, 11, new Thickness(9, 2, 9, 2), 6));
            saveBtn.Margin = new Thickness(0, 0, 4, 0);
            saveBtn.Visibility = Visibility.Collapsed;

            var clearBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("清空",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 11, new Thickness(8, 2, 8, 2), 6));
            clearBtn.Margin = new Thickness(0, 0, 4, 0);
            clearBtn.Visibility = Visibility.Collapsed;

            var cancelBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("取消",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 11, new Thickness(8, 2, 8, 2), 6));
            cancelBtn.Visibility = Visibility.Collapsed;

            bool isRecording = false;
            string pendingVal = getter() ?? "";

            Action refreshPill = delegate
            {
                string cur = getter() ?? "";
                keyBtn.Content = string.IsNullOrWhiteSpace(cur) ? "未设置（点击录制）" : cur;
                saveBtn.Visibility = Visibility.Collapsed;
                clearBtn.Visibility = Visibility.Collapsed;
                cancelBtn.Visibility = Visibility.Collapsed;
            };
            _refreshHotkeyPills.Add(refreshPill);

            Action<bool> finishRecording = delegate(bool commit)
            {
                if (!isRecording) return;
                isRecording = false;
                if (commit)
                {
                    setter(pendingVal ?? "");
                    _controller.ScheduleConfigSave();
                }
                _controller.ResumeGlobalHotkeys();
                refreshPill();
                UpdateHotkeyStatusLabel();
            };

            keyBtn.Click += delegate
            {
                if (isRecording) return;
                isRecording = true;
                pendingVal = getter() ?? "";
                _controller.PauseGlobalHotkeys();
                keyBtn.Content = "请按组合键 (Enter 保存)";
                saveBtn.Visibility = Visibility.Visible;
                clearBtn.Visibility = Visibility.Visible;
                cancelBtn.Visibility = Visibility.Visible;
                keyBtn.Focus();
            };

            keyBtn.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (!isRecording) return;
                if (e.Key == Key.Escape)
                {
                    finishRecording(false);
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Enter)
                {
                    finishRecording(true);
                    e.Handled = true;
                    return;
                }
                if ((e.Key == Key.Back || e.Key == Key.Delete) && Keyboard.Modifiers == ModifierKeys.None)
                {
                    pendingVal = "";
                    keyBtn.Content = "已清空（按 Enter 保存）";
                    e.Handled = true;
                    return;
                }

                Key realKey = e.Key == Key.System ? e.SystemKey : e.Key;
                string captured;
                if (Win32Native.FormatHotkeyFromWpf(Keyboard.Modifiers, realKey, out captured))
                {
                    pendingVal = captured;
                    keyBtn.Content = captured + "（Enter 保存）";
                }
                else
                {
                    var modsList = new List<string>();
                    if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) modsList.Add("Ctrl");
                    if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) modsList.Add("Alt");
                    if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) modsList.Add("Shift");
                    if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) modsList.Add("Win");
                    if (modsList.Count > 0)
                    {
                        keyBtn.Content = string.Join("+", modsList.ToArray()) + "+...";
                    }
                }
                e.Handled = true;
            };

            keyBtn.LostKeyboardFocus += delegate
            {
                if (isRecording) finishRecording(false);
            };
            saveBtn.Click += delegate { finishRecording(true); };
            cancelBtn.Click += delegate { finishRecording(false); };
            clearBtn.Click += delegate
            {
                pendingVal = "";
                keyBtn.Content = "已清空（Enter 保存）";
                keyBtn.Focus();
            };

            actionWrap.Children.Add(keyBtn);
            actionWrap.Children.Add(saveBtn);
            actionWrap.Children.Add(clearBtn);
            actionWrap.Children.Add(cancelBtn);
            row.Children.Add(actionWrap);
            parent.Children.Add(row);
            refreshPill();
        }

        private void UpdateHotkeyStatusLabel()
        {
            if (_hotkeyStatusText == null) return;
            if (!_controller.Config.HotkeysEnabled)
            {
                _hotkeyStatusText.Text = "全局快捷键已关闭";
                _hotkeyStatusText.Foreground = ThemeService.BrushFromHex("#64748B");
                return;
            }
            if (!string.IsNullOrEmpty(_controller.HotkeyWarningMessage))
            {
                _hotkeyStatusText.Text = _controller.HotkeyWarningMessage;
                _hotkeyStatusText.Foreground = ThemeService.BrushFromHex("#DC2626");
                return;
            }
            _hotkeyStatusText.Text = "全局快捷键已生效";
            _hotkeyStatusText.Foreground = ThemeService.BrushFromHex("#059669");
        }

        private void LoadSettingsInputs()
        {
            _suppressSettingEvents = true;
            try
            {
                AppConfig cfg = _controller.Config;
                if (_aiPresetCombo != null)
                {
                    for (int i = 0; i < _aiPresetCombo.Items.Count; i++)
                    {
                        var item = _aiPresetCombo.Items[i] as ComboBoxItem;
                        if (item != null && string.Equals(item.Tag as string, cfg.AiProviderPreset, StringComparison.Ordinal))
                        {
                            _aiPresetCombo.SelectedIndex = i;
                            break;
                        }
                    }
                }
                if (_aiBaseUrlBox != null) _aiBaseUrlBox.Text = cfg.AiBaseUrl ?? "";
                if (_aiKeyPasswordBox != null) _aiKeyPasswordBox.Password = cfg.AiApiKey ?? "";
                if (_aiKeyPlainBox != null) _aiKeyPlainBox.Text = cfg.AiApiKey ?? "";
                if (_aiModelBox != null) _aiModelBox.Text = cfg.AiModel ?? "";
                if (_aiCustomPromptBox != null) _aiCustomPromptBox.Text = cfg.AiCustomInstruction ?? "";
                if (_wxExportOutBox != null) _wxExportOutBox.Text = cfg.WeChatExportOutputDir ?? "";

                if (_misEnabledBox != null) _misEnabledBox.IsChecked = cfg.MisEnabled;
                if (_misOptionsPanel != null) _misOptionsPanel.Visibility = cfg.MisEnabled ? Visibility.Visible : Visibility.Collapsed;
                if (_showCoursesQuadBox != null) _showCoursesQuadBox.IsChecked = cfg.ShowTodayCoursesInQuadrants;
                if (_misSummaryText != null)
                {
                    TimetableData tt = _controller.Data != null ? _controller.Data.Timetable : null;
                    int curW = tt != null ? tt.GetWeekNumberForDate(DateTime.Now) : 0;
                    int cCount = tt != null && tt.Courses != null ? tt.Courses.Count : 0;
                    _misSummaryText.Text = cCount > 0
                        ? string.Format("当前第 {0} 周 · 已导入 {1} 门课程", curW >= 1 ? curW : 1, cCount)
                        : "尚未添加课程，可在「每周课表」中手动加课，或通过 MIS / 截图导入。";
                }

                if (_voiceEnabledBox != null) _voiceEnabledBox.IsChecked = cfg.VoiceMemoEnabled;
                if (_voiceModeCombo != null)
                {
                    _voiceModeCombo.SelectedIndex = string.Equals(cfg.VoiceTriggerMode, "hold", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                }
                if (_voiceAutoCommitBox != null) _voiceAutoCommitBox.IsChecked = cfg.VoiceAutoCommit;
                for (int i = 0; i < _refreshHotkeyPills.Count; i++) _refreshHotkeyPills[i]();
                UpdateHotkeyStatusLabel();

                if (_showInTaskbarBox != null) _showInTaskbarBox.IsChecked = cfg.ShowMainWindowInTaskbar;
                if (_slashAnimBox != null) _slashAnimBox.IsChecked = cfg.EnableSlashAnimation;

                bool regAuto = Win32Native.IsAutoStartEnabled();
                if (_autoStartBox != null) _autoStartBox.IsChecked = regAuto;
                if (_autoStartStatusText != null)
                {
                    _autoStartStatusText.Text = regAuto ? "已开启开机自动启动" : "";
                    _autoStartStatusText.Foreground = ThemeService.BrushFromHex(regAuto ? "#059669" : "#64748B");
                }

                if (_hotkeysBox != null) _hotkeysBox.IsChecked = cfg.HotkeysEnabled;
                if (_soundBox != null) _soundBox.IsChecked = cfg.ReminderSoundEnabled;

                string normTheme = ThemeService.NormalizeThemeKey(cfg.PanelTheme);
                if (_panelThemeCombo != null)
                {
                    for (int i = 0; i < _panelThemeCombo.Items.Count; i++)
                    {
                        var item = _panelThemeCombo.Items[i] as ComboBoxItem;
                        if (item != null && string.Equals(item.Tag as string, normTheme, StringComparison.Ordinal))
                        {
                            _panelThemeCombo.SelectedIndex = i;
                            break;
                        }
                    }
                }
                if (_uiScaleCombo != null)
                {
                    for (int i = 0; i < _uiScaleCombo.Items.Count; i++)
                    {
                        var item = _uiScaleCombo.Items[i] as ComboBoxItem;
                        if (item != null && string.Equals(item.Tag as string, cfg.UiScale, StringComparison.Ordinal))
                        {
                            _uiScaleCombo.SelectedIndex = i;
                            break;
                        }
                    }
                }

                if (_panelFontSlider != null) _panelFontSlider.Value = cfg.PanelFontSize;
                if (_panelFontText != null) _panelFontText.Text = string.Format("全局字号({0}px)：", (int)cfg.PanelFontSize);
                if (_panelOpacitySlider != null) _panelOpacitySlider.Value = cfg.PanelOpacity;
                if (_panelOpacityText != null) _panelOpacityText.Text = string.Format("窗口不透明度({0}%)：", (int)Math.Round(cfg.PanelOpacity * 100));

                if (_autoCheckUpdatesBox != null) _autoCheckUpdatesBox.IsChecked = cfg.AutoCheckUpdates;
                bool hasCloudLogin = !string.IsNullOrWhiteSpace(cfg.CloudAuthToken) && !string.IsNullOrWhiteSpace(cfg.CloudUserEmail);
                if (_cloudLoginRow != null) _cloudLoginRow.Visibility = hasCloudLogin ? Visibility.Collapsed : Visibility.Visible;
                if (_cloudLoggedInPanel != null) _cloudLoggedInPanel.Visibility = hasCloudLogin ? Visibility.Visible : Visibility.Collapsed;
                if (_cloudWxLoginBtn != null) _cloudWxLoginBtn.Visibility = Visibility.Collapsed;
                if (_cloudWxManageBtn != null) _cloudWxManageBtn.Visibility = cfg.CloudWeChatBound ? Visibility.Visible : Visibility.Collapsed;
                if (_cloudAccountInfoText != null && hasCloudLogin)
                {
                    string nick = string.IsNullOrWhiteSpace(cfg.CloudUserNickname) ? cfg.CloudUserEmail : cfg.CloudUserNickname;
                    string lastSync = string.IsNullOrWhiteSpace(cfg.CloudLastSyncIso) ? "已就绪" : cfg.CloudLastSyncIso;
                    _cloudAccountInfoText.Text = string.Format("已登录：{0} ({1}) · 云同步已开启 (gyer.top) · 上次同步：{2}", nick, cfg.CloudUserEmail, lastSync);
                }
                _settingsInputsDirty = false;
            }
            finally
            {
                _suppressSettingEvents = false;
            }
        }
    }
}
