using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using WpfBrush = System.Windows.Media.Brush;

namespace DesktopMemo
{
    public partial class DashboardWindow : Window
    {
        private readonly TrayAndAppController _controller;

        private bool _isInitializing = true;
        private bool _isAdjustingZ = false;
        private bool _suppressSettingEvents = false;
        private int _activeTabIndex = 0; // 0=Tasks, 1=Timetable, 2=Stickies, 3=Parcels, 4=AI, 5=Settings
        private int _tasksSubMode = 0; // 0=Quadrants, 1=Schedule List
        private string _appliedThemeKey;
        private string _appliedControlStyleKey;
        private string _appliedPinMode;
        private bool _appliedTaskbarMode;
        private string _lastLightThemeKey = "claude_warm";
        private bool _isImeComposing = false;
        private DispatcherTimer _fontApplyTimer;
        private DispatcherTimer _opacityRefreshTimer;
        private bool _isDraggingFontSlider = false;
        private bool _isDraggingOpacitySlider = false;
        private bool _scheduleDirty = true;
        private bool _timetableDirty = true;
        private bool _stickiesDirty = true;
        private bool _parcelsDirty = true;
        private bool _timetableThemeDirty = true;
        private bool _stickiesThemeDirty = true;
        private bool _aiThemeDirty = true;
        private bool _drawerThemeDirty = false;

        public bool IsImeComposing { get { return _isImeComposing; } }
        public int ActiveTabIndex { get { return _activeTabIndex; } }

        // Shell chrome
        private Border _shadowBackdrop;
        private Border _outerCard;
        private Grid _outerContentHost;
        private Grid _shellGrid;
        private Grid _themeTransitionOverlay;
        private Border _undoPillBorder;
        private TextBlock _undoPillText;
        private Button _undoPillActionBtn;
        private Button _undoPillCloseBtn;
        private DispatcherTimer _undoPillTimer;
        private ColumnDefinition _sidebarCol;
        private Border _sidebarBorder;
        private Border _sidebarBrandHeader;
        private StackPanel _sidebarBrandTextWrap;
        private FrameworkElement _sidebarLogoIcon;
        private TextBlock _sidebarBrandTitle;
        private Border _sidebarVersionBadge;
        private TextBlock _sidebarVersionText;
        private Button _sidebarCollapseBtn;
        private Border _sidebarFooterDivider;
        private Border _sidebarActiveBar;

        // Navigation items (0..4 main, 5 settings)
        private static readonly string[] NavTitles = new string[] { "待办", "每周课表", "桌面便签", "取件盒", "AI 助手", "偏好设置" };
        private static readonly string[] NavIconKeys = new string[] { "quadrants", "calendar", "sticky", "package", "sparkles", "settings" };
        private readonly Button[] _navTabButtons = new Button[6];
        private readonly FrameworkElement[] _navIcons = new FrameworkElement[6];
        private readonly TextBlock[] _navLabels = new TextBlock[6];
        private readonly Border[] _navCountBadges = new Border[6];
        private readonly TextBlock[] _navCountTexts = new TextBlock[6];
        private readonly int[] _navLastCounts = new int[] { -1, -1, -1, -1, -1, -1 };

        // Sidebar footer controls
        private StackPanel _sidebarUtilRow;
        private Button _themeToggleBtn;
        private Button _displayModeCycleBtn;
        private Button _sidebarAccountBtn;
        private CloudAccountDialog _accountPopover;
        private DateTime _accountPopoverClosedUtc = DateTime.MinValue;
        private Grid _accountAvatarHost;
        private Border _accountAvatarBorder;
        private TextBlock _accountAvatarText;
        private StackPanel _accountTextStack;
        private TextBlock _accountNameText;
        private TextBlock _accountSubText;
        private Ellipse _accountStatusDot;

        // Right workspace topbar (46px single-row)
        private Border _headerBar;
        private TextBlock _headerTitleText;
        private TextBlock _headerSummaryText;

        // Contextual controls for Tasks tab
        private StackPanel _headerTasksContext;
        private Border _tasksSubSwitchBorder;
        private Button _tasksSubQuadBtn;
        private Button _tasksSubListBtn;
        private Button _undoAiBtn;
        private Button _aiSortBtn;
        private Button _headerNewTaskBtn;

        // Persistent right window controls
        private Button _syncNowBtn;
        private Button _guideBtn;
        private Button _pinBtn;
        private Button _lockBtn;
        private Button _hideBtn;

        private Grid _mainContentGrid;
        private TextBlock _aiStatusBanner;

        // Root views
        private Grid _tasksView;
        private Grid _timetableView;
        private Grid _stickiesView;
        private Grid _parcelsView;
        private ScrollViewer _aiView;
        private ScrollViewer _settingsView;

        // Tracked themed buttons across subviews
        private readonly List<Button> _themedSecondaryButtons = new List<Button>();
        private readonly List<Button> _themedPrimaryButtons = new List<Button>();
        private readonly List<Border> _themedCards = new List<Border>();
        private readonly List<TextBlock> _themedCardTitles = new List<TextBlock>();
        private readonly List<TextBlock> _themedLabels = new List<TextBlock>();

        public DashboardWindow(TrayAndAppController controller)
        {
            _controller = controller;
            AppConfig cfg = _controller.Config;

            string normInit = ThemeService.NormalizeThemeKey(cfg.PanelTheme);
            if (!ThemeService.GetPalette(normInit, 1.0).IsDark)
            {
                _lastLightThemeKey = normInit;
            }

            Title = "桌面备忘录 " + AppMeta.VersionTag;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = cfg.ShowMainWindowInTaskbar;
            MinWidth = 640;
            MinHeight = 460;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

            IsVisibleChanged += delegate
            {
                if (!IsVisible && _accountPopover != null)
                {
                    _accountPopover.CloseImmediate();
                    _accountPopover = null;
                }
            };

            double left = cfg.PanelLeft;
            double top = cfg.PanelTop;
            double width = cfg.PanelWidth >= 640 ? cfg.PanelWidth : 980;
            double height = cfg.PanelHeight >= 460 ? cfg.PanelHeight : 660;
            Win32Native.ClampWindowToScreens(ref left, ref top, width, height);

            Left = left;
            Top = top;
            Width = width;
            Height = height;

            _fontApplyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            _fontApplyTimer.Tick += delegate
            {
                _fontApplyTimer.Stop();
                if (!_isDraggingFontSlider)
                {
                    _controller.ApplyAppearanceToAllWindows();
                }
            };
            _opacityRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            _opacityRefreshTimer.Tick += delegate
            {
                _opacityRefreshTimer.Stop();
                if (!_isDraggingOpacitySlider)
                {
                    RefreshTaskViews();
                    RefreshStickiesManagerView();
                }
            };
            Closed += delegate
            {
                if (_fontApplyTimer != null) _fontApplyTimer.Stop();
                if (_opacityRefreshTimer != null) _opacityRefreshTimer.Stop();
                if (_ttAutoScrollTimer != null) _ttAutoScrollTimer.Stop();
                if (_undoPillTimer != null) _undoPillTimer.Stop();
                _controller.UndoAvailable -= OnControllerUndoAvailable;
            };

            BuildUi();
            _controller.UndoAvailable += OnControllerUndoAvailable;
            ApplyThemeAndRefreshAll();

            SourceInitialized += OnSourceInitialized;
            LocationChanged += OnGeometryChanged;
            SizeChanged += OnGeometryChanged;
            TextCompositionManager.AddPreviewTextInputStartHandler(this, delegate { _isImeComposing = true; });
            TextCompositionManager.AddPreviewTextInputUpdateHandler(this, delegate(object s, TextCompositionEventArgs e)
            {
                _isImeComposing = (e.TextComposition != null && !string.IsNullOrEmpty(e.TextComposition.CompositionText));
            });
            TextCompositionManager.AddPreviewTextInputHandler(this, delegate { _isImeComposing = false; });
            Deactivated += delegate
            {
                _isImeComposing = false;
                if (_ttDraggingCourse != null) FinishTimetableCardDrag(false);
                if (_taskDragging != null) FinishTaskQuadrantDrag(false);
            };
            PreviewKeyDown += OnDashboardPreviewKeyDown;
            _isInitializing = false;
        }

