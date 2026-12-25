using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DesktopMemo
{
    public partial class DashboardWindow
    {
        private Border _tasksStatsStrip;
        private WrapPanel _tasksStatsWrap;
        private Border _quickAddBar;
        private bool _quickAiMode = true;
        private bool _quickAiBusy = false;
        private Button _qaModeToggleBtn;
        private TextBlock _quickPlaceholder;
        private TextBox _quickTitleBox;
        private ComboBox _quickQuadBox;
        private ComboBox _quickDdlBox;
        private Button _qaVisualExtractBtn;
        private Button _qaAddBtn;
        private Button _qaDetailBtn;

        public bool QuickAiModeEnabled { get { return _quickAiMode; } }

        private Grid _quadrantsHost;
        private Grid _quadrantsView;
        private Canvas _quadDragOverlayCanvas;
        private readonly Border[] _quadCards = new Border[4];
        private readonly Border[] _quadHeaders = new Border[4];
        private readonly ScrollViewer[] _quadScrollers = new ScrollViewer[4];
        private readonly StackPanel[] _quadListPanels = new StackPanel[4];
        private readonly TextBlock[] _quadCountLabels = new TextBlock[4];
        private readonly Button[] _quadPinBtns = new Button[4];
        private readonly Button[] _quadAddBtns = new Button[4];
        private readonly Border[] _quadOverflowHints = new Border[4];
        private readonly TextBlock[] _quadOverflowTexts = new TextBlock[4];

        // Direct Q1-Q4 drag state
        private MemoTask _taskPressed;
        private Border _taskPressedCard;
        private Point _taskDragStartPoint;
        private MemoTask _taskDragging;
        private Border _taskDragSourceCard;
        private Border _taskDragGhost;
        private int _taskHoverQuadrant = 0;

        private Grid _scheduleView;
        private TextBox _searchBox;
        private ComboBox _filterCombo;
        private ComboBox _sortCombo;
        private Button _clearDoneBtn;
        private StackPanel _scheduleListPanel;

        private TaskDetailDrawer _taskDetailDrawer;
        private string _selectedTaskId = "";

        private void BuildTasksView()
        {
            _tasksView = new Grid();
            _tasksView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Compact stats strip
            _tasksView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Slim quick-add bar
            _tasksView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Single-line clickable compact stats strip
            _tasksStatsStrip = new Border
            {
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(2, 0, 2, 0)
            };
            _tasksStatsWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            _tasksStatsStrip.Child = _tasksStatsWrap;
            Grid.SetRow(_tasksStatsStrip, 0);
            _tasksView.Children.Add(_tasksStatsStrip);

            // AI-first quick add bar (AI mode enabled by default)
            _quickAddBar = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var qaGrid = new Grid();
            qaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Mode toggle
            qaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // Input
            qaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Quadrant (manual)
            qaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // DDL (manual)
            qaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Visual/chat extract
            qaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // AI Add / Add
            qaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Detail

            _qaModeToggleBtn = GlassControlStyles.CreateIconButton(
                Icons.MakeIconText("sparkles", "AI", Brushes.White, 12, 11.5, 4),
                Brushes.Gray, Brushes.White, null, new Thickness(9, 5, 10, 5), 7);
            _qaModeToggleBtn.Margin = new Thickness(0, 0, 6, 0);
            _qaModeToggleBtn.ToolTip = "点击切换：AI 智能解析 / 普通速记";
            _qaModeToggleBtn.Click += delegate
            {
                _quickAiMode = !_quickAiMode;
                UpdateQuickAddBarModeVisuals(ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity));
                if (_quickTitleBox != null) _quickTitleBox.Focus();
            };
            Grid.SetColumn(_qaModeToggleBtn, 0);
            qaGrid.Children.Add(_qaModeToggleBtn);

            var quickInputHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
            _quickPlaceholder = new TextBlock
            {
                Text = "直接输入想法、日程或粘贴通知，按 Enter 由 AI 自动识别待办与 DDL…",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12.5,
                Margin = new Thickness(11, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Opacity = 0.62
            };
            _quickTitleBox = new TextBox
            {
                Padding = new Thickness(9, 5, 9, 5),
                ToolTip = "默认由 AI 自动拆解四象限与 DDL；按 Enter 提交 (Ctrl+N)"
            };
            _quickTitleBox.TextChanged += delegate
            {
                if (_quickPlaceholder != null)
                {
                    _quickPlaceholder.Visibility = string.IsNullOrEmpty(_quickTitleBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                }
            };
            _quickTitleBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    SubmitQuickInputAsync();
                    e.Handled = true;
                }
            };
            quickInputHost.Children.Add(_quickTitleBox);
            quickInputHost.Children.Add(_quickPlaceholder);
            Grid.SetColumn(quickInputHost, 1);
            qaGrid.Children.Add(quickInputHost);

            _quickQuadBox = new ComboBox { Width = 120, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
            _quickQuadBox.Items.Add("Q1 重要紧急");
            _quickQuadBox.Items.Add("Q2 重要不紧急");
            _quickQuadBox.Items.Add("Q3 紧急不重要");
            _quickQuadBox.Items.Add("Q4 不重要不紧急");
            _quickQuadBox.Items.Add("未分类");
            _quickQuadBox.SelectedIndex = 0;
            Grid.SetColumn(_quickQuadBox, 2);
            qaGrid.Children.Add(_quickQuadBox);

            _quickDdlBox = new ComboBox { Width = 92, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
            _quickDdlBox.Items.Add("无 DDL");
            _quickDdlBox.Items.Add("1小时后");
            _quickDdlBox.Items.Add("今天18:00");
            _quickDdlBox.Items.Add("今天23:59");
            _quickDdlBox.Items.Add("明天12:00");
            _quickDdlBox.Items.Add("明天23:59");
            _quickDdlBox.Items.Add("3天后");
            _quickDdlBox.SelectedIndex = 0;
            Grid.SetColumn(_quickDdlBox, 3);
            qaGrid.Children.Add(_quickDdlBox);

            _qaVisualExtractBtn = GlassControlStyles.CreateIconButton(
                Icons.Make("image", 13.5, Brushes.Black),
                Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(8, 5, 8, 5), 7);
            _qaVisualExtractBtn.Margin = new Thickness(6, 0, 0, 0);
            _qaVisualExtractBtn.ToolTip = "粘贴截图或长聊天记录进行 AI 多模态提取";
            _qaVisualExtractBtn.Click += delegate { _controller.OpenChatExtractDialog("", this); };
            Grid.SetColumn(_qaVisualExtractBtn, 4);
            qaGrid.Children.Add(_qaVisualExtractBtn);

            _qaAddBtn = GlassControlStyles.CreateGlassButton("AI 添加",
                Brushes.Gray, Brushes.White, null, 12.5, new Thickness(12, 5, 12, 5), 7);
            _qaAddBtn.Margin = new Thickness(6, 0, 0, 0);
            _qaAddBtn.Click += delegate { SubmitQuickInputAsync(); };
            Grid.SetColumn(_qaAddBtn, 5);
            qaGrid.Children.Add(_qaAddBtn);

            _qaDetailBtn = GlassControlStyles.CreateGlassButton("详情",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(10, 5, 10, 5), 7);
            _qaDetailBtn.Margin = new Thickness(6, 0, 0, 0);
            _qaDetailBtn.ToolTip = "填写备注、提醒时间或添加图片附件";
            _qaDetailBtn.Click += delegate
            {
                int q = _quickQuadBox.SelectedIndex == 4 ? 0 : (_quickQuadBox.SelectedIndex + 1);
                var draft = new MemoTask
                {
                    Title = (_quickTitleBox.Text ?? "").Trim(),
                    Quadrant = q,
                    DeadlineIso = MemoTask.FormatIso(ResolveQuickDdl(_quickDdlBox.SelectedIndex))
                };
                if (_controller.OpenNewTaskDialog(draft, this))
                {
                    _quickTitleBox.Text = "";
                    _quickDdlBox.SelectedIndex = 0;
                }
            };
            Grid.SetColumn(_qaDetailBtn, 6);
            qaGrid.Children.Add(_qaDetailBtn);

            _quickAddBar.Child = qaGrid;
            Grid.SetRow(_quickAddBar, 1);
            _tasksView.Children.Add(_quickAddBar);

            // Body host with Quadrants, Schedule, and inline right-side Detail Drawer
            var bodyHost = new Grid { ClipToBounds = true };
            BuildQuadrantsSubView();
            BuildScheduleSubView();

            _taskDetailDrawer = new TaskDetailDrawer(_controller);
            Panel.SetZIndex(_taskDetailDrawer, 120);
            _taskDetailDrawer.DrawerClosed += delegate
            {
                if (!string.IsNullOrEmpty(_selectedTaskId))
                {
                    _selectedTaskId = "";
                    RefreshTaskViews();
                }
            };
            _taskDetailDrawer.OpenAdvancedDialogRequested += delegate(MemoTask t)
            {
                _controller.OpenEditTaskDialog(t, this);
                if (_taskDetailDrawer != null) _taskDetailDrawer.RefreshIfOpen();
            };

            bodyHost.Children.Add(_quadrantsHost);
            bodyHost.Children.Add(_scheduleView);
            bodyHost.Children.Add(_taskDetailDrawer);
            Grid.SetRow(bodyHost, 2);
            _tasksView.Children.Add(bodyHost);
        }

        private void BuildQuadrantsSubView()
        {
            _quadrantsHost = new Grid { ClipToBounds = true };
            _quadrantsView = new Grid();
            _quadrantsView.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _quadrantsView.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _quadrantsView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _quadrantsView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            for (int q = 1; q <= 4; q++)
            {
                int quadrant = q;
                var card = new Border
                {
                    CornerRadius = new CornerRadius(11),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(q % 2 == 1 ? 0 : 5, q <= 2 ? 0 : 5, q % 2 == 1 ? 5 : 0, q <= 2 ? 5 : 0),
                    Tag = "quadCard_" + q
                };
                _quadCards[q - 1] = card;

                var dock = new DockPanel();
                var qHeader = new Border
                {
                    CornerRadius = new CornerRadius(10, 10, 0, 0),
                    Padding = new Thickness(11, 6, 8, 6),
                    Tag = "quadHeader_" + q
                };
                _quadHeaders[q - 1] = qHeader;
                var qhd = new DockPanel();
                var titleLbl = new TextBlock
                {
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = "quadTitle_" + q
                };
                _quadCountLabels[q - 1] = titleLbl;
                DockPanel.SetDock(titleLbl, Dock.Left);
                qhd.Children.Add(titleLbl);

                var qBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                var pinOutBtn = GlassControlStyles.CreateIconButton(Icons.Make("pin", 12, Brushes.Black), Brushes.Transparent, Brushes.Black, null, new Thickness(6, 3, 6, 3), 6);
                pinOutBtn.ToolTip = "在桌面单独贴出一张同步此象限的便签";
                pinOutBtn.Click += delegate { _controller.PinOrShowQuadrantSticky(quadrant); };
                _quadPinBtns[q - 1] = pinOutBtn;

                var addQBtn = GlassControlStyles.CreateIconButton(Icons.Make("plus", 12.5, Brushes.Black), Brushes.Transparent, Brushes.Black, null, new Thickness(6, 3, 6, 3), 6);
                addQBtn.ToolTip = "在此象限新建待办";
                addQBtn.Click += delegate { _controller.OpenNewTaskDialog(new MemoTask { Quadrant = quadrant }, this); };
                _quadAddBtns[q - 1] = addQBtn;

                qBtns.Children.Add(pinOutBtn);
                qBtns.Children.Add(addQBtn);
                qhd.Children.Add(qBtns);
                qHeader.Child = qhd;
                DockPanel.SetDock(qHeader, Dock.Top);
                dock.Children.Add(qHeader);

                var scrollerHost = new Grid();
                var scroller = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Padding = new Thickness(8, 6, 8, 8)
                };
                var listPanel = new StackPanel();
                _quadListPanels[q - 1] = listPanel;
                _quadScrollers[q - 1] = scroller;
                scroller.Content = listPanel;
                scrollerHost.Children.Add(scroller);

                // Quadrant overflow hint pill ("下方还有 N 项")
                var ovText = new TextBlock
                {
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold
                };
                var ovPill = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(9, 2, 9, 2),
                    Margin = new Thickness(0, 0, 0, 6),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Cursor = Cursors.Hand,
                    Visibility = Visibility.Collapsed,
                    Child = ovText
                };
                int capQIdx = q - 1;
                ovPill.MouseLeftButtonUp += delegate
                {
                    ScrollViewer sv = _quadScrollers[capQIdx];
                    if (sv != null) sv.ScrollToVerticalOffset(Math.Min(sv.ScrollableHeight, sv.VerticalOffset + 120));
                };
                _quadOverflowHints[q - 1] = ovPill;
                _quadOverflowTexts[q - 1] = ovText;
                scrollerHost.Children.Add(ovPill);

                scroller.ScrollChanged += delegate { UpdateQuadrantOverflowHint(capQIdx); };
                scroller.SizeChanged += delegate { UpdateQuadrantOverflowHint(capQIdx); };

                dock.Children.Add(scrollerHost);
                card.Child = dock;
                Grid.SetRow(card, (q - 1) / 2);
                Grid.SetColumn(card, (q - 1) % 2);
                _quadrantsView.Children.Add(card);
            }

            _quadDragOverlayCanvas = new Canvas
            {
                IsHitTestVisible = false,
                ClipToBounds = true
            };
            Panel.SetZIndex(_quadDragOverlayCanvas, 90);

            _quadrantsHost.Children.Add(_quadrantsView);
            _quadrantsHost.Children.Add(_quadDragOverlayCanvas);

            _quadrantsHost.MouseMove += OnTaskDragMouseMove;
            _quadrantsHost.MouseLeftButtonUp += OnTaskDragMouseUp;
            _quadrantsHost.LostMouseCapture += OnTaskDragLostCapture;
        }

        private void UpdateQuadrantOverflowHint(int qIdx)
        {
            if (qIdx < 0 || qIdx >= 4) return;
            ScrollViewer sv = _quadScrollers[qIdx];
            Border pill = _quadOverflowHints[qIdx];
            TextBlock tb = _quadOverflowTexts[qIdx];
            StackPanel panel = _quadListPanels[qIdx];
            if (sv == null || pill == null || tb == null || panel == null) return;

            if (sv.ScrollableHeight <= 6 || sv.VerticalOffset >= sv.ScrollableHeight - 6)
            {
                pill.Visibility = Visibility.Collapsed;
                return;
            }

            double viewBottom = sv.VerticalOffset + sv.ViewportHeight;
            int hiddenBelow = 0;
            for (int i = 0; i < panel.Children.Count; i++)
            {
                FrameworkElement fe = panel.Children[i] as FrameworkElement;
                if (fe == null || fe.ActualHeight <= 0) continue;
                try
                {
                    Point pt = fe.TransformToAncestor(panel).Transform(new Point(0, fe.ActualHeight * 0.6));
                    if (pt.Y > viewBottom) hiddenBelow++;
                }
                catch { }
            }
            if (hiddenBelow <= 0) hiddenBelow = 1;
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 0.96);
            pill.Background = pal.PopupBg;
            pill.BorderBrush = pal.Border;
            tb.Foreground = pal.TextSecondary;
            tb.Text = string.Format("下方还有 {0} 项", hiddenBelow);
            pill.Visibility = Visibility.Visible;
        }

        private void OnTaskDragMouseMove(object sender, MouseEventArgs e)
        {
            if (_taskPressed != null && _taskDragging == null && e.LeftButton == MouseButtonState.Pressed)
            {
                Point pos = e.GetPosition(_quadrantsHost);
                Vector diff = pos - _taskDragStartPoint;
                if (Math.Abs(diff.X) >= 6 || Math.Abs(diff.Y) >= 6)
                {
                    StartTaskQuadrantDrag(_taskPressed, _taskPressedCard, pos);
                }
            }

            if (_taskDragging == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                FinishTaskQuadrantDrag(false);
                return;
            }
            Point hostPos = e.GetPosition(_quadrantsHost);
            PositionTaskDragGhost(hostPos);
            UpdateTaskDropTargetHighlight(hostPos);
        }

        private void OnTaskDragMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_taskDragging != null)
            {
                Point hostPos = e.GetPosition(_quadrantsHost);
                UpdateTaskDropTargetHighlight(hostPos);
                FinishTaskQuadrantDrag(true);
                e.Handled = true;
            }
            else if (_taskPressed != null)
            {
                MemoTask clicked = _taskPressed;
                _taskPressed = null;
                _taskPressedCard = null;
                OpenTaskDrawer(clicked);
            }
        }

        private void OnTaskDragLostCapture(object sender, MouseEventArgs e)
        {
            if (_taskDragging != null)
            {
                FinishTaskQuadrantDrag(false);
            }
        }

        private void StartTaskQuadrantDrag(MemoTask task, Border sourceCard, Point hostPos)
        {
            if (task == null || sourceCard == null || _quadDragOverlayCanvas == null) return;
            _taskDragging = task;
            _taskDragSourceCard = sourceCard;
            _taskPressed = null;
            _taskPressedCard = null;
            _taskDragSourceCard.Opacity = 0.28;

            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 0.98);
            QuadrantVisual qv = ThemeService.GetQuadrantVisual(task.Quadrant, pal.IsDark);
            double gw = Math.Max(160, Math.Min(300, sourceCard.ActualWidth > 40 ? sourceCard.ActualWidth : 220));

            _taskDragGhost = new Border
            {
                Width = gw,
                Background = pal.PopupBg,
                BorderBrush = ThemeService.BrushFromHex(qv.AccentHex),
                BorderThickness = new Thickness(3, 1, 1, 1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 18,
                    ShadowDepth = 6,
                    Opacity = pal.IsDark ? 0.45 : 0.24
                },
                Child = new TextBlock
                {
                    Text = task.Title,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.TextPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            };
            _quadDragOverlayCanvas.Children.Clear();
            _quadDragOverlayCanvas.Children.Add(_taskDragGhost);
            PositionTaskDragGhost(hostPos);
            _quadrantsHost.CaptureMouse();
            UpdateTaskDropTargetHighlight(hostPos);
        }

        private void PositionTaskDragGhost(Point hostPos)
        {
            if (_taskDragGhost == null) return;
            double gw = _taskDragGhost.Width > 0 ? _taskDragGhost.Width : 200;
            Canvas.SetLeft(_taskDragGhost, hostPos.X - gw * 0.4);
            Canvas.SetTop(_taskDragGhost, hostPos.Y - 16);
        }

        private void UpdateTaskDropTargetHighlight(Point hostPos)
        {
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 1.0);
            int hitQ = 0;
            double hw = _quadrantsHost.ActualWidth;
            double hh = _quadrantsHost.ActualHeight;
            if (hw > 10 && hh > 10 && hostPos.X >= 0 && hostPos.X <= hw && hostPos.Y >= 0 && hostPos.Y <= hh)
            {
                int col = hostPos.X < hw * 0.5 ? 0 : 1;
                int row = hostPos.Y < hh * 0.5 ? 0 : 1;
                hitQ = row * 2 + col + 1;
            }
            _taskHoverQuadrant = hitQ;

            for (int i = 0; i < 4; i++)
            {
                Border c = _quadCards[i];
                if (c == null) continue;
                bool isTarget = (i + 1) == hitQ && _taskDragging != null && _taskDragging.Quadrant != hitQ;
                c.BorderBrush = isTarget ? pal.AccentBg : pal.Border;
                c.BorderThickness = isTarget ? new Thickness(2) : new Thickness(1);
            }
        }

        private void FinishTaskQuadrantDrag(bool commit)
        {
            MemoTask dragged = _taskDragging;
            int targetQ = _taskHoverQuadrant;
            _taskDragging = null;
            _taskPressed = null;
            _taskPressedCard = null;
            _taskHoverQuadrant = 0;

            if (_quadrantsHost != null && _quadrantsHost.IsMouseCaptured)
            {
                try { _quadrantsHost.ReleaseMouseCapture(); } catch { }
            }
            if (_quadDragOverlayCanvas != null) _quadDragOverlayCanvas.Children.Clear();
            _taskDragGhost = null;
            if (_taskDragSourceCard != null)
            {
                _taskDragSourceCard.Opacity = 1.0;
                _taskDragSourceCard = null;
            }

            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 1.0);
            for (int i = 0; i < 4; i++)
            {
                if (_quadCards[i] != null)
                {
                    _quadCards[i].BorderBrush = pal.Border;
                    _quadCards[i].BorderThickness = new Thickness(1);
                }
            }

            if (commit && dragged != null && targetQ >= 1 && targetQ <= 4 && targetQ != dragged.Quadrant)
            {
                _controller.MoveTaskQuadrant(dragged.Id, targetQ);
            }
        }

        private void OpenTaskDrawer(MemoTask task)
        {
            if (task == null || _taskDetailDrawer == null) return;
            if (_drawerThemeDirty)
            {
                _taskDetailDrawer.ApplyTheme(
                    ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity),
                    ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize));
                _drawerThemeDirty = false;
            }
            _selectedTaskId = task.Id;
            _taskDetailDrawer.OpenForTask(task);
            RefreshTaskViews();
        }

        private void BuildScheduleSubView()
        {
            _scheduleView = new Grid { Visibility = Visibility.Collapsed };
            _scheduleView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _scheduleView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var filterBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            _searchBox = new TextBox
            {
                Width = 200,
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 8, 4),
                ToolTip = "按关键词筛选日程 (Ctrl+K)"
            };
            _searchBox.TextChanged += delegate { RefreshTaskViews(); };

            _filterCombo = new ComboBox { Width = 138, Margin = new Thickness(0, 0, 8, 4) };
            _filterCombo.Items.Add("未完成待办");
            _filterCombo.Items.Add("临近/已逾期 DDL");
            _filterCombo.Items.Add("未分类(待AI整理)");
            _filterCombo.Items.Add("全部事项");
            _filterCombo.Items.Add("已完成事项");
            _filterCombo.SelectedIndex = 0;
            _filterCombo.SelectionChanged += delegate { RefreshTaskViews(); };

            _sortCombo = new ComboBox { Width = 158, Margin = new Thickness(0, 0, 8, 4) };
            _sortCombo.Items.Add(new ComboBoxItem { Content = "排序：AI 综合优先", Tag = "ai" });
            _sortCombo.Items.Add(new ComboBoxItem { Content = "排序：DDL 最近优先", Tag = "ddl" });
            _sortCombo.Items.Add(new ComboBoxItem { Content = "排序：四象限顺序", Tag = "quadrant" });
            _sortCombo.Items.Add(new ComboBoxItem { Content = "排序：最新创建", Tag = "created" });
            SelectSortComboValue(_controller.Config.SortBy);
            _sortCombo.SelectionChanged += delegate
            {
                var item = _sortCombo.SelectedItem as ComboBoxItem;
                if (item != null && item.Tag != null)
                {
                    _controller.Config.SortBy = item.Tag.ToString();
                    _controller.ScheduleConfigSave();
                    _controller.RefreshAllViews();
                }
            };

            _clearDoneBtn = GlassControlStyles.CreateGlassButton("清理已完成",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(10, 4, 10, 4), 7);
            _clearDoneBtn.Margin = new Thickness(0, 0, 0, 4);
            _clearDoneBtn.ToolTip = "立即清理已完成待办（支持 Ctrl+Z 撤销）";
            _clearDoneBtn.Click += delegate { _controller.ClearCompletedTasks(); };

            filterBar.Children.Add(_searchBox);
            filterBar.Children.Add(_filterCombo);
            filterBar.Children.Add(_sortCombo);
            filterBar.Children.Add(_clearDoneBtn);
            Grid.SetRow(filterBar, 0);
            _scheduleView.Children.Add(filterBar);

            var scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _scheduleListPanel = new StackPanel();
            scroller.Content = _scheduleListPanel;
            Grid.SetRow(scroller, 1);
            _scheduleView.Children.Add(scroller);
        }

        private void SetTasksSubMode(int mode)
        {
            if (mode == _tasksSubMode) return;
            _tasksSubMode = mode;
            _quadrantsHost.Visibility = mode == 0 ? Visibility.Visible : Visibility.Collapsed;
            _scheduleView.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
            if (mode == 1 && _scheduleDirty) RebuildScheduleList();

            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);
            UpdateTasksSubModeStyles(pal, scale);

            UIElement target = mode == 0 ? (UIElement)_quadrantsHost : _scheduleView;
            SpringAnimationHelper.AnimateViewTransition(target, mode == 0 ? -6.0 : 6.0, 125);
        }

        private void UpdateTasksSubModeStyles(ThemePalette pal, UiScaleMetrics scale)
        {
            if (_tasksSubQuadBtn != null)
            {
                bool active = _tasksSubMode == 0;
                _tasksSubQuadBtn.Background = active ? pal.ActivePillGlassBg : Brushes.Transparent;
                _tasksSubQuadBtn.Foreground = active ? pal.TextPrimary : pal.TextSecondary;
                _tasksSubQuadBtn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            }
            if (_tasksSubListBtn != null)
            {
                bool active = _tasksSubMode == 1;
                _tasksSubListBtn.Background = active ? pal.ActivePillGlassBg : Brushes.Transparent;
                _tasksSubListBtn.Foreground = active ? pal.TextPrimary : pal.TextSecondary;
                _tasksSubListBtn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            }
        }

        private void SelectSortComboValue(string sortBy)
        {
            if (_sortCombo == null) return;
            for (int i = 0; i < _sortCombo.Items.Count; i++)
            {
                var item = _sortCombo.Items[i] as ComboBoxItem;
                if (item != null && string.Equals(item.Tag as string, sortBy, StringComparison.Ordinal))
                {
                    _sortCombo.SelectedIndex = i;
                    return;
                }
            }
            _sortCombo.SelectedIndex = 0;
        }

        private void UpdateQuickAddBarModeVisuals(ThemePalette pal)
        {
            if (pal == null) pal = ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity);
            if (_qaModeToggleBtn != null)
            {
                if (_quickAiMode)
                {
                    _qaModeToggleBtn.Background = ThemeService.BrushFromHexAlpha(pal.AccentBgHex, pal.IsDark ? (byte)54 : (byte)28);
                    _qaModeToggleBtn.BorderBrush = ThemeService.BrushFromHexAlpha(pal.AccentBgHex, 110);
                    _qaModeToggleBtn.BorderThickness = new Thickness(1);
                    _qaModeToggleBtn.Content = Icons.MakeIconText("sparkles", "AI", pal.AccentBg, 12.5, 11.5, 4);
                }
                else
                {
                    _qaModeToggleBtn.Background = pal.HoverBg;
                    _qaModeToggleBtn.BorderBrush = pal.Border;
                    _qaModeToggleBtn.BorderThickness = new Thickness(1);
                    _qaModeToggleBtn.Content = Icons.MakeIconText("plus", "速记", pal.TextSecondary, 12.5, 11.5, 3);
                }
            }
            if (_quickPlaceholder != null)
            {
                _quickPlaceholder.Foreground = pal.TextSecondary;
                _quickPlaceholder.Text = _quickAiMode
                    ? "直接输入想法、日程或粘贴通知，按 Enter 由 AI 自动识别待办与 DDL…"
                    : "输入待办内容，按 Enter 快速添加到选定象限 (Ctrl+N)";
                _quickPlaceholder.Visibility = (_quickTitleBox == null || string.IsNullOrEmpty(_quickTitleBox.Text))
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            if (_quickQuadBox != null)
            {
                _quickQuadBox.Visibility = _quickAiMode ? Visibility.Collapsed : Visibility.Visible;
            }
            if (_quickDdlBox != null)
            {
                _quickDdlBox.Visibility = _quickAiMode ? Visibility.Collapsed : Visibility.Visible;
            }
            if (_qaVisualExtractBtn != null)
            {
                _qaVisualExtractBtn.Background = pal.HoverBg;
                _qaVisualExtractBtn.BorderBrush = pal.Border;
                _qaVisualExtractBtn.BorderThickness = new Thickness(1);
                _qaVisualExtractBtn.Content = Icons.Make("image", 13.5, pal.TextPrimary);
            }
            if (_qaAddBtn != null && !_quickAiBusy)
            {
                _qaAddBtn.Background = pal.AccentBg;
                _qaAddBtn.Foreground = pal.AccentFg;
                if (_quickAiMode)
                {
                    _qaAddBtn.Content = Icons.MakeIconText("sparkles", "AI 添加", pal.AccentFg, 12.5, 12, 4);
                }
                else
                {
                    _qaAddBtn.Content = "添加";
                }
            }
        }

        private async void SubmitQuickInputAsync()
        {
            if (_quickAiBusy) return;
            string raw = (_quickTitleBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return;

            if (!_quickAiMode)
            {
                AddQuickTask();
                return;
            }

            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity);
            if (string.IsNullOrWhiteSpace(_controller.Config.AiApiKey))
            {
                AddQuickTask();
                if (_aiStatusBanner != null)
                {
                    _aiStatusBanner.Text = "尚未配置 AI Key，已按普通待办直接添加（到左侧「AI 助手」填入 Key 即可开启自然语言自动拆解）。";
                    _aiStatusBanner.Foreground = pal.TextSecondary;
                    _aiStatusBanner.Visibility = Visibility.Visible;
                }
                return;
            }

            _quickAiBusy = true;
            if (_qaAddBtn != null)
            {
                _qaAddBtn.IsEnabled = false;
                _qaAddBtn.Content = Icons.MakeIconText("sparkles", "解析中…", pal.AccentFg, 12.5, 12, 4);
            }
            if (_aiStatusBanner != null)
            {
                _aiStatusBanner.Text = "AI 正在解析输入内容并自动归类四象限与 DDL…";
                _aiStatusBanner.Foreground = pal.AccentBg;
                _aiStatusBanner.Visibility = Visibility.Visible;
            }

            try
            {
                TimetableData tt = _controller.Data != null ? _controller.Data.Timetable : null;
                AiChatExtractOutcome outcome = await AiSortService.ExtractTasksFromMultimodalAsync(
                    _controller.Config, raw, null, DateTime.Now, tt);

                if (outcome.Success && outcome.Tasks != null && outcome.Tasks.Count > 0)
                {
                    var created = new List<MemoTask>();
                    for (int i = 0; i < outcome.Tasks.Count; i++)
                    {
                        AiExtractedTask t = outcome.Tasks[i];
                        if (t == null || string.IsNullOrWhiteSpace(t.Title)) continue;
                        created.Add(new MemoTask
                        {
                            Title = t.Title.Trim(),
                            Notes = t.Notes ?? "",
                            DeadlineIso = t.DeadlineIso ?? "",
                            RemindAtIso = t.RemindAtIso ?? "",
                            Quadrant = (t.Quadrant >= 1 && t.Quadrant <= 4) ? t.Quadrant : 2,
                            AiReason = t.Reason ?? ""
                        });
                    }

                    if (created.Count > 0)
                    {
                        _controller.AddTasksBatch(created);
                        _quickTitleBox.Text = "";
                        if (_aiStatusBanner != null)
                        {
                            _aiStatusBanner.Text = string.Format("AI 已自动解析并添加 {0} 条待办。", created.Count);
                            _aiStatusBanner.Foreground = ThemeService.BrushFromHex("#059669");
                            _aiStatusBanner.Visibility = Visibility.Visible;
                        }
                        return;
                    }
                }

                if (_aiStatusBanner != null)
                {
                    string err = string.IsNullOrWhiteSpace(outcome.ErrorMessage) ? "未能识别出待办事项" : outcome.ErrorMessage;
                    _aiStatusBanner.Text = err + "（可点左侧切换为「速记」直接添加）";
                    _aiStatusBanner.Foreground = ThemeService.BrushFromHex("#DC2626");
                    _aiStatusBanner.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex)
            {
                if (_aiStatusBanner != null)
                {
                    _aiStatusBanner.Text = "AI 解析异常：" + ex.Message + "（可点左侧切换为「速记」直接添加）";
                    _aiStatusBanner.Foreground = ThemeService.BrushFromHex("#DC2626");
                    _aiStatusBanner.Visibility = Visibility.Visible;
                }
            }
            finally
            {
                _quickAiBusy = false;
                if (_qaAddBtn != null) _qaAddBtn.IsEnabled = true;
                UpdateQuickAddBarModeVisuals(ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity));
            }
        }

        private void AddQuickTask()
        {
            string title = (_quickTitleBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(title)) return;

            int q = _quickQuadBox.SelectedIndex == 4 ? 0 : MemoTask.ClampQuadrant(_quickQuadBox.SelectedIndex + 1);
            var task = new MemoTask
            {
                Title = title,
                Quadrant = q,
                DeadlineIso = MemoTask.FormatIso(ResolveQuickDdl(_quickDdlBox.SelectedIndex))
            };
            _quickTitleBox.Text = "";
            _quickDdlBox.SelectedIndex = 0;
            _controller.AddTask(task);
        }

        private static DateTime? ResolveQuickDdl(int index)
        {
            DateTime now = DateTime.Now;
            switch (index)
            {
                case 1: return now.AddHours(1);
                case 2: return DateTime.Today.AddHours(18);
                case 3: return DateTime.Today.AddHours(23).AddMinutes(59);
                case 4: return DateTime.Today.AddDays(1).AddHours(12);
                case 5: return DateTime.Today.AddDays(1).AddHours(23).AddMinutes(59);
                case 6: return DateTime.Today.AddDays(3).AddHours(20);
                default: return null;
            }
        }

        public void TriggerAiSortFromOutside()
        {
            OnAiSortClicked(this, new RoutedEventArgs());
        }

        private async void OnAiSortClicked(object sender, RoutedEventArgs e)
        {
            if (_activeTabIndex == 4) SaveAiInputsToConfig();

            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity);
            if (_aiSortBtn != null)
            {
                _aiSortBtn.IsEnabled = false;
                _aiSortBtn.Content = Icons.MakeIconText("sparkles", "评估中…", pal.TextSecondary, 13, 11.5, 5);
            }
            _aiStatusBanner.Text = "正在调用 " + _controller.Config.AiModel + " 分析任务紧迫度与四象限…";
            _aiStatusBanner.Foreground = pal.AccentBg;
            _aiStatusBanner.Visibility = Visibility.Visible;

            try
            {
                AiSortOutcome outcome = await _controller.RunAiSortAsync();
                if (outcome.Success)
                {
                    _aiStatusBanner.Text = string.Format("已完成 {0} 条待办的四象限与优先级排序（可点击「撤销」恢复）。", outcome.Items.Count);
                    _aiStatusBanner.Foreground = ThemeService.BrushFromHex("#059669");
                }
                else
                {
                    _aiStatusBanner.Text = outcome.ErrorMessage;
                    _aiStatusBanner.Foreground = ThemeService.BrushFromHex("#DC2626");
                }
            }
            catch (Exception ex)
            {
                _aiStatusBanner.Text = "AI 排序异常：" + ex.Message;
                _aiStatusBanner.Foreground = ThemeService.BrushFromHex("#DC2626");
            }
            finally
            {
                ThemePalette pNow = ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity);
                if (_aiSortBtn != null)
                {
                    _aiSortBtn.IsEnabled = true;
                    _aiSortBtn.Content = Icons.MakeIconText("sparkles", "AI 排序", pNow.TextPrimary, 13, 11.5, 5);
                }
                if (_undoAiBtn != null)
                {
                    _undoAiBtn.Visibility = _controller.CanUndoAiSort ? Visibility.Visible : Visibility.Collapsed;
                }
                if (_aiViewUndoBtn != null)
                {
                    _aiViewUndoBtn.Visibility = _controller.CanUndoAiSort ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }

        private void AddStatsChip(string text, Brush fg, bool clickable, string tooltip, Action onClick)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center
            };
            var bd = new Border
            {
                Padding = new Thickness(6, 2, 6, 2),
                CornerRadius = new CornerRadius(5),
                Background = Brushes.Transparent,
                Cursor = clickable ? Cursors.Hand : Cursors.Arrow,
                ToolTip = tooltip,
                Child = tb
            };
            if (clickable && onClick != null)
            {
                bd.MouseLeftButtonUp += delegate { onClick(); };
            }
            _tasksStatsWrap.Children.Add(bd);
        }

        private void AddStatsDot(ThemePalette pal)
        {
            _tasksStatsWrap.Children.Add(new TextBlock
            {
                Text = "·",
                FontSize = 11.5,
                Foreground = pal.TextSecondary,
                Margin = new Thickness(2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        public void RefreshTaskViews()
        {
            RefreshTaskViews(false);
        }

        private void RefreshTaskViews(bool skipSidebarSync)
        {
            _settingsInputsDirty = true;
            AppData data = _controller.Data;
            AppConfig cfg = _controller.Config;
            ThemePalette pal = ThemeService.GetPalette(cfg.PanelTheme, cfg.PanelOpacity);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(cfg.UiScale, cfg.PanelFontSize);
            DateTime now = DateTime.Now;

            int pendingCount = data.Tasks.Count(t => !t.Completed);
            int completedCount = data.Tasks.Count(t => t.Completed);
            int urgentOrOverdue = data.Tasks.Count(t =>
            {
                if (t.Completed) return false;
                return t.GetDeadlineDisplay(now).UrgencyLevel >= 3;
            });
            int curWeek = (cfg.MisEnabled && data.Timetable != null) ? data.Timetable.GetWeekNumberForDate(now) : 0;
            List<CourseItem> todayCourses = (cfg.MisEnabled && data.Timetable != null)
                ? data.Timetable.GetCoursesForDate(now)
                : new List<CourseItem>();

            _headerSummaryText.Text = string.Format("{0}{1} 条待办{2}",
                curWeek >= 1 ? string.Format("第{0}周 · ", curWeek) : "",
                pendingCount,
                urgentOrOverdue > 0 ? string.Format(" · {0} 临近/逾期", urgentOrOverdue) : "");

            // Single-line compact stats strip
            if (_tasksStatsWrap != null)
            {
                _tasksStatsWrap.Children.Clear();
                AddStatsChip(string.Format("待办 {0}", pendingCount), pal.TextPrimary, true, "查看未完成待办列表", delegate
                {
                    _filterCombo.SelectedIndex = 0;
                    SetTasksSubMode(1);
                });
                AddStatsDot(pal);
                AddStatsChip(
                    string.Format("临近/超时 {0}", urgentOrOverdue),
                    urgentOrOverdue > 0 ? ThemeService.BrushFromHex("#DC2626") : pal.TextSecondary,
                    true,
                    "筛选临近或已逾期 DDL",
                    delegate
                    {
                        _filterCombo.SelectedIndex = 1;
                        SetTasksSubMode(1);
                    });
                if (cfg.MisEnabled && data.Timetable != null && data.Timetable.Courses.Count > 0)
                {
                    AddStatsDot(pal);
                    AddStatsChip(string.Format("今日课 {0}", todayCourses.Count), pal.AccentBg, true, "查看每周课表", delegate { SwitchTab(1); });
                }
                AddStatsDot(pal);
                AddStatsChip(string.Format("已完成 {0}", completedCount), pal.TextSecondary, true, "查看已完成事项", delegate
                {
                    _filterCombo.SelectedIndex = 4;
                    SetTasksSubMode(1);
                });

                if (cfg.MisEnabled && cfg.ShowTodayCoursesInQuadrants && todayCourses.Count > 0)
                {
                    string nowHm = now.ToString("HH:mm");
                    CourseItem nextCourse = todayCourses.FirstOrDefault(c => string.Compare(data.Timetable.GetCourseEndTime(c), nowHm, StringComparison.Ordinal) >= 0) ?? todayCourses[0];
                    string cStart = data.Timetable.GetCourseStartTime(nextCourse);
                    string cEnd = data.Timetable.GetCourseEndTime(nextCourse);
                    string chipText = string.Format("{0} {1}{2}", cStart, nextCourse.Name, string.IsNullOrWhiteSpace(nextCourse.Location) ? "" : (" @" + nextCourse.Location));
                    var courseChip = GlassControlStyles.CreateGlassButton(chipText, pal.HoverBg, pal.TextSecondary, pal.Border, 11, new Thickness(7, 1.5, 7, 1.5), 5);
                    courseChip.Margin = new Thickness(10, 0, 0, 0);
                    courseChip.ToolTip = "点击为此课程快速新建作业 / 备忘";
                    courseChip.Click += delegate
                    {
                        var draft = new MemoTask
                        {
                            Title = nextCourse.Name + " ",
                            Notes = string.IsNullOrWhiteSpace(nextCourse.Location) ? "" : ("教室：" + nextCourse.Location),
                            Quadrant = 2,
                            DeadlineIso = now.ToString("yyyy-MM-dd") + " " + cEnd
                        };
                        _controller.OpenNewTaskDialog(draft, this);
                    };
                    _tasksStatsWrap.Children.Add(courseChip);
                }
            }

            if (!skipSidebarSync)
            {
                UpdateSidebarNavContents();
            }
            if (_taskDetailDrawer != null)
            {
                _taskDetailDrawer.RefreshIfOpen();
            }

            _scheduleDirty = true;
            _timetableDirty = true;
            _stickiesDirty = true;
            _parcelsDirty = true;
            if (_activeTabIndex == 1) RefreshTimetableView();
            if (_activeTabIndex == 3) RefreshParcelsView();

            for (int q = 1; q <= 4; q++)
            {
                QuadrantVisual qv = ThemeService.GetQuadrantVisual(q, pal.IsDark);
                Border card = _quadCards[q - 1];
                Border qHeader = _quadHeaders[q - 1];
                if (card != null)
                {
                    card.Background = ThemeService.BrushFromHexAlpha(qv.SoftBgHex, 235);
                    card.BorderBrush = pal.Border;
                    card.BorderThickness = new Thickness(1);
                }
                if (qHeader != null)
                {
                    qHeader.Background = ThemeService.BrushFromHexAlpha(qv.HeaderBgHex, 235);
                }

                List<MemoTask> qTasks = _controller.SortTaskList(
                    data.Tasks.Where(t => !t.Completed && t.Quadrant == q).ToList());
                Brush badgeFg = ThemeService.BrushFromHex(qv.BadgeFgHex);
                _quadCountLabels[q - 1].Text = string.Format("{0} ({1})", qv.Title, qTasks.Count);
                _quadCountLabels[q - 1].Foreground = badgeFg;
                _quadCountLabels[q - 1].FontSize = Math.Max(12, scale.FontSize - 0.5);
                _quadPinBtns[q - 1].Content = Icons.MakeIconText("pin", "贴出", badgeFg, 11.5, Math.Max(10.5, scale.SmallFontSize), 3);
                _quadAddBtns[q - 1].Content = Icons.Make("plus", 13, badgeFg);

                StackPanel panel = _quadListPanels[q - 1];
                panel.Children.Clear();
                if (qTasks.Count == 0)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = "拖拽待办到此，或点右上角 + 新建",
                        FontFamily = ThemeService.AppFontFamily,
                        FontSize = scale.SmallFontSize,
                        Foreground = pal.TextSecondary,
                        Margin = new Thickness(4, 14, 4, 4)
                    });
                }
                else
                {
                    for (int i = 0; i < qTasks.Count; i++)
                    {
                        panel.Children.Add(BuildTaskCard(qTasks[i], pal, scale, now, false));
                    }
                }
            }

            if (_activeTabIndex == 0 && _tasksSubMode == 1)
            {
                RebuildScheduleList();
            }

            Dispatcher.BeginInvoke(new Action(delegate
            {
                for (int i = 0; i < 4; i++) UpdateQuadrantOverflowHint(i);
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void RebuildScheduleList()
        {
            _scheduleDirty = false;
            AppData data = _controller.Data;
            AppConfig cfg = _controller.Config;
            ThemePalette pal = ThemeService.GetPalette(cfg.PanelTheme, cfg.PanelOpacity);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(cfg.UiScale, cfg.PanelFontSize);
            DateTime now = DateTime.Now;

            _scheduleListPanel.Children.Clear();
            string kw = (_searchBox.Text ?? "").Trim().ToLowerInvariant();
            int fIdx = _filterCombo.SelectedIndex;

            IEnumerable<MemoTask> query = data.Tasks;
            if (fIdx == 0) query = query.Where(t => !t.Completed);
            else if (fIdx == 1) query = query.Where(t => !t.Completed && t.GetDeadlineDisplay(now).UrgencyLevel >= 2);
            else if (fIdx == 2) query = query.Where(t => !t.Completed && t.Quadrant == 0);
            else if (fIdx == 4) query = query.Where(t => t.Completed);

            if (!string.IsNullOrEmpty(kw))
            {
                query = query.Where(t =>
                    (t.Title ?? "").ToLowerInvariant().Contains(kw) ||
                    (t.Notes ?? "").ToLowerInvariant().Contains(kw) ||
                    (t.AiReason ?? "").ToLowerInvariant().Contains(kw));
            }

            List<MemoTask> list = _controller.SortTaskList(query.ToList());
            if (list.Count == 0)
            {
                _scheduleListPanel.Children.Add(new TextBlock
                {
                    Text = "当前筛选条件下没有匹配的日程。",
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = scale.FontSize,
                    Foreground = pal.TextSecondary,
                    Margin = new Thickness(8, 18, 8, 8)
                });
            }
            else
            {
                for (int i = 0; i < list.Count; i++)
                {
                    _scheduleListPanel.Children.Add(BuildTaskCard(list[i], pal, scale, now, true));
                }
            }
        }

        private UIElement BuildTaskCard(MemoTask task, ThemePalette pal, UiScaleMetrics scale, DateTime now, bool wideRow)
        {
            QuadrantVisual qv = ThemeService.GetQuadrantVisual(task.Quadrant, pal.IsDark);
            DeadlineDisplayInfo ddl = task.GetDeadlineDisplay(now);
            bool isSelected = !string.IsNullOrEmpty(_selectedTaskId) && string.Equals(_selectedTaskId, task.Id, StringComparison.Ordinal);

            var card = new Border
            {
                Background = pal.SurfaceBg,
                BorderBrush = isSelected ? pal.AccentBg : pal.Border,
                BorderThickness = isSelected ? new Thickness(1.5) : new Thickness(1),
                CornerRadius = new CornerRadius(Math.Max(7, scale.CornerRadius - 1)),
                Margin = new Thickness(0, 0, 0, 5),
                Cursor = Cursors.Hand,
                ClipToBounds = true
            };

            var shell = new Grid();
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3.5) });
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left 3.5px Quadrant color bar
            var strip = new Border
            {
                Background = ThemeService.BrushFromHex(qv.AccentHex),
                CornerRadius = new CornerRadius(6, 0, 0, 6)
            };
            Grid.SetColumn(strip, 0);
            shell.Children.Add(strip);

            var grid = new Grid { Margin = new Thickness(8, 7, 6, 7) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Circular check button
            var circle = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1.5),
                BorderBrush = task.Completed ? ThemeService.BrushFromHex("#10B981") : ThemeService.BrushFromHex(qv.AccentHex),
                Background = task.Completed ? ThemeService.BrushFromHex("#10B981") : Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1.5, 8, 0),
                Cursor = Cursors.Hand
            };
            if (task.Completed)
            {
                circle.Child = Icons.Make("check", 10, Brushes.White, 2.2);
            }
            circle.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (!task.Completed)
                {
                    Color accent = (Color)ColorConverter.ConvertFromString(qv.AccentHex);
                    SlashEffectAdorner.PlaySlashAndCollapse(
                        card,
                        accent,
                        _controller.Config.EnableSlashAnimation,
                        delegate { _controller.ToggleTaskCompleted(task.Id, true); });
                }
                else
                {
                    _controller.ToggleTaskCompleted(task.Id, false);
                }
            };
            Grid.SetColumn(circle, 0);
            grid.Children.Add(circle);

            var body = new StackPanel();
            var titleTb = new TextBlock
            {
                Text = task.Title,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = wideRow ? scale.FontSize : Math.Max(12, scale.FontSize - 0.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = task.Completed ? pal.TextSecondary : pal.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = wideRow ? 40 : 36,
                TextDecorations = task.Completed ? TextDecorations.Strikethrough : null
            };
            body.Children.Add(titleTb);

            bool hasNotes = !string.IsNullOrWhiteSpace(task.Notes);
            bool hasAtt = task.AttachmentFiles != null && task.AttachmentFiles.Count > 0;
            bool hasMeta = wideRow || !string.IsNullOrEmpty(ddl.Text) || (!string.IsNullOrEmpty(task.RemindAtIso) && !task.Completed) || hasNotes || hasAtt || task.AiScore > 0;
            if (hasMeta)
            {
                var meta = new WrapPanel { Margin = new Thickness(0, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                if (wideRow)
                {
                    meta.Children.Add(new Border
                    {
                        Background = ThemeService.BrushFromHex(qv.BadgeBgHex),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 0.5, 5, 0.5),
                        Margin = new Thickness(0, 0, 5, 1),
                        Child = new TextBlock
                        {
                            Text = qv.ShortTitle,
                            FontFamily = ThemeService.AppFontFamily,
                            FontSize = Math.Max(10, scale.SmallFontSize - 0.5),
                            FontWeight = FontWeights.SemiBold,
                            Foreground = ThemeService.BrushFromHex(qv.BadgeFgHex)
                        }
                    });
                }
                if (!string.IsNullOrEmpty(ddl.Text))
                {
                    meta.Children.Add(new Border
                    {
                        Background = ThemeService.BrushFromHex(ddl.BgHex),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 0.5, 5, 0.5),
                        Margin = new Thickness(0, 0, 5, 1),
                        Child = new TextBlock
                        {
                            Text = ddl.Text,
                            FontFamily = ThemeService.AppFontFamily,
                            FontSize = Math.Max(10, scale.SmallFontSize - 0.5),
                            FontWeight = FontWeights.SemiBold,
                            Foreground = ThemeService.BrushFromHex(ddl.FgHex)
                        }
                    });
                }
                if (!string.IsNullOrEmpty(task.RemindAtIso) && !task.Completed)
                {
                    string remShort = task.RemindAtIso.Length >= 16 ? task.RemindAtIso.Substring(5, 11) : task.RemindAtIso;
                    var remBadge = new Border
                    {
                        Margin = new Thickness(0, 0, 5, 1),
                        ToolTip = "提醒：" + task.RemindAtIso,
                        Child = Icons.MakeIconText(task.Reminded ? "check" : "bell", remShort, pal.TextSecondary, 10.5, Math.Max(10, scale.SmallFontSize - 0.5), 2.5)
                    };
                    meta.Children.Add(remBadge);
                }
                if (hasNotes)
                {
                    var noteIc = Icons.Make("file", 11, pal.TextSecondary);
                    noteIc.Margin = new Thickness(0, 0, 5, 1);
                    noteIc.ToolTip = task.Notes.Trim();
                    meta.Children.Add(noteIc);
                }
                if (hasAtt)
                {
                    var attPaths = new List<string>();
                    for (int a = 0; a < task.AttachmentFiles.Count; a++)
                    {
                        string p = _controller.Storage.GetAttachmentPath(task.AttachmentFiles[a]);
                        if (!string.IsNullOrEmpty(p)) attPaths.Add(p);
                    }
                    var attBadge = new Border
                    {
                        Margin = new Thickness(0, 0, 5, 1),
                        Cursor = Cursors.Hand,
                        ToolTip = "点击预览图片附件",
                        Child = Icons.MakeIconText("image", task.AttachmentFiles.Count.ToString(), pal.TextSecondary, 11, Math.Max(10, scale.SmallFontSize - 0.5), 2.5)
                    };
                    attBadge.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                    {
                        e.Handled = true;
                        ImageAttachmentHelper.ShowImagePreviewDialog(attPaths, 0, this, _controller.Config.PanelTheme);
                    };
                    meta.Children.Add(attBadge);
                }
                if (task.AiScore > 0)
                {
                    var aiBadge = new Border
                    {
                        Margin = new Thickness(0, 0, 4, 1),
                        ToolTip = string.IsNullOrWhiteSpace(task.AiReason) ? ("AI 评分 " + task.AiScore) : ("AI 评分 " + task.AiScore + "：" + task.AiReason),
                        Child = Icons.MakeIconText("sparkles", task.AiScore.ToString(), pal.AccentBg, 10.5, Math.Max(10, scale.SmallFontSize - 0.5), 2)
                    };
                    meta.Children.Add(aiBadge);
                }
                body.Children.Add(meta);
            }

            Grid.SetColumn(body, 1);
            grid.Children.Add(body);

            // Instant zero-dialog delete button (subtle)
            var delBtn = GlassControlStyles.CreateIconButton(Icons.Make("close", 11.5, pal.TextSecondary), Brushes.Transparent, pal.TextSecondary, null, new Thickness(4, 2, 4, 2), 5);
            delBtn.ToolTip = "删除（可撤销）";
            delBtn.VerticalAlignment = VerticalAlignment.Top;
            delBtn.Opacity = 0.55;
            delBtn.MouseEnter += delegate { delBtn.Opacity = 1.0; };
            delBtn.MouseLeave += delegate { delBtn.Opacity = 0.55; };
            delBtn.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.DeleteTaskWithUndo(task.Id, true);
            };
            Grid.SetColumn(delBtn, 2);
            grid.Children.Add(delBtn);

            Grid.SetColumn(grid, 1);
            shell.Children.Add(grid);
            card.Child = shell;

            MemoTask capTask = task;
            if (!wideRow && !task.Completed)
            {
                card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    _taskDragStartPoint = e.GetPosition(_quadrantsHost);
                    _taskPressed = capTask;
                    _taskPressedCard = card;
                };
            }
            else
            {
                card.MouseLeftButtonUp += delegate { OpenTaskDrawer(capTask); };
            }

            return card;
        }
    }
}