        private void OnDashboardPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                _isImeComposing = false;
                if (_taskDragging != null)
                {
                    FinishTaskQuadrantDrag(false);
                    e.Handled = true;
                    return;
                }
                if (_ttDraggingCourse != null)
                {
                    FinishTimetableCardDrag(false);
                    e.Handled = true;
                    return;
                }
                if (_taskDetailDrawer != null && _taskDetailDrawer.IsOpen)
                {
                    _taskDetailDrawer.CloseDrawer(true);
                    e.Handled = true;
                    return;
                }
                return;
            }

            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                bool inTextInput = (Keyboard.FocusedElement is TextBox) || (Keyboard.FocusedElement is PasswordBox);
                if (e.Key == Key.N)
                {
                    SwitchTab(0);
                    if (_quickTitleBox != null) _quickTitleBox.Focus();
                    e.Handled = true;
                }
                else if (e.Key == Key.K)
                {
                    SwitchTab(0);
                    SetTasksSubMode(1);
                    if (_searchBox != null)
                    {
                        _searchBox.Focus();
                        _searchBox.SelectAll();
                    }
                    e.Handled = true;
                }
                else if (e.Key == Key.Z && !inTextInput && _controller.CanUndoLastAction)
                {
                    _controller.UndoLastAction();
                    e.Handled = true;
                }
                else if (e.Key == Key.Space)
                {
                    _controller.OpenSpotlightCaptureWindow();
                    e.Handled = true;
                }
                else if (e.Key == Key.D1) { SwitchTab(0); e.Handled = true; }
                else if (e.Key == Key.D2) { if (_controller.Config.MisEnabled) SwitchTab(1); e.Handled = true; }
                else if (e.Key == Key.D3) { SwitchTab(2); e.Handled = true; }
                else if (e.Key == Key.D4) { SwitchTab(3); e.Handled = true; }
                else if (e.Key == Key.D5) { SwitchTab(4); e.Handled = true; }
                else if (e.Key == Key.OemComma) { SwitchTab(5); e.Handled = true; }
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            HwndSource src = PresentationSource.FromVisual(this) as HwndSource;
            if (src != null)
            {
                src.AddHook(WndProcHook);
            }
            _appliedPinMode = null;
            ApplyPinModeNow();
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            AppConfig cfg = _controller.Config;
            return Win32Native.HandleDesktopAndResizeMessages(
                this, hwnd, msg, wParam, lParam,
                cfg.PanelPinMode, cfg.PanelLocked, false, _isAdjustingZ, 10.0, ref handled);
        }

        public void ApplyPinModeNow()
        {
            AppConfig cfg = _controller.Config;
            Win32Native.ApplyPinMode(this, cfg.PanelPinMode, cfg.ShowMainWindowInTaskbar, ref _isAdjustingZ);
            _appliedPinMode = cfg.PanelPinMode;
            _appliedTaskbarMode = cfg.ShowMainWindowInTaskbar;
            UpdateHeaderButtons();
        }

        public void EnsurePinModeApplied()
        {
            AppConfig cfg = _controller.Config;
            if (!string.Equals(_appliedPinMode, cfg.PanelPinMode, StringComparison.Ordinal)
                || _appliedTaskbarMode != cfg.ShowMainWindowInTaskbar)
            {
                ApplyPinModeNow();
            }
            else
            {
                UpdateHeaderButtons();
            }
        }

        private void OnGeometryChanged(object sender, EventArgs e)
        {
            if (_isInitializing) return;
            AppConfig cfg = _controller.Config;
            cfg.PanelLeft = Left;
            cfg.PanelTop = Top;
            if (ActualWidth >= 640 && ActualHeight >= 460)
            {
                cfg.PanelWidth = Width;
                cfg.PanelHeight = Height;
            }
            _controller.ScheduleConfigSave();
        }

        private void BuildUi()
        {
            var shadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = 3,
                Opacity = 0.16
            };
            shadow.Freeze();

            _shadowBackdrop = new Border
            {
                CornerRadius = new CornerRadius(14),
                CacheMode = new BitmapCache { EnableClearType = false },
                Effect = shadow,
                IsHitTestVisible = false
            };

            _outerCard = new Border
            {
                Margin = new Thickness(0),
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };

            var shellGrid = new Grid();
            _shellGrid = shellGrid;
            _sidebarCol = new ColumnDefinition { Width = GridLength.Auto };
            shellGrid.ColumnDefinitions.Add(_sidebarCol);
            shellGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            BuildSidebar(shellGrid);

            var rightDock = new DockPanel();
            BuildTopbar(rightDock);

            _mainContentGrid = new Grid { Margin = new Thickness(14, 12, 14, 12) };
            _mainContentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // AI status banner
            _mainContentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Active view

            _aiStatusBanner = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(2, 0, 2, 8),
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetRow(_aiStatusBanner, 0);
            _mainContentGrid.Children.Add(_aiStatusBanner);

            BuildTasksView();
            BuildTimetableView();
            BuildStickiesView();
            BuildParcelsView();
            BuildAiView();
            BuildSettingsView();

            Grid.SetRow(_tasksView, 1);
            Grid.SetRow(_timetableView, 1);
            Grid.SetRow(_stickiesView, 1);
            Grid.SetRow(_parcelsView, 1);
            Grid.SetRow(_aiView, 1);
            Grid.SetRow(_settingsView, 1);

            _mainContentGrid.Children.Add(_tasksView);
            _mainContentGrid.Children.Add(_timetableView);
            _mainContentGrid.Children.Add(_stickiesView);
            _mainContentGrid.Children.Add(_parcelsView);
            _mainContentGrid.Children.Add(_aiView);
            _mainContentGrid.Children.Add(_settingsView);

            rightDock.Children.Add(_mainContentGrid);
            Grid.SetColumn(rightDock, 1);
            shellGrid.Children.Add(rightDock);

            _outerContentHost = new Grid { ClipToBounds = true };
            _outerContentHost.SizeChanged += delegate
            {
                double w = _outerContentHost.ActualWidth;
                double h = _outerContentHost.ActualHeight;
                if (w > 1 && h > 1)
                {
                    _outerContentHost.Clip = new RectangleGeometry(new Rect(0, 0, w, h), 13.5, 13.5);
                }
            };
            _themeTransitionOverlay = new Grid
            {
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            Panel.SetZIndex(_themeTransitionOverlay, 999);

            // In-window floating Undo Pill (bottom-center)
            _undoPillBorder = new Border
            {
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(14, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 16),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 18,
                    ShadowDepth = 4,
                    Opacity = 0.28
                }
            };
            var pillRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _undoPillText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            _undoPillActionBtn = GlassControlStyles.CreateGlassButton(
                "撤销 (Ctrl+Z)", Brushes.Gray, Brushes.White, null, 11.5, new Thickness(10, 3.5, 10, 3.5), 12);
            _undoPillActionBtn.FontWeight = FontWeights.SemiBold;
            _undoPillActionBtn.Margin = new Thickness(0, 0, 4, 0);
            _undoPillActionBtn.Click += delegate { _controller.UndoLastAction(); };

            _undoPillCloseBtn = GlassControlStyles.CreateIconButton(
                Icons.Make("close", 12, Brushes.White), Brushes.Transparent, Brushes.White, null, new Thickness(5, 3, 5, 3), 10);
            _undoPillCloseBtn.Click += delegate { HideInWindowUndoPill(); };

            pillRow.Children.Add(_undoPillText);
            pillRow.Children.Add(_undoPillActionBtn);
            pillRow.Children.Add(_undoPillCloseBtn);
            _undoPillBorder.Child = pillRow;
            Panel.SetZIndex(_undoPillBorder, 900);

            _undoPillTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            _undoPillTimer.Tick += delegate
            {
                _undoPillTimer.Stop();
                HideInWindowUndoPill();
            };

            _outerContentHost.Children.Add(shellGrid);
            _outerContentHost.Children.Add(_undoPillBorder);
            _outerContentHost.Children.Add(_themeTransitionOverlay);

            _outerCard.Child = _outerContentHost;
            var rootHost = new Grid
            {
                Margin = new Thickness(7),
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
            };
            rootHost.Children.Add(_shadowBackdrop);
            rootHost.Children.Add(_outerCard);
            Content = rootHost;
        }

        private void BuildSidebar(Grid shellGrid)
        {
            _sidebarBorder = new Border
            {
                Width = _controller.Config.SidebarCollapsed ? 58.0 : 200.0,
                ClipToBounds = true,
                BorderThickness = new Thickness(0, 0, 1, 0),
                CornerRadius = new CornerRadius(14, 0, 0, 14)
            };

            var sbDock = new DockPanel();

            // Brand header (Height = 46 to align with topbar)
            _sidebarBrandHeader = new Border
            {
                Height = 46,
                Padding = new Thickness(12, 0, 8, 0),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            _sidebarBrandHeader.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed && !_controller.Config.PanelLocked)
                {
                    try { DragMove(); } catch { }
                }
            };

            var brandGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
            brandGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            brandGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _sidebarCollapseBtn = GlassControlStyles.CreateIconButton(
                Icons.Make("sidebar_toggle", 15, Brushes.Gray),
                Brushes.Transparent, Brushes.Gray, null, new Thickness(5, 5, 5, 5), 6);
            _sidebarCollapseBtn.ToolTip = "展开 / 折叠侧边栏";
            _sidebarCollapseBtn.VerticalAlignment = VerticalAlignment.Center;
            _sidebarCollapseBtn.Click += delegate { ToggleSidebarCollapsed(); };
            Grid.SetColumn(_sidebarCollapseBtn, 1);
            brandGrid.Children.Add(_sidebarCollapseBtn);

            _sidebarBrandTextWrap = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _sidebarLogoIcon = Icons.Make("logo", 18, ThemeService.BrushFromHex("#C96442"), 1.9);
            _sidebarLogoIcon.Margin = new Thickness(0, 0, 7, 0);
            _sidebarBrandTextWrap.Children.Add(_sidebarLogoIcon);

            _sidebarBrandTitle = new TextBlock
            {
                Text = "DesktopMemo",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _sidebarBrandTextWrap.Children.Add(_sidebarBrandTitle);

            _sidebarVersionText = new TextBlock
            {
                Text = AppMeta.VersionTag,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold
            };
            _sidebarVersionBadge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 1, 4, 1),
                Margin = new Thickness(5, 1, 0, 0),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Child = _sidebarVersionText
            };
            _sidebarBrandTextWrap.Children.Add(_sidebarVersionBadge);

            Grid.SetColumn(_sidebarBrandTextWrap, 0);
            brandGrid.Children.Add(_sidebarBrandTextWrap);
            _sidebarBrandHeader.Child = brandGrid;
            DockPanel.SetDock(_sidebarBrandHeader, Dock.Top);
            sbDock.Children.Add(_sidebarBrandHeader);

            // Footer area
            var footerStack = new StackPanel { Margin = new Thickness(8, 6, 8, 10) };
            _sidebarFooterDivider = new Border { Height = 1, Margin = new Thickness(2, 0, 2, 6) };
            footerStack.Children.Add(_sidebarFooterDivider);

            // Nav item 5: Preferences / Settings
            _navTabButtons[5] = CreateSidebarNavButton(5);
            footerStack.Children.Add(_navTabButtons[5]);

            // Utility row: Theme toggle orb + Display mode cycle
            _sidebarUtilRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 4, 0, 6),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _themeToggleBtn = GlassControlStyles.CreateIconButton(
                Icons.Make("moon", 15, Brushes.Gray),
                Brushes.Transparent, Brushes.Gray, Brushes.Gray, new Thickness(7, 6, 7, 6), 8);
            _themeToggleBtn.Margin = new Thickness(0, 0, 6, 0);
            _themeToggleBtn.ToolTip = "切换深色 / 浅色主题";
            _themeToggleBtn.Click += delegate { ToggleLightDarkTheme(); };

            _displayModeCycleBtn = GlassControlStyles.CreateIconButton(
                Icons.Make("layers", 15, Brushes.Gray),
                Brushes.Transparent, Brushes.Gray, Brushes.Gray, new Thickness(8, 6, 8, 6), 8);
            _displayModeCycleBtn.ToolTip = "切换显示模式：大面板 / 独立便签 / 混合共存";
            _displayModeCycleBtn.Click += delegate { CycleDisplayMode(); };

            _sidebarUtilRow.Children.Add(_themeToggleBtn);
            _sidebarUtilRow.Children.Add(_displayModeCycleBtn);
            footerStack.Children.Add(_sidebarUtilRow);

            // Cloud Account Card
            _sidebarAccountBtn = new Button
            {
                Cursor = Cursors.Hand,
                Focusable = false,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 6, 8, 6),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            var accTpl = new ControlTemplate(typeof(Button));
            var accBd = new FrameworkElementFactory(typeof(Border));
            accBd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            accBd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            accBd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            accBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            accBd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var accCp = new FrameworkElementFactory(typeof(ContentPresenter));
            accCp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            accCp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            accBd.AppendChild(accCp);
            accTpl.VisualTree = accBd;
            var accHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            accHover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            accTpl.Triggers.Add(accHover);
            _sidebarAccountBtn.Template = accTpl;
            SpringAnimationHelper.AttachSpringPress(_sidebarAccountBtn);

            var accGrid = new Grid();
            accGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            accGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _accountAvatarHost = new Grid { Width = 28, Height = 28 };
            _accountAvatarBorder = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _accountAvatarText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _accountAvatarBorder.Child = _accountAvatarText;
            _accountAvatarHost.Children.Add(_accountAvatarBorder);

            _accountStatusDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                StrokeThickness = 1.4,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -1, -1)
            };
            _accountAvatarHost.Children.Add(_accountStatusDot);
            Grid.SetColumn(_accountAvatarHost, 0);
            accGrid.Children.Add(_accountAvatarHost);

            _accountTextStack = new StackPanel
            {
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _accountNameText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _accountSubText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _accountTextStack.Children.Add(_accountNameText);
            _accountTextStack.Children.Add(_accountSubText);
            Grid.SetColumn(_accountTextStack, 1);
            accGrid.Children.Add(_accountTextStack);

            _sidebarAccountBtn.Content = accGrid;
            _sidebarAccountBtn.Click += delegate
            {
                OpenOrToggleAccountPopover(false, true);
            };
            footerStack.Children.Add(_sidebarAccountBtn);

            DockPanel.SetDock(footerStack, Dock.Bottom);
            sbDock.Children.Add(footerStack);

            // Core 5 navigation items with smooth sliding vertical accent bar
            var navHost = new Grid { Margin = new Thickness(8, 10, 8, 8) };
            var navStack = new StackPanel();
            for (int i = 0; i < 5; i++)
            {
                _navTabButtons[i] = CreateSidebarNavButton(i);
                if (i == 1 && !_controller.Config.MisEnabled)
                {
                    _navTabButtons[i].Visibility = Visibility.Collapsed;
                }
                navStack.Children.Add(_navTabButtons[i]);
            }
            _sidebarActiveBar = new Border
            {
                Width = 3,
                Height = 18,
                CornerRadius = new CornerRadius(1.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, 0, 0, 0),
                IsHitTestVisible = false
            };
            navHost.Children.Add(navStack);
            navHost.Children.Add(_sidebarActiveBar);
            sbDock.Children.Add(navHost);

            _sidebarBorder.Child = sbDock;
            Grid.SetColumn(_sidebarBorder, 0);
            shellGrid.Children.Add(_sidebarBorder);
        }

        private Button CreateSidebarNavButton(int idx)
        {
            var btn = new Button
            {
                Cursor = Cursors.Hand,
                Focusable = false,
                Margin = new Thickness(0, 0, 0, 3),
                Padding = new Thickness(10, 7.5, 10, 7.5),
                Height = 34,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ToolTip = NavTitles[idx]
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var ic = Icons.Make(NavIconKeys[idx], 15.5, Brushes.Gray);
            ic.Margin = new Thickness(0, 0, 9, 0);
            Grid.SetColumn(ic, 0);
            row.Children.Add(ic);
            _navIcons[idx] = ic;

            var lbl = new TextBlock
            {
                Text = NavTitles[idx],
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(lbl, 1);
            row.Children.Add(lbl);
            _navLabels[idx] = lbl;

            var tb = new TextBlock
            {
                Text = "0",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            };
            var badge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Child = tb
            };
            Grid.SetColumn(badge, 2);
            row.Children.Add(badge);
            _navCountBadges[idx] = badge;
            _navCountTexts[idx] = tb;

            btn.Content = row;

            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            var hov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hov.Setters.Add(new Setter(UIElement.OpacityProperty, 0.86));
            tpl.Triggers.Add(hov);
            btn.Template = tpl;
            SpringAnimationHelper.AttachSpringPress(btn);

            int capIdx = idx;
            btn.Click += delegate { SwitchTab(capIdx); };
            return btn;
        }

        private void BuildTopbar(DockPanel rightDock)
        {
            _headerBar = new Border
            {
                Height = 46,
                Padding = new Thickness(16, 0, 10, 0),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            _headerBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed && !_controller.Config.PanelLocked)
                {
                    try { DragMove(); } catch { }
                }
            };

            var topGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _headerTitleText = new TextBlock
            {
                Text = NavTitles[0],
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _headerSummaryText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                Margin = new Thickness(10, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            leftStack.Children.Add(_headerTitleText);
            leftStack.Children.Add(_headerSummaryText);
            Grid.SetColumn(leftStack, 0);
            topGrid.Children.Add(leftStack);

            var rightStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            // Contextual controls for Tasks tab
            _headerTasksContext = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };

            _tasksSubSwitchBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(2),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var subRow = new StackPanel { Orientation = Orientation.Horizontal };
            _tasksSubQuadBtn = GlassControlStyles.CreateGlassButton("四象限", Brushes.Transparent, Brushes.Black, null, 11.5, new Thickness(9, 3, 9, 3), 6);
            _tasksSubQuadBtn.Click += delegate { SetTasksSubMode(0); };
            _tasksSubListBtn = GlassControlStyles.CreateGlassButton("日程列表", Brushes.Transparent, Brushes.Black, null, 11.5, new Thickness(9, 3, 9, 3), 6);
            _tasksSubListBtn.Click += delegate { SetTasksSubMode(1); };
            subRow.Children.Add(_tasksSubQuadBtn);
            subRow.Children.Add(_tasksSubListBtn);
            _tasksSubSwitchBorder.Child = subRow;
            _headerTasksContext.Children.Add(_tasksSubSwitchBorder);

            _undoAiBtn = GlassControlStyles.CreateIconButton(
                new TextBlock { Text = "撤销" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(8, 4, 8, 4), 7);
            _undoAiBtn.Margin = new Thickness(0, 0, 5, 0);
            _undoAiBtn.Visibility = Visibility.Collapsed;
            _undoAiBtn.ToolTip = "撤销上一次 AI 排序";
            _undoAiBtn.Click += delegate { _controller.UndoLastAiSort(); };
            _headerTasksContext.Children.Add(_undoAiBtn);

            _aiSortBtn = GlassControlStyles.CreateIconButton(
                new TextBlock { Text = "AI 排序" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(9, 4, 9, 4), 7);
            _aiSortBtn.Margin = new Thickness(0, 0, 5, 0);
            _aiSortBtn.ToolTip = "使用 AI 对未完成待办进行四象限评估排序";
            _aiSortBtn.Click += OnAiSortClicked;
            _headerTasksContext.Children.Add(_aiSortBtn);

            _headerNewTaskBtn = GlassControlStyles.CreateIconButton(
                new TextBlock { Text = "新建" }, Brushes.Transparent, Brushes.White, null, new Thickness(10, 4, 11, 4), 7);
            _headerNewTaskBtn.ToolTip = "新建待办或日程详情";
            _headerNewTaskBtn.Click += delegate { _controller.OpenNewTaskDialog(new MemoTask { Quadrant = 1 }, this); };
            _headerTasksContext.Children.Add(_headerNewTaskBtn);

            rightStack.Children.Add(_headerTasksContext);

            // Subtle vertical separator
            var winCtrl = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _syncNowBtn = MakeTopIconBtn("sync", "立即双向同步云端数据", async delegate
            {
                _aiStatusBanner.Text = "正在同步云端数据...";
                _aiStatusBanner.Foreground = ThemeService.GetPalette(_controller.Config.PanelTheme, 1.0).TextSecondary;
                _aiStatusBanner.Visibility = Visibility.Visible;
                string msg = await _controller.CloudSyncNowAsync(true);
                _aiStatusBanner.Text = msg;
                LoadSettingsInputs();
            });
            _guideBtn = MakeTopIconBtn("help", "查看新手引导与快捷键说明", delegate { _controller.OpenOnboardingDialog(); });
            _pinBtn = MakeTopIconBtn("pin", "切换：贴在桌面 / 置顶悬浮 / 普通窗口", delegate
            {
                _controller.Config.PanelPinMode = Win32Native.CyclePinMode(_controller.Config.PanelPinMode);
                ApplyPinModeNow();
                _controller.ScheduleConfigSave();
            });
            _lockBtn = MakeTopIconBtn("unlock", "锁定/解锁主面板位置与大小", delegate
            {
                _controller.Config.PanelLocked = !_controller.Config.PanelLocked;
                UpdateHeaderButtons();
                _controller.ScheduleConfigSave();
            });
            _hideBtn = MakeTopIconBtn("minus", "隐藏到系统托盘", delegate { _controller.HideDashboardWindow(); });

            winCtrl.Children.Add(_syncNowBtn);
            winCtrl.Children.Add(_guideBtn);
            winCtrl.Children.Add(_pinBtn);
            winCtrl.Children.Add(_lockBtn);
            winCtrl.Children.Add(_hideBtn);
            rightStack.Children.Add(winCtrl);

            Grid.SetColumn(rightStack, 1);
            topGrid.Children.Add(rightStack);
            _headerBar.Child = topGrid;

            DockPanel.SetDock(_headerBar, Dock.Top);
            rightDock.Children.Add(_headerBar);
        }

        private static Button MakeTopIconBtn(string iconKey, string tooltip, Action onClick)
        {
            var b = GlassControlStyles.CreateIconButton(
                Icons.Make(iconKey, 15, Brushes.Gray),
                Brushes.Transparent, Brushes.Gray, null, new Thickness(6, 5, 6, 5), 7);
            b.Width = 28;
            b.Height = 28;
            b.Margin = new Thickness(1, 0, 1, 0);
            b.ToolTip = tooltip;
            b.Click += delegate { onClick(); };
            return b;
        }

        public void ToggleSidebarCollapsed()
        {
            _controller.Config.SidebarCollapsed = !_controller.Config.SidebarCollapsed;
            _controller.ScheduleConfigSave();
            ApplySidebarVisualState(true);
        }

        private void ApplySidebarVisualState()
        {
            ApplySidebarVisualState(false);
        }

        private void ApplySidebarVisualState(bool animate)
        {
            bool collapsed = _controller.Config.SidebarCollapsed;
            double targetW = collapsed ? 58.0 : 200.0;
            if (_sidebarBorder != null)
            {
                if (animate && IsLoaded && IsVisible)
                {
                    var widthAnim = new DoubleAnimation(targetW, new Duration(TimeSpan.FromMilliseconds(170)))
                    {
                        EasingFunction = SpringAnimationHelper.CreateIosFluid()
                    };
                    Timeline.SetDesiredFrameRate(widthAnim, SpringAnimationHelper.TargetFrameRate);
                    _sidebarBorder.BeginAnimation(FrameworkElement.WidthProperty, widthAnim);
                }
                else
                {
                    _sidebarBorder.BeginAnimation(FrameworkElement.WidthProperty, null);
                    _sidebarBorder.Width = targetW;
                }
            }
            if (_sidebarBrandTextWrap != null)
            {
                _sidebarBrandTextWrap.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            }
            if (_sidebarBrandHeader != null)
            {
                _sidebarBrandHeader.Padding = collapsed ? new Thickness(0) : new Thickness(12, 0, 8, 0);
            }
            if (_sidebarCollapseBtn != null)
            {
                Grid.SetColumn(_sidebarCollapseBtn, collapsed ? 0 : 1);
                Grid.SetColumnSpan(_sidebarCollapseBtn, collapsed ? 2 : 1);
                _sidebarCollapseBtn.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Right;
                _sidebarCollapseBtn.ToolTip = collapsed ? "展开侧边栏" : "折叠侧边栏";
            }
            if (_sidebarUtilRow != null)
            {
                _sidebarUtilRow.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            }
            if (_accountTextStack != null)
            {
                _accountTextStack.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            }
            if (_accountAvatarHost != null)
            {
                Grid.SetColumnSpan(_accountAvatarHost, collapsed ? 2 : 1);
                _accountAvatarHost.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            }
            if (_sidebarAccountBtn != null)
            {
                _sidebarAccountBtn.Padding = collapsed ? new Thickness(0, 5, 0, 5) : new Thickness(6, 6, 8, 6);
            }
            if (_displayModeCycleBtn != null)
            {
                _displayModeCycleBtn.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            }
            UpdateSidebarNavContents();
            UpdateSidebarFooterButtons();
        }

        private void OnControllerUndoAvailable(string label)
        {
            ShowInWindowUndoPill(label);
        }

        public void ShowInWindowUndoPill(string message)
        {
            if (_undoPillBorder == null || _undoPillText == null) return;
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 0.98);
            _undoPillBorder.Background = pal.IsDark ? ThemeService.BrushFromHex("#252A36") : ThemeService.BrushFromHex("#1F1E1C");
            _undoPillBorder.BorderBrush = pal.IsDark ? ThemeService.BrushFromHex("#3A4152") : ThemeService.BrushFromHex("#3A3833");
            _undoPillText.Text = message ?? "已执行操作";
            _undoPillText.Foreground = Brushes.White;
            _undoPillActionBtn.Background = pal.AccentBg;
            _undoPillActionBtn.Foreground = pal.AccentFg;
            _undoPillCloseBtn.Content = Icons.Make("close", 12, ThemeService.BrushFromHex("#CBD5E1"));

            _undoPillBorder.Visibility = Visibility.Visible;
            SpringAnimationHelper.AnimatePopIn(_undoPillBorder, 150);
            if (_undoPillTimer != null)
            {
                _undoPillTimer.Stop();
                _undoPillTimer.Start();
            }
        }

        public void HideInWindowUndoPill()
        {
            if (_undoPillTimer != null) _undoPillTimer.Stop();
            if (_undoPillBorder != null) _undoPillBorder.Visibility = Visibility.Collapsed;
        }

        private void AnimateThemeToggleIcon()
        {
            if (_themeToggleBtn == null) return;
            UIElement content = _themeToggleBtn.Content as UIElement;
            StackPanel sp = content as StackPanel;
            FrameworkElement iconEl = sp != null && sp.Children.Count > 0
                ? sp.Children[0] as FrameworkElement
                : content as FrameworkElement;
            if (iconEl != null) SpringAnimationHelper.AnimateIconSpin(iconEl, -90.0, 260);
        }

        private void ApplyThemeWithCircularReveal(FrameworkElement originElement)
        {
            if (_shellGrid == null || _themeTransitionOverlay == null)
            {
                ApplyThemeAndRefreshAll();
                AnimateThemeToggleIcon();
                return;
            }
            Point origin = new Point(28, Math.Max(28, _shellGrid.ActualHeight - 72));
            if (originElement != null && originElement.IsVisible && originElement.ActualWidth > 0 && originElement.ActualHeight > 0)
            {
                try
                {
                    origin = originElement.TranslatePoint(
                        new Point(originElement.ActualWidth * 0.5, originElement.ActualHeight * 0.5),
                        _shellGrid);
                }
                catch { }
            }
            ThemePalette targetPal = ThemeService.GetPalette(_controller.Config.PanelTheme, 1.0);
            Color waveFill = (Color)ColorConverter.ConvertFromString(targetPal.CardBgHex);
            Color waveRim = (Color)ColorConverter.ConvertFromString(targetPal.AccentBgHex);
            SpringAnimationHelper.AnimateCircularThemeReveal(
                _shellGrid,
                _themeTransitionOverlay,
                origin,
                delegate
                {
                    ApplyThemeAndRefreshAll();
                    AnimateThemeToggleIcon();
                },
                300,
                waveFill,
                waveRim);
        }

        private void ToggleLightDarkTheme()
        {
            AppConfig cfg = _controller.Config;
            string curKey = ThemeService.NormalizeThemeKey(cfg.PanelTheme);
            ThemePalette curPal = ThemeService.GetPalette(curKey, 1.0);
            if (curPal.IsDark)
            {
                cfg.PanelTheme = string.IsNullOrEmpty(_lastLightThemeKey) ? "claude_warm" : _lastLightThemeKey;
            }
            else
            {
                _lastLightThemeKey = curKey;
                cfg.PanelTheme = "linear_dark";
            }
            ApplyThemeWithCircularReveal(_themeToggleBtn);
            _controller.ScheduleConfigSave();
        }

        private void CycleDisplayMode()
        {
            string cur = _controller.Config.DisplayMode ?? "both";
            string next = cur == "panel" ? "sticky" : (cur == "sticky" ? "both" : "panel");
            _controller.SetDisplayMode(next);
            UpdateSidebarFooterButtons();
        }

        private void UpdateSidebarNavContents()
        {
            AppConfig cfg = _controller.Config;
            ThemePalette pal = ThemeService.GetPalette(cfg.PanelTheme, cfg.PanelOpacity);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(cfg.UiScale, cfg.PanelFontSize);
            bool collapsed = cfg.SidebarCollapsed;

            int pendingTasks = _controller.Data != null && _controller.Data.Tasks != null
                ? _controller.Data.Tasks.FindAll(t => t != null && !t.Completed).Count
                : 0;
            int pendingParcels = _controller.Data != null && _controller.Data.Parcels != null
                ? _controller.Data.Parcels.FindAll(p => p != null && !p.Completed && !string.IsNullOrWhiteSpace(p.Code)).Count
                : 0;

            int visibleRowIndex = -1;
            int activeRowIndex = -1;
            for (int i = 0; i < 6; i++)
            {
                Button btn = _navTabButtons[i];
                if (btn == null) continue;
                bool isVisible = btn.Visibility == Visibility.Visible;
                if (i < 5 && isVisible)
                {
                    visibleRowIndex++;
                    if (i == _activeTabIndex) activeRowIndex = visibleRowIndex;
                }

                bool active = i == _activeTabIndex;
                WpfBrush fg = active ? pal.TextPrimary : pal.TextSecondary;
                WpfBrush icBrush = active ? pal.AccentBg : pal.TextSecondary;

                btn.Background = active ? pal.ActivePillGlassBg : Brushes.Transparent;
                btn.BorderBrush = active ? pal.Border : Brushes.Transparent;
                btn.BorderThickness = active ? new Thickness(1) : new Thickness(0);
                btn.Padding = collapsed ? new Thickness(0, 7.5, 0, 7.5) : new Thickness(12, 7.5, 10, 7.5);
                btn.HorizontalContentAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;

                FrameworkElement ic = _navIcons[i];
                if (ic != null)
                {
                    Icons.SetStroke(ic, icBrush);
                    Grid.SetColumnSpan(ic, collapsed ? 3 : 1);
                    ic.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                    ic.Margin = collapsed ? new Thickness(0) : new Thickness(0, 0, 9, 0);
                }

                TextBlock lbl = _navLabels[i];
                if (lbl != null)
                {
                    lbl.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
                    lbl.Foreground = fg;
                    lbl.FontWeight = active ? FontWeights.Bold : FontWeights.Medium;
                    lbl.FontSize = Math.Max(12, Math.Min(14.5, scale.FontSize));
                }

                Border badge = _navCountBadges[i];
                TextBlock badgeTb = _navCountTexts[i];
                if (badge != null && badgeTb != null)
                {
                    int countVal = i == 0 ? pendingTasks : (i == 3 ? pendingParcels : 0);
                    if (collapsed || countVal <= 0)
                    {
                        badge.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        badge.Visibility = Visibility.Visible;
                        badge.Background = pal.HoverBg;
                        badgeTb.Foreground = active ? pal.AccentBg : pal.TextSecondary;
                        if (_navLastCounts[i] != countVal)
                        {
                            _navLastCounts[i] = countVal;
                            badgeTb.Text = countVal > 99 ? "99+" : countVal.ToString();
                        }
                    }
                }
            }

            if (_sidebarActiveBar != null)
            {
                _sidebarActiveBar.Background = pal.AccentBg;
                if (activeRowIndex >= 0 && !collapsed)
                {
                    _sidebarActiveBar.Visibility = Visibility.Visible;
                    double targetY = activeRowIndex * 37.0 + 8.0; // height 34 + margin 3, centered 18px bar
                    SpringAnimationHelper.AnimateVerticalIndicator(_sidebarActiveBar, targetY, 165);
                }
                else
                {
                    _sidebarActiveBar.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void UpdateSidebarFooterButtons()
        {
            AppConfig cfg = _controller.Config;
            ThemePalette pal = ThemeService.GetPalette(cfg.PanelTheme, cfg.PanelOpacity);
            bool collapsed = cfg.SidebarCollapsed;

            if (_themeToggleBtn != null)
            {
                _themeToggleBtn.Background = pal.SurfaceBg;
                _themeToggleBtn.BorderBrush = pal.Border;
                _themeToggleBtn.BorderThickness = new Thickness(1);
                if (collapsed)
                {
                    _themeToggleBtn.Content = Icons.Make(pal.IsDark ? "sun" : "moon", 15, pal.TextPrimary);
                    _themeToggleBtn.Width = 36;
                    _themeToggleBtn.Padding = new Thickness(0, 6, 0, 6);
                    _themeToggleBtn.Margin = new Thickness(0);
                    _themeToggleBtn.HorizontalAlignment = HorizontalAlignment.Center;
                }
                else
                {
                    _themeToggleBtn.Content = Icons.MakeIconText(pal.IsDark ? "sun" : "moon", pal.IsDark ? "浅色" : "深色", pal.TextPrimary, 14, 11.5, 5);
                    _themeToggleBtn.Width = double.NaN;
                    _themeToggleBtn.Padding = new Thickness(7, 6, 7, 6);
                    _themeToggleBtn.Margin = new Thickness(0, 0, 6, 0);
                    _themeToggleBtn.HorizontalAlignment = HorizontalAlignment.Left;
                }
                _themeToggleBtn.ToolTip = pal.IsDark ? "切换到浅色主题" : "切换到深色主题";
            }

            if (_displayModeCycleBtn != null)
            {
                _displayModeCycleBtn.Background = pal.SurfaceBg;
                _displayModeCycleBtn.BorderBrush = pal.Border;
                _displayModeCycleBtn.BorderThickness = new Thickness(1);
                string mode = cfg.DisplayMode ?? "both";
                string modeLabel = mode == "panel" ? "仅面板" : (mode == "sticky" ? "仅便签" : "混合");
                _displayModeCycleBtn.Content = Icons.MakeIconText("layers", modeLabel, pal.TextPrimary, 13.5, 11.5, 5);
                _displayModeCycleBtn.ToolTip = "当前显示模式：" + modeLabel + "（点击切换：大面板 / 独立便签 / 混合共存）";
            }
        }

        private void UpdateHeaderButtons()
        {
            AppConfig cfg = _controller.Config;
            ThemePalette pal = ThemeService.GetPalette(cfg.PanelTheme, cfg.PanelOpacity);

            bool loggedIn = !string.IsNullOrWhiteSpace(cfg.CloudAuthToken) && !string.IsNullOrWhiteSpace(cfg.CloudUserEmail);
            if (_syncNowBtn != null)
            {
                _syncNowBtn.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
                _syncNowBtn.Content = Icons.Make("sync", 14.5, pal.TextSecondary);
            }
            if (_guideBtn != null) _guideBtn.Content = Icons.Make("help", 15, pal.TextSecondary);
            if (_pinBtn != null)
            {
                string pinIcon = cfg.PanelPinMode == "topmost" ? "pin_top" : (cfg.PanelPinMode == "normal" ? "window" : "pin");
                _pinBtn.Content = Icons.Make(pinIcon, 14.5, cfg.PanelPinMode == "desktop" ? pal.TextSecondary : pal.AccentBg);
                _pinBtn.ToolTip = "当前：" + Win32Native.GetPinModeLabel(cfg.PanelPinMode) + "（点击切换）";
            }
            if (_lockBtn != null)
            {
                _lockBtn.Content = Icons.Make(cfg.PanelLocked ? "lock" : "unlock", 14.5, cfg.PanelLocked ? pal.AccentBg : pal.TextSecondary);
                _lockBtn.ToolTip = cfg.PanelLocked ? "主面板已锁定位置与大小（点击解锁）" : "未锁定主面板（点击锁定防止误拖）";
            }
            if (_hideBtn != null) _hideBtn.Content = Icons.Make("minus", 15, pal.TextSecondary);

            if (_sidebarAccountBtn != null)
            {
                _sidebarAccountBtn.Background = pal.SurfaceBg;
                _sidebarAccountBtn.BorderBrush = pal.Border;
                _accountAvatarBorder.Background = loggedIn ? pal.AccentBg : pal.HoverBg;
                _accountStatusDot.Fill = ThemeService.BrushFromHex(loggedIn ? "#10B981" : "#94A3B8");
                _accountStatusDot.Stroke = pal.SurfaceBg;

                if (loggedIn)
                {
                    string nick = string.IsNullOrWhiteSpace(cfg.CloudUserNickname) ? cfg.CloudUserEmail : cfg.CloudUserNickname;
                    string initial = nick.Length > 0 ? nick.Substring(0, 1).ToUpperInvariant() : "U";
                    _accountAvatarText.Text = initial;
                    _accountAvatarText.Foreground = pal.AccentFg;
                    _accountNameText.Text = nick;
                    _accountNameText.Foreground = pal.TextPrimary;
                    _accountSubText.Text = "云端已连接";
                    _accountSubText.Foreground = ThemeService.BrushFromHex("#10B981");
                    _sidebarAccountBtn.ToolTip = string.Format("已登录：{0} ({1})\n点击管理云端同步或退出", nick, cfg.CloudUserEmail);
                }
                else
                {
                    _accountAvatarText.Text = "";
                    _accountAvatarBorder.Child = Icons.Make("user", 14, pal.TextSecondary);
                    _accountNameText.Text = "登录云端";
                    _accountNameText.Foreground = pal.TextPrimary;
                    _accountSubText.Text = "纯本地保存中";
                    _accountSubText.Foreground = pal.TextSecondary;
                    _sidebarAccountBtn.ToolTip = "点击登录云端账号（gyer.top）";
                }
                if (loggedIn && !(_accountAvatarBorder.Child is TextBlock))
                {
                    _accountAvatarBorder.Child = _accountAvatarText;
                }
            }
        }

        public CloudAccountDialog CreateAnchoredAccountDialog(bool openWeChatTab)
        {
            var dlg = new CloudAccountDialog(_controller, delegate
            {
                UpdateHeaderButtons();
                LoadSettingsInputs();
            }, openWeChatTab);
            dlg.Owner = this;
            dlg.SetBottomLeftAnchor(_sidebarAccountBtn);
            return dlg;
        }

        public void OpenOrToggleAccountPopover(bool openWeChatTab, bool allowToggleClose)
        {
            if (_accountPopover != null)
            {
                var old = _accountPopover;
                _accountPopover = null;
                _accountPopoverClosedUtc = DateTime.UtcNow;
                old.ClosePopup();
                if (allowToggleClose) return;
            }
            if (allowToggleClose && (DateTime.UtcNow - _accountPopoverClosedUtc).TotalMilliseconds < 280)
            {
                return;
            }

            var dlg = CreateAnchoredAccountDialog(openWeChatTab);
            dlg.EnablePopoverAutoDismiss();
            dlg.ClosingStarted += delegate
            {
                _accountPopoverClosedUtc = DateTime.UtcNow;
                if (_accountPopover == dlg) _accountPopover = null;
            };
            dlg.Closed += delegate
            {
                _accountPopoverClosedUtc = DateTime.UtcNow;
                if (_accountPopover == dlg) _accountPopover = null;
            };
            _accountPopover = dlg;
            dlg.Show();
            try { dlg.Activate(); } catch { }
        }

        public void OpenSettingsTab()
        {
            SwitchTab(5);
        }

        public void UpdateMisTabVisibility()
        {
            bool showMis = _controller.Config.MisEnabled;
            if (_navTabButtons[1] != null)
            {
                _navTabButtons[1].Visibility = showMis ? Visibility.Visible : Visibility.Collapsed;
            }
            if (!showMis && _activeTabIndex == 1)
            {
                SwitchTab(0);
            }
        }

        private void SwitchTab(int idx)
        {
            if (idx < 0 || idx > 5) return;
            if (idx == _activeTabIndex) return;
            int prevIdx = _activeTabIndex;
            _activeTabIndex = idx;

            _tasksView.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
            _timetableView.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
            _stickiesView.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
            _parcelsView.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
            _aiView.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
            _settingsView.Visibility = idx == 5 ? Visibility.Visible : Visibility.Collapsed;

            if (_headerTitleText != null) _headerTitleText.Text = NavTitles[idx];
            if (_headerTasksContext != null) _headerTasksContext.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (idx == 0 && _tasksSubMode == 1 && _scheduleDirty) RebuildScheduleList();
            if (idx == 1 && (_timetableDirty || _timetableThemeDirty))
            {
                if (_timetableThemeDirty)
                {
                    RefreshTimetableToolbarTheme(ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity));
                    _timetableThemeDirty = false;
                }
                if (_timetableDirty) RefreshTimetableView();
            }
            if (idx == 2 && (_stickiesDirty || _stickiesThemeDirty))
            {
                if (_stickiesThemeDirty)
                {
                    RefreshStickiesToolbarTheme(ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity));
                    _stickiesThemeDirty = false;
                }
                if (_stickiesDirty) RefreshStickiesManagerView();
            }
            if (idx == 3 && _parcelsDirty) RefreshParcelsView();
            if (idx == 4)
            {
                if (_aiThemeDirty)
                {
                    RefreshAiActionCardsTheme(ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity));
                    _aiThemeDirty = false;
                }
                if (_settingsInputsDirty) LoadSettingsInputs();
            }
            if (idx == 5 && _settingsInputsDirty) LoadSettingsInputs();

            UpdateSidebarNavContents();

            UIElement activeView = idx == 0 ? (UIElement)_tasksView
                : (idx == 1 ? (UIElement)_timetableView
                : (idx == 2 ? (UIElement)_stickiesView
                : (idx == 3 ? (UIElement)_parcelsView
                : (idx == 4 ? (UIElement)_aiView : _settingsView))));
            double offset = idx > prevIdx ? 6.0 : -6.0;
            SpringAnimationHelper.AnimateViewTransition(activeView, offset, 155);
        }

        private void ApplyOpacityBrushesOnly()
        {
            AppConfig cfg = _controller.Config;
            ThemePalette pal = ThemeService.GetPalette(cfg.PanelTheme, cfg.PanelOpacity);
            if (_shadowBackdrop != null)
            {
                byte shadowAlpha = (byte)Math.Max(20, (int)Math.Round(pal.Opacity * 85.0));
                _shadowBackdrop.Background = ThemeService.BrushFromHexAlpha(pal.CardBgHex, shadowAlpha);
            }
            if (_outerCard != null) _outerCard.Background = pal.CardBg;
            if (_sidebarBorder != null) _sidebarBorder.Background = pal.HeaderBg;
            if (_headerBar != null) _headerBar.Background = pal.HeaderBg;
            if (_quickAddBar != null) _quickAddBar.Background = pal.SurfaceBg;
            for (int i = 0; i < _themedCards.Count; i++)
            {
                _themedCards[i].Background = pal.SurfaceBg;
            }
        }

        private void ApplyFontPreviewOnly()
        {
            AppConfig cfg = _controller.Config;
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(cfg.UiScale, cfg.PanelFontSize);
            if (_headerTitleText != null) _headerTitleText.FontSize = scale.HeaderFontSize;
            if (_headerSummaryText != null) _headerSummaryText.FontSize = scale.SmallFontSize + 0.5;
            for (int i = 0; i < _themedCardTitles.Count; i++)
            {
                _themedCardTitles[i].FontSize = scale.FontSize + 0.5;
            }
            for (int i = 0; i < _themedLabels.Count; i++)
            {
                _themedLabels[i].FontSize = scale.SmallFontSize + 1;
            }
        }

        public void ApplyThemeAndRefreshAll()
        {
            _settingsInputsDirty = true;
            AppConfig cfg = _controller.Config;
            ThemePalette pal = ThemeService.GetPalette(cfg.PanelTheme, cfg.PanelOpacity);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(cfg.UiScale, cfg.PanelFontSize);

            string themeKey = ThemeService.NormalizeThemeKey(cfg.PanelTheme);
            if (!pal.IsDark) _lastLightThemeKey = themeKey;

            string controlStyleKey = themeKey + "|"
                + (cfg.UiScale ?? "standard") + "|"
                + Math.Round(cfg.PanelFontSize, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!_isImeComposing)
            {
                bool themeChanged = !string.Equals(_appliedThemeKey, themeKey, StringComparison.Ordinal);
                bool controlStyleChanged = !string.Equals(_appliedControlStyleKey, controlStyleKey, StringComparison.Ordinal);
                if (themeChanged || controlStyleChanged)
                {
                    GlassControlStyles.ApplyToResources(Resources, pal, scale, themeChanged);
                    _appliedThemeKey = themeKey;
                    _appliedControlStyleKey = controlStyleKey;
                }
            }

            if (_shadowBackdrop != null)
            {
                byte shadowAlpha = (byte)Math.Max(20, (int)Math.Round(pal.Opacity * 85.0));
                _shadowBackdrop.Background = ThemeService.BrushFromHexAlpha(pal.CardBgHex, shadowAlpha);
            }
            _outerCard.Background = pal.CardBg;
            _outerCard.BorderBrush = pal.Border;

            _sidebarBorder.Background = pal.HeaderBg;
            _sidebarBorder.BorderBrush = pal.Border;
            _sidebarBrandHeader.BorderBrush = pal.Border;
            _sidebarBrandTitle.Foreground = pal.TextPrimary;
            if (_sidebarLogoIcon != null && _sidebarBrandTextWrap != null)
            {
                _sidebarBrandTextWrap.Children.Remove(_sidebarLogoIcon);
                _sidebarLogoIcon = Icons.Make("logo", 18, pal.AccentBg, 1.9);
                _sidebarLogoIcon.Margin = new Thickness(0, 0, 7, 0);
                _sidebarBrandTextWrap.Children.Insert(0, _sidebarLogoIcon);
            }
            if (_sidebarVersionBadge != null && _sidebarVersionText != null)
            {
                _sidebarVersionBadge.Background = pal.HoverBg;
                _sidebarVersionBadge.BorderBrush = pal.Border;
                _sidebarVersionText.Foreground = pal.TextSecondary;
            }
            if (_sidebarCollapseBtn != null)
            {
                _sidebarCollapseBtn.Content = Icons.Make("sidebar_toggle", 15, pal.TextSecondary);
            }
            if (_sidebarFooterDivider != null) _sidebarFooterDivider.Background = pal.Border;

            _headerBar.Background = pal.HeaderBg;
            _headerBar.BorderBrush = pal.Border;
            _headerTitleText.Foreground = pal.TextPrimary;
            _headerTitleText.FontSize = scale.HeaderFontSize;
            _headerSummaryText.Foreground = pal.TextSecondary;
            _headerSummaryText.FontSize = scale.SmallFontSize + 0.5;

            if (_tasksSubSwitchBorder != null)
            {
                _tasksSubSwitchBorder.Background = pal.PillGlassBg;
                _tasksSubSwitchBorder.BorderBrush = pal.Border;
            }
            UpdateTasksSubModeStyles(pal, scale);

            if (_aiSortBtn != null)
            {
                _aiSortBtn.Background = pal.SurfaceBg;
                _aiSortBtn.BorderBrush = pal.Border;
                _aiSortBtn.BorderThickness = new Thickness(1);
                _aiSortBtn.Content = Icons.MakeIconText("sparkles", "AI 排序", pal.TextPrimary, 13, 11.5, 5);
            }
            if (_undoAiBtn != null)
            {
                _undoAiBtn.Background = pal.SurfaceBg;
                _undoAiBtn.BorderBrush = pal.Border;
                _undoAiBtn.BorderThickness = new Thickness(1);
                _undoAiBtn.Content = Icons.MakeIconText("undo", "撤销", pal.TextPrimary, 12.5, 11.5, 4);
                _undoAiBtn.Visibility = _controller.CanUndoAiSort ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_headerNewTaskBtn != null)
            {
                _headerNewTaskBtn.Background = pal.AccentBg;
                _headerNewTaskBtn.Content = Icons.MakeIconText("plus", "新建", pal.AccentFg, 13, 11.5, 4);
            }

            if (_quickAddBar != null)
            {
                _quickAddBar.Background = pal.SurfaceBg;
                _quickAddBar.BorderBrush = pal.Border;
            }
            if (_qaAddBtn != null)
            {
                _qaAddBtn.Background = pal.AccentBg;
                _qaAddBtn.Foreground = pal.AccentFg;
                _qaAddBtn.FontSize = scale.FontSize;
            }
            if (_qaDetailBtn != null)
            {
                _qaDetailBtn.Background = pal.HoverBg;
                _qaDetailBtn.Foreground = pal.TextPrimary;
                _qaDetailBtn.BorderBrush = pal.Border;
                _qaDetailBtn.BorderThickness = new Thickness(1);
            }
            UpdateQuickAddBarModeVisuals(pal);
            if (_clearDoneBtn != null)
            {
                _clearDoneBtn.Background = pal.SurfaceBg;
                _clearDoneBtn.Foreground = pal.TextSecondary;
                _clearDoneBtn.BorderBrush = pal.Border;
                _clearDoneBtn.BorderThickness = new Thickness(1);
            }

            for (int i = 0; i < _themedPrimaryButtons.Count; i++)
            {
                _themedPrimaryButtons[i].Background = pal.AccentBg;
                _themedPrimaryButtons[i].Foreground = pal.AccentFg;
                _themedPrimaryButtons[i].BorderThickness = new Thickness(0);
            }
            for (int i = 0; i < _themedSecondaryButtons.Count; i++)
            {
                _themedSecondaryButtons[i].Background = pal.SurfaceBg;
                _themedSecondaryButtons[i].Foreground = pal.TextPrimary;
                _themedSecondaryButtons[i].BorderBrush = pal.Border;
                _themedSecondaryButtons[i].BorderThickness = new Thickness(1);
            }

            for (int i = 0; i < _themedCards.Count; i++)
            {
                _themedCards[i].Background = pal.SurfaceBg;
                _themedCards[i].BorderBrush = pal.Border;
            }
            for (int i = 0; i < _themedCardTitles.Count; i++)
            {
                _themedCardTitles[i].Foreground = pal.TextPrimary;
                _themedCardTitles[i].FontSize = scale.FontSize + 0.5;
            }
            for (int i = 0; i < _themedLabels.Count; i++)
            {
                _themedLabels[i].Foreground = pal.TextSecondary;
                _themedLabels[i].FontSize = scale.SmallFontSize + 1;
            }

            ApplySidebarVisualState();
            UpdateSidebarFooterButtons();
            UpdateHeaderButtons();
            if (_taskDetailDrawer != null)
            {
                if (_taskDetailDrawer.IsOpen)
                {
                    _taskDetailDrawer.ApplyTheme(pal, scale);
                    _drawerThemeDirty = false;
                }
                else
                {
                    _drawerThemeDirty = true;
                }
            }
            _scheduleDirty = true;
            _timetableDirty = true;
            _stickiesDirty = true;
            _parcelsDirty = true;
            _timetableThemeDirty = true;
            _stickiesThemeDirty = true;
            _aiThemeDirty = true;
            if (_activeTabIndex == 0)
            {
                RefreshTaskViews(true);
            }
            else
            {
                UpdateHeaderSummaryTextOnly();
                if (_activeTabIndex == 1)
                {
                    RefreshTimetableToolbarTheme(pal);
                    _timetableThemeDirty = false;
                    RefreshTimetableView();
                }
                else if (_activeTabIndex == 2)
                {
                    RefreshStickiesToolbarTheme(pal);
                    _stickiesThemeDirty = false;
                    RefreshStickiesManagerView();
                }
                else if (_activeTabIndex == 3)
                {
                    RefreshParcelsView();
                }
                else if (_activeTabIndex == 4)
                {
                    RefreshAiActionCardsTheme(pal);
                    _aiThemeDirty = false;
                }
            }
        }

        public void RefreshDataViews()
        {
            _settingsInputsDirty = true;
            _scheduleDirty = true;
            _timetableDirty = true;
            _stickiesDirty = true;
            _parcelsDirty = true;
            UpdateSidebarNavContents();
            if (_activeTabIndex == 0)
            {
                RefreshTaskViews();
            }
            else
            {
                UpdateHeaderSummaryTextOnly();
                if (_activeTabIndex == 1) RefreshTimetableView();
                else if (_activeTabIndex == 2) RefreshStickiesManagerView();
                else if (_activeTabIndex == 3) RefreshParcelsView();
            }
        }

        private void UpdateHeaderSummaryTextOnly()
        {
            if (_headerSummaryText == null || _controller.Data == null) return;
            AppData data = _controller.Data;
            AppConfig cfg = _controller.Config;
            DateTime now = DateTime.Now;
            int pendingCount = 0;
            int urgentOrOverdue = 0;
            if (data.Tasks != null)
            {
                for (int i = 0; i < data.Tasks.Count; i++)
                {
                    MemoTask t = data.Tasks[i];
                    if (t == null || t.Completed) continue;
                    pendingCount++;
                    if (t.GetDeadlineDisplay(now).UrgencyLevel >= 3) urgentOrOverdue++;
                }
            }
            int curWeek = (cfg.MisEnabled && data.Timetable != null) ? data.Timetable.GetWeekNumberForDate(now) : 0;
            _headerSummaryText.Text = string.Format("{0}{1} 条待办{2}",
                curWeek >= 1 ? string.Format("第{0}周 · ", curWeek) : "",
                pendingCount,
                urgentOrOverdue > 0 ? string.Format(" · {0} 临近/逾期", urgentOrOverdue) : "");
        }

        private Button RegisterPrimaryBtn(Button b)
        {
            _themedPrimaryButtons.Add(b);
            return b;
        }

        private Button RegisterSecondaryBtn(Button b)
        {
            _themedSecondaryButtons.Add(b);
            return b;
        }

        private Border CreateThemedCard(string iconKey, string title)
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 10)
            };
            _themedCards.Add(card);
            var stack = new StackPanel();
            var hdr = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            };
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 1.0);
            var ic = Icons.Make(iconKey, 15.5, pal.AccentBg);
            ic.Margin = new Thickness(0, 0, 7, 0);
            hdr.Children.Add(ic);
            var titleTb = new TextBlock
            {
                Text = title,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _themedCardTitles.Add(titleTb);
            hdr.Children.Add(titleTb);
            stack.Children.Add(hdr);
            card.Child = stack;
            return card;
        }

        private TextBlock MakeSettingLabel(string text)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 4)
            };
            _themedLabels.Add(tb);
            return tb;
        }

        private void AddSettingRow(Grid grid, string label, UIElement control)
        {
            int rowIdx = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var tb = new TextBlock
            {
                Text = label,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            _themedLabels.Add(tb);
            Grid.SetRow(tb, rowIdx);
            Grid.SetColumn(tb, 0);
            grid.Children.Add(tb);

            Grid.SetRow(control, rowIdx);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }

        private static T FindTaggedElement<T>(DependencyObject parent, string tag) where T : FrameworkElement
        {
            if (parent == null) return null;
            if (parent is Visual || parent is System.Windows.Media.Media3D.Visual3D)
            {
                int count = VisualTreeHelper.GetChildrenCount(parent);
                for (int i = 0; i < count; i++)
                {
                    DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                    T typed = child as T;
                    if (typed != null && string.Equals(typed.Tag as string, tag, StringComparison.Ordinal))
                    {
                        return typed;
                    }
                    T deeper = FindTaggedElement<T>(child, tag);
                    if (deeper != null) return deeper;
                }
            }
            foreach (object obj in LogicalTreeHelper.GetChildren(parent))
            {
                DependencyObject d = obj as DependencyObject;
                if (d == null) continue;
                T typed = d as T;
                if (typed != null && string.Equals(typed.Tag as string, tag, StringComparison.Ordinal))
                {
                    return typed;
                }
                T deeper = FindTaggedElement<T>(d, tag);
                if (deeper != null) return deeper;
            }
            return null;
        }
    }
}
