using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace DesktopMemo
{
    public partial class DashboardWindow
    {
        private TextBlock _ttWeekTitleText;
        private Button _ttPrevBtn;
        private Button _ttNextBtn;
        private Button _ttCurBtn;
        private Button _ttAddCourseBtn;
        private Button _ttSettingsBtn;
        private Button _ttStickyBtn;
        private Button _ttSyncBtn;
        private Grid _ttMatrixHost;
        private ScrollViewer _ttScroller;
        private Grid _ttWeekGrid;
        private Canvas _ttDragOverlayCanvas;
        private int _viewingTimetableWeek = 0;
        private Point _ttDragStartPoint;
        private Point _ttDragPointerOffset;
        private Point _ttLastHostPos;
        private CourseItem _ttPressedCourse;
        private Border _ttPressedCard;
        private DateTime? _ttPressedCardDate;
        private CourseItem _ttDraggingCourse;
        private Border _ttSourceCard;
        private Border _ttDragGhost;
        private Border _ttDropHighlight;
        private DispatcherTimer _ttAutoScrollTimer;
        private int _ttHoverDay = 0;
        private int _ttHoverSec = 0;
        private int _ttVisibleDays = 7;
        private int _ttMaxSections = 10;

        private void BuildTimetableView()
        {
            _timetableView = new Grid { Visibility = Visibility.Collapsed };
            _timetableView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _timetableView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

            var navRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _ttPrevBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "上一周" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(9, 4, 9, 4), 7);
            _ttPrevBtn.Margin = new Thickness(0, 0, 6, 0);
            _ttPrevBtn.Click += delegate
            {
                if (_viewingTimetableWeek <= 1) _viewingTimetableWeek = 1;
                else _viewingTimetableWeek--;
                RefreshTimetableView();
            };

            _ttWeekTitleText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0),
                Text = "第 1 周"
            };

            _ttNextBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "下一周" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(9, 4, 9, 4), 7);
            _ttNextBtn.Margin = new Thickness(6, 0, 6, 0);
            _ttNextBtn.Click += delegate
            {
                int maxW = _controller.Data.Timetable != null && _controller.Data.Timetable.TotalWeeks > 0 ? _controller.Data.Timetable.TotalWeeks : 20;
                if (_viewingTimetableWeek < maxW) _viewingTimetableWeek++;
                RefreshTimetableView();
            };

            _ttCurBtn = GlassControlStyles.CreateGlassButton("本周", Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(10, 4, 10, 4), 7);
            _ttCurBtn.Click += delegate
            {
                _viewingTimetableWeek = 0;
                RefreshTimetableView();
            };

            navRow.Children.Add(_ttPrevBtn);
            navRow.Children.Add(_ttWeekTitleText);
            navRow.Children.Add(_ttNextBtn);
            navRow.Children.Add(_ttCurBtn);
            DockPanel.SetDock(navRow, Dock.Left);
            topBar.Children.Add(navRow);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            _ttAddCourseBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "加课" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(9, 4, 9, 4), 7);
            _ttAddCourseBtn.Margin = new Thickness(0, 0, 6, 0);
            _ttAddCourseBtn.ToolTip = "手动添加一门课程";
            _ttAddCourseBtn.Click += delegate
            {
                var draft = new CourseItem { DayOfWeek = 1, StartSection = 1, EndSection = 2 };
                if (MisImportDialog.OpenCourseEditorDialog(this, _controller.Data.Timetable, _controller.Config, draft, true))
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };

            _ttSettingsBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "设置" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(9, 4, 9, 4), 7);
            _ttSettingsBtn.Margin = new Thickness(0, 0, 6, 0);
            _ttSettingsBtn.ToolTip = "设置每天节数、周末显示、卡片信息与作息时间";
            _ttSettingsBtn.Click += delegate
            {
                if (MisImportDialog.OpenTimetableSettingsDialog(this, _controller.Data.Timetable, _controller.Config))
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };

            _ttStickyBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "贴便签" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(9, 4, 9, 4), 7);
            _ttStickyBtn.Margin = new Thickness(0, 0, 6, 0);
            _ttStickyBtn.Click += delegate { _controller.OpenOrFocusTimetableStickyNote(); };

            _ttSyncBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "MIS 导入" }, Brushes.Gray, Brushes.White, null, new Thickness(11, 4, 11, 4), 7);
            _ttSyncBtn.Click += delegate { _controller.OpenMisImportDialog(this); };

            rightBtns.Children.Add(_ttAddCourseBtn);
            rightBtns.Children.Add(_ttSettingsBtn);
            rightBtns.Children.Add(_ttStickyBtn);
            rightBtns.Children.Add(_ttSyncBtn);
            topBar.Children.Add(rightBtns);

            Grid.SetRow(topBar, 0);
            _timetableView.Children.Add(topBar);

            _ttMatrixHost = new Grid { ClipToBounds = true };
            _ttScroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _ttWeekGrid = new Grid();
            _ttScroller.Content = _ttWeekGrid;
            _ttMatrixHost.Children.Add(_ttScroller);

            _ttDragOverlayCanvas = new Canvas
            {
                IsHitTestVisible = false,
                ClipToBounds = true
            };
            Panel.SetZIndex(_ttDragOverlayCanvas, 100);
            _ttMatrixHost.Children.Add(_ttDragOverlayCanvas);

            _ttMatrixHost.MouseMove += OnTimetableHostMouseMove;
            _ttMatrixHost.MouseLeftButtonUp += OnTimetableHostMouseLeftButtonUp;
            _ttMatrixHost.LostMouseCapture += OnTimetableHostLostMouseCapture;

            _ttAutoScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _ttAutoScrollTimer.Tick += OnTimetableAutoScrollTick;

            Grid.SetRow(_ttMatrixHost, 1);
            _timetableView.Children.Add(_ttMatrixHost);
        }

        private void RefreshTimetableToolbarTheme(ThemePalette pal)
        {
            if (_ttPrevBtn != null)
            {
                _ttPrevBtn.Background = pal.SurfaceBg;
                _ttPrevBtn.BorderBrush = pal.Border;
                _ttPrevBtn.BorderThickness = new Thickness(1);
                _ttPrevBtn.Content = Icons.MakeIconText("chevron_left", "上一周", pal.TextPrimary, 13, 12, 3);
            }
            if (_ttNextBtn != null)
            {
                _ttNextBtn.Background = pal.SurfaceBg;
                _ttNextBtn.BorderBrush = pal.Border;
                _ttNextBtn.BorderThickness = new Thickness(1);
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = "下一周", FontFamily = ThemeService.AppFontFamily, FontSize = 12, Foreground = pal.TextPrimary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) });
                sp.Children.Add(Icons.Make("chevron_right", 13, pal.TextPrimary));
                _ttNextBtn.Content = sp;
            }
            if (_ttCurBtn != null)
            {
                _ttCurBtn.Background = pal.HoverBg;
                _ttCurBtn.Foreground = pal.AccentBg;
                _ttCurBtn.BorderBrush = pal.Border;
                _ttCurBtn.BorderThickness = new Thickness(1);
            }
            if (_ttAddCourseBtn != null)
            {
                _ttAddCourseBtn.Background = pal.SurfaceBg;
                _ttAddCourseBtn.BorderBrush = pal.Border;
                _ttAddCourseBtn.BorderThickness = new Thickness(1);
                _ttAddCourseBtn.Content = Icons.MakeIconText("plus", "加课", pal.TextPrimary, 12.5, 12, 4);
            }
            if (_ttSettingsBtn != null)
            {
                _ttSettingsBtn.Background = pal.SurfaceBg;
                _ttSettingsBtn.BorderBrush = pal.Border;
                _ttSettingsBtn.BorderThickness = new Thickness(1);
                _ttSettingsBtn.Content = Icons.MakeIconText("settings", "设置", pal.TextPrimary, 12.5, 12, 4);
            }
            if (_ttStickyBtn != null)
            {
                _ttStickyBtn.Background = pal.HoverBg;
                _ttStickyBtn.BorderBrush = pal.Border;
                _ttStickyBtn.BorderThickness = new Thickness(1);
                _ttStickyBtn.Content = Icons.MakeIconText("pin", "贴便签", pal.AccentBg, 12.5, 12, 4);
            }
            if (_ttSyncBtn != null)
            {
                _ttSyncBtn.Background = pal.AccentBg;
                _ttSyncBtn.Content = Icons.MakeIconText("sync", "MIS 导入", pal.AccentFg, 12.5, 12, 5);
            }
        }

        public void RefreshTimetableView()
        {
            _timetableDirty = false;
            if (_ttWeekGrid == null || _ttWeekTitleText == null) return;
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);

            TimetableData tt = _controller.Data != null ? _controller.Data.Timetable : new TimetableData();
            int actualCurrentWeek = tt.GetWeekNumberForDate(DateTime.Now);
            if (_viewingTimetableWeek <= 0)
            {
                _viewingTimetableWeek = actualCurrentWeek >= 1 ? actualCurrentWeek : 1;
            }

            DateTime? mon = tt.GetDateForWeekAndDay(_viewingTimetableWeek, 1);
            DateTime? sun = tt.GetDateForWeekAndDay(_viewingTimetableWeek, 7);
            string rangeStr = (mon.HasValue && sun.HasValue)
                ? string.Format(" · {0} - {1}", mon.Value.ToString("MM/dd"), sun.Value.ToString("MM/dd"))
                : "";
            string curBadge = (actualCurrentWeek >= 1 && _viewingTimetableWeek == actualCurrentWeek) ? " (本周)" : "";
            _ttWeekTitleText.Text = string.Format("第 {0} 周{1}{2}", _viewingTimetableWeek, curBadge, rangeStr);
            _ttWeekTitleText.Foreground = pal.TextPrimary;

            _ttWeekGrid.Children.Clear();
            _ttWeekGrid.ColumnDefinitions.Clear();
            _ttWeekGrid.RowDefinitions.Clear();

            int visibleDays = tt.ShowWeekends ? 7 : 5;
            _ttVisibleDays = visibleDays;
            _ttWeekGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
            for (int c = 1; c <= visibleDays; c++)
            {
                _ttWeekGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }

            int maxSec = tt.GetMaxSectionCount();
            _ttMaxSections = maxSec;
            int rowMinH = (tt.RowMinHeight >= 36 && tt.RowMinHeight <= 80) ? tt.RowMinHeight : 52;
            _ttWeekGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int sec = 1; sec <= maxSec; sec++)
            {
                _ttWeekGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = rowMinH });
            }

            int todayIso = TimetableData.ToIsoWeekday(DateTime.Today.DayOfWeek);

            _ttDropHighlight = new Border
            {
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                BorderBrush = pal.AccentBg,
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(7),
                Background = ThemeService.BrushFromHexAlpha(pal.AccentBgHex, 42),
                Margin = new Thickness(2)
            };
            Panel.SetZIndex(_ttDropHighlight, 50);
            _ttWeekGrid.Children.Add(_ttDropHighlight);

            var cornerHeader = new Border
            {
                Background = pal.SurfaceBg,
                BorderBrush = pal.Border,
                BorderThickness = new Thickness(1, 1, 1, 1),
                CornerRadius = new CornerRadius(8, 0, 0, 0),
                Padding = new Thickness(4, 6, 4, 6),
                Cursor = Cursors.Hand,
                ToolTip = "点击进入课表设置（可调每日节数、周末、行高与作息时间）",
                Child = new TextBlock
                {
                    Text = "节次\n时间",
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = Math.Max(10, scale.SmallFontSize),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.TextSecondary,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            cornerHeader.MouseLeftButtonUp += delegate
            {
                if (MisImportDialog.OpenTimetableSettingsDialog(this, _controller.Data.Timetable, _controller.Config))
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };
            cornerHeader.ContextMenu = BuildEmptyCellContextMenu(1, 1, maxSec);
            Grid.SetRow(cornerHeader, 0);
            Grid.SetColumn(cornerHeader, 0);
            _ttWeekGrid.Children.Add(cornerHeader);

            for (int day = 1; day <= visibleDays; day++)
            {
                bool isTodayCol = (actualCurrentWeek == _viewingTimetableWeek) && (day == todayIso);
                DateTime? colDate = tt.GetDateForWeekAndDay(_viewingTimetableWeek, day);
                var dayHdr = new Border
                {
                    Background = isTodayCol
                        ? ThemeService.BrushFromHexAlpha(pal.AccentBgHex, pal.IsDark ? (byte)36 : (byte)20)
                        : pal.SurfaceBg,
                    BorderBrush = isTodayCol ? pal.AccentBg : pal.Border,
                    BorderThickness = new Thickness(0, 1, 1, isTodayCol ? 1.8 : 1),
                    CornerRadius = day == visibleDays ? new CornerRadius(0, 8, 0, 0) : new CornerRadius(0),
                    Padding = new Thickness(4, 6, 4, 6),
                    Child = new TextBlock
                    {
                        Text = colDate.HasValue
                            ? string.Format("{0}\n{1}", CourseItem.GetWeekdayName(day), colDate.Value.ToString("MM/dd"))
                            : CourseItem.GetWeekdayName(day),
                        FontFamily = ThemeService.AppFontFamily,
                        FontSize = scale.SmallFontSize + 0.5,
                        FontWeight = isTodayCol ? FontWeights.Bold : FontWeights.SemiBold,
                        Foreground = isTodayCol ? pal.AccentBg : pal.TextPrimary,
                        TextAlignment = TextAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                Grid.SetRow(dayHdr, 0);
                Grid.SetColumn(dayHdr, day);
                _ttWeekGrid.Children.Add(dayHdr);
            }

            var axisContextMenu = new ContextMenu();
            var miEditTimes = new MenuItem { Header = "编辑作息时间…" };
            miEditTimes.Click += delegate
            {
                MisImportDialog.OpenSectionTimesEditor(this, _controller.Data.Timetable, _controller.Config, delegate
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                });
            };
            var miTtSettings = new MenuItem { Header = "课表设置…" };
            miTtSettings.Click += delegate
            {
                if (MisImportDialog.OpenTimetableSettingsDialog(this, _controller.Data.Timetable, _controller.Config))
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };
            axisContextMenu.Items.Add(miEditTimes);
            axisContextMenu.Items.Add(miTtSettings);

            for (int sec = 1; sec <= maxSec; sec++)
            {
                string sTime = tt.GetSectionStartTime(sec);
                string eTime = tt.GetSectionEndTime(sec);
                bool blockBreak = false;
                if (sec > 1)
                {
                    string prevStart = tt.GetSectionStartTime(sec - 1);
                    if (!string.IsNullOrEmpty(sTime) && !string.IsNullOrEmpty(prevStart))
                    {
                        blockBreak = (string.Compare(prevStart, "12:00", StringComparison.Ordinal) < 0 && string.Compare(sTime, "12:00", StringComparison.Ordinal) >= 0)
                            || (string.Compare(prevStart, "18:00", StringComparison.Ordinal) < 0 && string.Compare(sTime, "18:00", StringComparison.Ordinal) >= 0);
                    }
                    else
                    {
                        blockBreak = (sec == 5 || sec == 9);
                    }
                }

                var axisCell = new Border
                {
                    Background = pal.SurfaceBg,
                    BorderBrush = pal.Border,
                    BorderThickness = new Thickness(1, blockBreak ? 1.6 : 0, 1, 1),
                    CornerRadius = sec == maxSec ? new CornerRadius(0, 0, 0, 8) : new CornerRadius(0),
                    Padding = new Thickness(4, 4, 4, 4),
                    Cursor = Cursors.Hand,
                    ToolTip = "左键编辑作息时间 · 右键课表设置",
                    ContextMenu = axisContextMenu
                };
                var axisStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                axisStack.Children.Add(new TextBlock
                {
                    Text = sec.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = scale.FontSize,
                    FontWeight = FontWeights.Bold,
                    Foreground = pal.TextPrimary,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                axisStack.Children.Add(new TextBlock
                {
                    Text = sTime,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = Math.Max(9.5, scale.SmallFontSize - 0.8),
                    Foreground = pal.TextSecondary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 1, 0, 0)
                });
                axisStack.Children.Add(new TextBlock
                {
                    Text = eTime,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = Math.Max(9.5, scale.SmallFontSize - 0.8),
                    Foreground = pal.TextSecondary,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                axisCell.Child = axisStack;
                axisCell.MouseLeftButtonUp += delegate
                {
                    MisImportDialog.OpenSectionTimesEditor(this, _controller.Data.Timetable, _controller.Config, delegate
                    {
                        _controller.SaveTimetable(_controller.Data.Timetable);
                    });
                };
                Grid.SetRow(axisCell, sec);
                Grid.SetColumn(axisCell, 0);
                _ttWeekGrid.Children.Add(axisCell);

                for (int day = 1; day <= visibleDays; day++)
                {
                    int capDay = day;
                    int capSec = sec;
                    bool isTodayCol = (actualCurrentWeek == _viewingTimetableWeek) && (day == todayIso);
                    var bgCell = new Border
                    {
                        Background = isTodayCol
                            ? ThemeService.BrushFromHexAlpha(pal.AccentBgHex, pal.IsDark ? (byte)16 : (byte)9)
                            : Brushes.Transparent,
                        BorderBrush = pal.Border,
                        BorderThickness = new Thickness(0, blockBreak ? 1.6 : 0, 1, 1),
                        CornerRadius = (sec == maxSec && day == visibleDays) ? new CornerRadius(0, 0, 8, 0) : new CornerRadius(0),
                        ContextMenu = BuildEmptyCellContextMenu(capDay, capSec, maxSec)
                    };
                    bgCell.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                    {
                        if (e.ClickCount == 2)
                        {
                            var draft = new CourseItem
                            {
                                DayOfWeek = capDay,
                                StartSection = capSec,
                                EndSection = Math.Min(maxSec, capSec + 1)
                            };
                            if (MisImportDialog.OpenCourseEditorDialog(this, _controller.Data.Timetable, _controller.Config, draft, true))
                            {
                                _controller.SaveTimetable(_controller.Data.Timetable);
                                RefreshTaskViews();
                            }
                            e.Handled = true;
                        }
                    };
                    Grid.SetRow(bgCell, sec);
                    Grid.SetColumn(bgCell, day);
                    _ttWeekGrid.Children.Add(bgCell);
                }
            }

            for (int day = 1; day <= visibleDays; day++)
            {
                DateTime? colDate = tt.GetDateForWeekAndDay(_viewingTimetableWeek, day);
                List<CourseItem> dayCourses = tt.GetCoursesForWeekAndDay(_viewingTimetableWeek, day);
                var groupedSlots = new Dictionary<string, List<CourseItem>>();
                for (int i = 0; i < dayCourses.Count; i++)
                {
                    CourseItem c = dayCourses[i];
                    if (c.StartSection > maxSec) continue;
                    int sRow = Math.Max(1, Math.Min(maxSec, c.StartSection));
                    int eRow = Math.Max(sRow, Math.Min(maxSec, c.EndSection));
                    string slotKey = sRow + ":" + eRow;
                    if (!groupedSlots.ContainsKey(slotKey)) groupedSlots[slotKey] = new List<CourseItem>();
                    groupedSlots[slotKey].Add(c);
                }

                foreach (KeyValuePair<string, List<CourseItem>> slotKv in groupedSlots)
                {
                    List<CourseItem> slotCourses = slotKv.Value;
                    CourseItem firstC = slotCourses[0];
                    int sRow = Math.Max(1, Math.Min(maxSec, firstC.StartSection));
                    int eRow = Math.Max(sRow, Math.Min(maxSec, firstC.EndSection));

                    if (slotCourses.Count == 1)
                    {
                        Border cCard = BuildTimetableMatrixCourseCard(firstC, tt, colDate, pal, scale, maxSec);
                        Grid.SetColumn(cCard, day);
                        Grid.SetRow(cCard, sRow);
                        Grid.SetRowSpan(cCard, eRow - sRow + 1);
                        _ttWeekGrid.Children.Add(cCard);
                    }
                    else
                    {
                        var stackHolder = new Grid();
                        for (int k = 0; k < slotCourses.Count; k++)
                        {
                            stackHolder.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                            Border cCard = BuildTimetableMatrixCourseCard(slotCourses[k], tt, colDate, pal, scale, maxSec);
                            Grid.SetRow(cCard, k);
                            stackHolder.Children.Add(cCard);
                        }
                        Grid.SetColumn(stackHolder, day);
                        Grid.SetRow(stackHolder, sRow);
                        Grid.SetRowSpan(stackHolder, eRow - sRow + 1);
                        _ttWeekGrid.Children.Add(stackHolder);
                    }
                }
            }
        }

        private void StartTimetableCardDrag(CourseItem course, Border sourceCard, Point hostPos)
        {
            if (course == null || sourceCard == null || _ttMatrixHost == null || _ttDragOverlayCanvas == null) return;

            _ttDraggingCourse = course;
            _ttSourceCard = sourceCard;
            _ttPressedCourse = null;
            _ttPressedCard = null;
            _ttPressedCardDate = null;
            _ttLastHostPos = hostPos;
            _ttSourceCard.Opacity = 0.28;

            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 0.98);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);
            TimetableData tt = _controller.Data != null ? _controller.Data.Timetable : new TimetableData();

            double ghostW = sourceCard.ActualWidth > 20 ? sourceCard.ActualWidth : 108;
            double ghostH = sourceCard.ActualHeight > 20 ? sourceCard.ActualHeight : 54;
            string colorHex = string.IsNullOrEmpty(course.ColorHex) ? "#3B82F6" : course.ColorHex;

            var body = new StackPanel();
            var titleWrap = new WrapPanel();
            titleWrap.Children.Add(new TextBlock
            {
                Text = course.Name,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = scale.SmallFontSize + 0.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.TextPrimary,
                TextWrapping = TextWrapping.Wrap
            });
            if (course.WeekType == "odd" || course.WeekType == "even")
            {
                titleWrap.Children.Add(new Border
                {
                    Background = ThemeService.BrushFromHex(course.WeekType == "odd" ? "#DBEAFE" : "#FCE7F3"),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(4, 0, 4, 0),
                    Margin = new Thickness(4, 1, 0, 0),
                    Child = new TextBlock
                    {
                        Text = course.WeekType == "odd" ? "单周" : "双周",
                        FontFamily = ThemeService.AppFontFamily,
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = ThemeService.BrushFromHex(course.WeekType == "odd" ? "#1D4ED8" : "#BE185D")
                    }
                });
            }
            body.Children.Add(titleWrap);

            if (tt.ShowTimeOnCard)
            {
                body.Children.Add(new TextBlock
                {
                    Text = string.Format("{0}-{1}", tt.GetCourseStartTime(course), tt.GetCourseEndTime(course)),
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = Math.Max(9.5, scale.SmallFontSize - 0.5),
                    Foreground = pal.TextSecondary,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
            if (tt.ShowLocationOnCard && !string.IsNullOrWhiteSpace(course.Location))
            {
                body.Children.Add(new TextBlock
                {
                    Text = "@ " + course.Location,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = Math.Max(9.5, scale.SmallFontSize - 0.5),
                    Foreground = pal.TextSecondary,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            var liftScale = new ScaleTransform(1.0, 1.0);
            _ttDragGhost = new Border
            {
                Width = ghostW,
                MinHeight = ghostH,
                Background = pal.PopupBg,
                BorderBrush = ThemeService.BrushFromHex(colorHex),
                BorderThickness = new Thickness(3.5, 1.5, 1.5, 1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 5, 6, 5),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = liftScale,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 24,
                    ShadowDepth = 8,
                    Opacity = pal.IsDark ? 0.45 : 0.30
                },
                Child = body
            };

            _ttDragOverlayCanvas.Children.Clear();
            _ttDragOverlayCanvas.Children.Add(_ttDragGhost);
            PositionTimetableDragGhost(hostPos);

            var scaleAnim = new DoubleAnimation(1.0, 1.045, TimeSpan.FromMilliseconds(110))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            liftScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            liftScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);

            _ttMatrixHost.CaptureMouse();
            UpdateTimetableDropTarget(hostPos);
            if (_ttAutoScrollTimer != null) _ttAutoScrollTimer.Start();
        }

        private void PositionTimetableDragGhost(Point hostPos)
        {
            if (_ttDragGhost == null) return;
            double gw = _ttDragGhost.Width > 0 ? _ttDragGhost.Width : 108;
            double gh = _ttDragGhost.MinHeight > 0 ? _ttDragGhost.MinHeight : 54;
            double ox = Math.Max(8, Math.Min(gw - 8, _ttDragPointerOffset.X));
            double oy = Math.Max(8, Math.Min(gh - 8, _ttDragPointerOffset.Y));
            Canvas.SetLeft(_ttDragGhost, hostPos.X - ox);
            Canvas.SetTop(_ttDragGhost, hostPos.Y - oy);
        }

        private void OnTimetableHostMouseMove(object sender, MouseEventArgs e)
        {
            if (_ttDraggingCourse == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                FinishTimetableCardDrag(false);
                return;
            }
            _ttLastHostPos = e.GetPosition(_ttMatrixHost);
            PositionTimetableDragGhost(_ttLastHostPos);
            UpdateTimetableDropTarget(_ttLastHostPos);
        }

        private void OnTimetableHostMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_ttDraggingCourse != null)
            {
                _ttLastHostPos = e.GetPosition(_ttMatrixHost);
                UpdateTimetableDropTarget(_ttLastHostPos);
                FinishTimetableCardDrag(true);
                e.Handled = true;
            }
        }

        private void OnTimetableHostLostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_ttDraggingCourse != null)
            {
                FinishTimetableCardDrag(false);
            }
        }

        private void OnTimetableAutoScrollTick(object sender, EventArgs e)
        {
            if (_ttDraggingCourse == null || _ttScroller == null || _ttMatrixHost == null) return;
            double delta = ComputeEdgeAutoScrollDelta(
                _ttLastHostPos.Y,
                _ttScroller.ActualHeight,
                _ttScroller.VerticalOffset,
                _ttScroller.ScrollableHeight);
            if (Math.Abs(delta) > 0.05)
            {
                _ttScroller.ScrollToVerticalOffset(_ttScroller.VerticalOffset + delta);
                UpdateTimetableDropTarget(_ttLastHostPos);
            }
        }

        public static double ComputeEdgeAutoScrollDelta(
            double cursorY,
            double viewportHeight,
            double currentOffset,
            double scrollableHeight)
        {
            if (viewportHeight <= 0 || scrollableHeight <= 0) return 0;
            double edgeZone = Math.Min(64.0, Math.Max(36.0, viewportHeight * 0.16));

            if (cursorY >= viewportHeight - edgeZone && cursorY <= viewportHeight + 48.0 && currentOffset < scrollableHeight)
            {
                double distInto = Math.Min(edgeZone, cursorY - (viewportHeight - edgeZone));
                double ratio = Math.Max(0.15, distInto / edgeZone);
                double step = ratio * 11.5;
                double remaining = scrollableHeight - currentOffset;
                return Math.Min(step, remaining);
            }

            if (cursorY <= edgeZone && cursorY >= -48.0 && currentOffset > 0)
            {
                double distInto = Math.Min(edgeZone, edgeZone - cursorY);
                double ratio = Math.Max(0.15, distInto / edgeZone);
                double step = ratio * 11.5;
                return -Math.Min(step, currentOffset);
            }

            return 0;
        }

        private void UpdateTimetableDropTarget(Point hostPos)
        {
            if (_ttDraggingCourse == null || _ttDropHighlight == null || _ttMatrixHost == null || _ttWeekGrid == null) return;
            if (_ttWeekGrid.ColumnDefinitions.Count <= 1 || _ttWeekGrid.RowDefinitions.Count <= 1) return;

            Point gridPos = _ttMatrixHost.TranslatePoint(hostPos, _ttWeekGrid);

            int targetDay = 1;
            double accX = _ttWeekGrid.ColumnDefinitions[0].ActualWidth;
            int colLimit = Math.Min(_ttVisibleDays, _ttWeekGrid.ColumnDefinitions.Count - 1);
            for (int c = 1; c <= colLimit; c++)
            {
                double cw = _ttWeekGrid.ColumnDefinitions[c].ActualWidth;
                if (gridPos.X < accX + cw || c == colLimit)
                {
                    targetDay = c;
                    break;
                }
                accX += cw;
            }

            int targetSec = 1;
            double accY = _ttWeekGrid.RowDefinitions[0].ActualHeight;
            int rowLimit = Math.Min(_ttMaxSections, _ttWeekGrid.RowDefinitions.Count - 1);
            for (int r = 1; r <= rowLimit; r++)
            {
                double rh = _ttWeekGrid.RowDefinitions[r].ActualHeight;
                if (gridPos.Y < accY + rh || r == rowLimit)
                {
                    targetSec = r;
                    break;
                }
                accY += rh;
            }

            int span = Math.Max(0, _ttDraggingCourse.EndSection - _ttDraggingCourse.StartSection);
            int clampedStart = Math.Max(1, Math.Min(Math.Max(1, _ttMaxSections - span), targetSec));
            int clampedEnd = Math.Min(_ttMaxSections, clampedStart + span);

            _ttHoverDay = targetDay;
            _ttHoverSec = clampedStart;
            Grid.SetColumn(_ttDropHighlight, targetDay);
            Grid.SetRow(_ttDropHighlight, clampedStart);
            Grid.SetRowSpan(_ttDropHighlight, Math.Max(1, clampedEnd - clampedStart + 1));
            _ttDropHighlight.Visibility = Visibility.Visible;
        }

        private void FinishTimetableCardDrag(bool commit)
        {
            CourseItem dragged = _ttDraggingCourse;
            int hoverDay = _ttHoverDay;
            int hoverSec = _ttHoverSec;

            _ttDraggingCourse = null;
            _ttPressedCourse = null;
            _ttPressedCard = null;
            _ttHoverDay = 0;
            _ttHoverSec = 0;

            if (_ttAutoScrollTimer != null) _ttAutoScrollTimer.Stop();
            if (_ttMatrixHost != null && _ttMatrixHost.IsMouseCaptured)
            {
                try { _ttMatrixHost.ReleaseMouseCapture(); } catch { }
            }
            if (_ttDragOverlayCanvas != null) _ttDragOverlayCanvas.Children.Clear();
            _ttDragGhost = null;
            if (_ttDropHighlight != null) _ttDropHighlight.Visibility = Visibility.Collapsed;
            if (_ttSourceCard != null)
            {
                _ttSourceCard.Opacity = 1.0;
                _ttSourceCard = null;
            }

            if (commit && dragged != null && hoverDay >= 1 && hoverSec >= 1)
            {
                HandleCourseDroppedOnCell(dragged, hoverDay, hoverSec);
            }
        }

        private ContextMenu BuildEmptyCellContextMenu(int day, int sec, int maxSec)
        {
            var cm = new ContextMenu();
            var addItem = new MenuItem { Header = string.Format("在 {0} 第{1}节 添加课程…", CourseItem.GetWeekdayName(day), sec) };
            addItem.Click += delegate
            {
                var draft = new CourseItem
                {
                    DayOfWeek = day,
                    StartSection = sec,
                    EndSection = Math.Min(maxSec, sec + 1)
                };
                if (MisImportDialog.OpenCourseEditorDialog(this, _controller.Data.Timetable, _controller.Config, draft, true))
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };
            var settingsItem = new MenuItem { Header = "课表设置…" };
            settingsItem.Click += delegate
            {
                if (MisImportDialog.OpenTimetableSettingsDialog(this, _controller.Data.Timetable, _controller.Config))
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };
            var timesItem = new MenuItem { Header = "编辑作息时间…" };
            timesItem.Click += delegate
            {
                MisImportDialog.OpenSectionTimesEditor(this, _controller.Data.Timetable, _controller.Config, delegate
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                });
            };
            var stickyItem = new MenuItem { Header = "贴桌面课表便签" };
            stickyItem.Click += delegate { _controller.OpenOrFocusTimetableStickyNote(); };
            var misItem = new MenuItem { Header = "MIS 导入与同步…" };
            misItem.Click += delegate { _controller.OpenMisImportDialog(this); };

            cm.Items.Add(addItem);
            cm.Items.Add(new Separator());
            cm.Items.Add(settingsItem);
            cm.Items.Add(timesItem);
            cm.Items.Add(stickyItem);
            cm.Items.Add(misItem);
            return cm;
        }

        private ContextMenu BuildCourseContextMenu(CourseItem course, DateTime? colDate)
        {
            var cm = new ContextMenu();
            var addTaskItem = new MenuItem { Header = "为此课程新建作业 / DDL" };
            addTaskItem.Click += delegate
            {
                string endHm = _controller.Data.Timetable.GetCourseEndTime(course);
                var draft = new MemoTask
                {
                    Title = course.Name + " ",
                    Notes = string.IsNullOrWhiteSpace(course.Location) ? "" : ("教室：" + course.Location),
                    Quadrant = 2,
                    DeadlineIso = colDate.HasValue ? (colDate.Value.ToString("yyyy-MM-dd") + " " + endHm) : ""
                };
                _controller.OpenNewTaskDialog(draft, this);
            };
            var editItem = new MenuItem { Header = "编辑此课程…" };
            editItem.Click += delegate
            {
                if (MisImportDialog.OpenCourseEditorDialog(this, _controller.Data.Timetable, _controller.Config, course, false))
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };
            var skipItem = new MenuItem { Header = string.Format("仅第 {0} 周停课（本周隐藏）", _viewingTimetableWeek) };
            skipItem.Click += delegate
            {
                _controller.Data.Timetable.SkipCourseInWeek(course, _viewingTimetableWeek);
                _controller.SaveTimetable(_controller.Data.Timetable);
                RefreshTaskViews();
            };
            var delItem = new MenuItem { Header = "删除此课程" };
            delItem.Click += delegate
            {
                ThemePalette dp = ThemeService.GetPalette(_controller.Config.PanelTheme, 0.98);
                UiScaleMetrics ds = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);
                if (GlassControlStyles.ShowConfirmDialog(this, "确认删除", "确定删除课程「" + course.Name + "」吗？", dp, ds, "删除课程", "取消", true))
                {
                    _controller.Data.Timetable.Courses.Remove(course);
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };
            var ttSetItem = new MenuItem { Header = "课表设置…" };
            ttSetItem.Click += delegate
            {
                if (MisImportDialog.OpenTimetableSettingsDialog(this, _controller.Data.Timetable, _controller.Config))
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                    RefreshTaskViews();
                }
            };
            var timesItem = new MenuItem { Header = "编辑作息时间…" };
            timesItem.Click += delegate
            {
                MisImportDialog.OpenSectionTimesEditor(this, _controller.Data.Timetable, _controller.Config, delegate
                {
                    _controller.SaveTimetable(_controller.Data.Timetable);
                });
            };

            cm.Items.Add(addTaskItem);
            cm.Items.Add(editItem);
            cm.Items.Add(skipItem);
            cm.Items.Add(delItem);
            cm.Items.Add(new Separator());
            cm.Items.Add(ttSetItem);
            cm.Items.Add(timesItem);
            return cm;
        }

        private Border BuildTimetableMatrixCourseCard(
            CourseItem c,
            TimetableData tt,
            DateTime? colDate,
            ThemePalette pal,
            UiScaleMetrics scale,
            int maxSec)
        {
            string colorHex = string.IsNullOrEmpty(c.ColorHex) ? "#3B82F6" : c.ColorHex;
            string startHm = tt.GetCourseStartTime(c);
            string endHm = tt.GetCourseEndTime(c);

            var cBox = new Border
            {
                Background = ThemeService.BrushFromHexAlpha(colorHex, pal.IsDark ? (byte)52 : (byte)28),
                BorderBrush = ThemeService.BrushFromHex(colorHex),
                BorderThickness = new Thickness(3, 1, 1, 1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 5, 6, 5),
                Margin = new Thickness(2.5),
                VerticalAlignment = VerticalAlignment.Stretch,
                Cursor = Cursors.Hand,
                ToolTip = string.Format("{0}\n{1}-{2} · {3}{4}{5}\n左键查看详情 · 按住抬起拖拽调课 · 右键更多设置",
                    c.Name,
                    startHm,
                    endHm,
                    c.GetWeeksLabel(),
                    string.IsNullOrWhiteSpace(c.Location) ? "" : ("\n教室：" + c.Location),
                    string.IsNullOrWhiteSpace(c.Teacher) ? "" : ("\n教师：" + c.Teacher))
            };

            var cs = new StackPanel();
            var titleWrap = new WrapPanel();
            titleWrap.Children.Add(new TextBlock
            {
                Text = c.Name,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = scale.SmallFontSize + 0.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.TextPrimary,
                TextWrapping = TextWrapping.Wrap
            });
            if (c.WeekType == "odd" || c.WeekType == "even")
            {
                titleWrap.Children.Add(new Border
                {
                    Background = ThemeService.BrushFromHex(c.WeekType == "odd" ? "#DBEAFE" : "#FCE7F3"),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(4, 0, 4, 0),
                    Margin = new Thickness(4, 1, 0, 0),
                    Child = new TextBlock
                    {
                        Text = c.WeekType == "odd" ? "单周" : "双周",
                        FontFamily = ThemeService.AppFontFamily,
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = ThemeService.BrushFromHex(c.WeekType == "odd" ? "#1D4ED8" : "#BE185D")
                    }
                });
            }
            cs.Children.Add(titleWrap);

            if (tt.ShowTimeOnCard)
            {
                cs.Children.Add(new TextBlock
                {
                    Text = string.Format("{0}-{1}", startHm, endHm),
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = Math.Max(9.5, scale.SmallFontSize - 0.5),
                    Foreground = pal.TextSecondary,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            if (tt.ShowLocationOnCard && !string.IsNullOrWhiteSpace(c.Location))
            {
                cs.Children.Add(new TextBlock
                {
                    Text = "@ " + c.Location,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = Math.Max(9.5, scale.SmallFontSize - 0.5),
                    Foreground = pal.TextSecondary,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            if (tt.ShowTeacherOnCard && !string.IsNullOrWhiteSpace(c.Teacher))
            {
                cs.Children.Add(new TextBlock
                {
                    Text = c.Teacher,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = Math.Max(9.5, scale.SmallFontSize - 0.5),
                    Foreground = pal.TextSecondary,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            CourseItem capC = c;
            DateTime? capDate = colDate;
            cBox.ContextMenu = BuildCourseContextMenu(capC, capDate);

            cBox.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (_ttMatrixHost == null) return;
                _ttDragStartPoint = e.GetPosition(_ttMatrixHost);
                _ttDragPointerOffset = e.GetPosition(cBox);
                _ttPressedCourse = capC;
                _ttPressedCard = cBox;
                _ttPressedCardDate = capDate;
            };
            cBox.PreviewMouseMove += delegate(object s, MouseEventArgs e)
            {
                if (e.LeftButton == MouseButtonState.Pressed && _ttPressedCourse == capC && _ttDraggingCourse == null && _ttMatrixHost != null)
                {
                    Point curHostPos = e.GetPosition(_ttMatrixHost);
                    Vector diff = curHostPos - _ttDragStartPoint;
                    if (Math.Abs(diff.X) >= 5 || Math.Abs(diff.Y) >= 5)
                    {
                        StartTimetableCardDrag(capC, cBox, curHostPos);
                        e.Handled = true;
                    }
                }
            };
            cBox.PreviewMouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (_ttDraggingCourse == null && _ttPressedCourse == capC)
                {
                    _ttPressedCourse = null;
                    _ttPressedCard = null;
                    _ttPressedCardDate = null;
                    OpenCourseDetailDialog(capC, capDate);
                    e.Handled = true;
                }
            };

            cBox.Child = cs;
            return cBox;
        }

        private void OpenCourseDetailDialog(CourseItem course, DateTime? colDate)
        {
            if (course == null) return;
            TimetableData tt = _controller.Data.Timetable;
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 0.98);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);

            string colorHex = string.IsNullOrEmpty(course.ColorHex) ? "#3B82F6" : course.ColorHex;
            string startHm = tt.GetCourseStartTime(course);
            string endHm = tt.GetCourseEndTime(course);

            var stack = new StackPanel { Margin = new Thickness(18) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            head.Children.Add(new Border
            {
                Width = 5,
                CornerRadius = new CornerRadius(2.5),
                Background = ThemeService.BrushFromHex(colorHex),
                Margin = new Thickness(0, 2, 10, 2)
            });
            var titleStack = new StackPanel();
            titleStack.Children.Add(new TextBlock
            {
                Text = course.Name,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = pal.TextPrimary,
                TextWrapping = TextWrapping.Wrap
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = string.Format("{0} · {1} ({2}-{3})", CourseItem.GetWeekdayName(course.DayOfWeek), course.GetSectionLabel(), startHm, endHm),
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                Foreground = pal.AccentBg,
                Margin = new Thickness(0, 2, 0, 0)
            });
            head.Children.Add(titleStack);
            stack.Children.Add(head);

            var infoCard = new Border
            {
                Background = pal.SurfaceBg,
                BorderBrush = pal.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 14)
            };
            var infoStack = new StackPanel();
            infoStack.Children.Add(new TextBlock
            {
                Text = "周次范围：" + course.GetWeeksLabel(),
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12.5,
                Foreground = pal.TextPrimary,
                Margin = new Thickness(0, 0, 0, 3)
            });
            if (!string.IsNullOrWhiteSpace(course.Location))
            {
                infoStack.Children.Add(new TextBlock
                {
                    Text = "上课教室：" + course.Location,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 12.5,
                    Foreground = pal.TextSecondary,
                    Margin = new Thickness(0, 0, 0, 3)
                });
            }
            if (!string.IsNullOrWhiteSpace(course.Teacher))
            {
                infoStack.Children.Add(new TextBlock
                {
                    Text = "任课教师：" + course.Teacher,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 12.5,
                    Foreground = pal.TextSecondary
                });
            }
            infoCard.Child = infoStack;
            stack.Children.Add(infoCard);

            Border outer;
            Window dlg = GlassControlStyles.CreateBorderlessDialog(this, "课程详情", pal, scale, 410, null, stack, out outer);

            var btnRow = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var taskBtn = GlassControlStyles.CreateIconButton(Icons.MakeIconText("plus", "新建作业", pal.AccentFg, 12.5, 12, 4), pal.AccentBg, pal.AccentFg, null, new Thickness(10, 5, 10, 5), 7);
            taskBtn.Margin = new Thickness(0, 0, 6, 4);
            taskBtn.Click += delegate
            {
                dlg.Close();
                var draft = new MemoTask
                {
                    Title = course.Name + " ",
                    Notes = string.IsNullOrWhiteSpace(course.Location) ? "" : ("教室：" + course.Location),
                    Quadrant = 2,
                    DeadlineIso = colDate.HasValue ? (colDate.Value.ToString("yyyy-MM-dd") + " " + endHm) : ""
                };
                _controller.OpenNewTaskDialog(draft, this);
            };
            var editBtn = GlassControlStyles.CreateIconButton(Icons.MakeIconText("edit", "编辑", pal.TextPrimary, 12.5, 12, 4), pal.HoverBg, pal.TextPrimary, pal.Border, new Thickness(10, 5, 10, 5), 7);
            editBtn.Margin = new Thickness(0, 0, 6, 4);
            editBtn.Click += delegate
            {
                dlg.Close();
                if (MisImportDialog.OpenCourseEditorDialog(this, tt, _controller.Config, course, false))
                {
                    _controller.SaveTimetable(tt);
                    RefreshTaskViews();
                }
            };
            var skipBtn = GlassControlStyles.CreateIconButton(Icons.MakeIconText("calendar", "本周停课", pal.TextSecondary, 12.5, 12, 4), pal.HoverBg, pal.TextSecondary, pal.Border, new Thickness(10, 5, 10, 5), 7);
            skipBtn.Margin = new Thickness(0, 0, 6, 4);
            skipBtn.Click += delegate
            {
                dlg.Close();
                tt.SkipCourseInWeek(course, _viewingTimetableWeek);
                _controller.SaveTimetable(tt);
                RefreshTaskViews();
            };
            var delBtn = GlassControlStyles.CreateIconButton(Icons.MakeIconText("trash", "删除", ThemeService.BrushFromHex("#DC2626"), 12.5, 12, 4), ThemeService.BrushFromHex(pal.IsDark ? "#4C1D24" : "#FEE2E2"), ThemeService.BrushFromHex("#DC2626"), ThemeService.BrushFromHex("#FCA5A5"), new Thickness(10, 5, 10, 5), 7);
            delBtn.Margin = new Thickness(0, 0, 0, 4);
            delBtn.Click += delegate
            {
                ThemePalette dp = ThemeService.GetPalette(_controller.Config.PanelTheme, 0.98);
                UiScaleMetrics ds = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);
                if (GlassControlStyles.ShowConfirmDialog(this, "确认删除", "确定删除课程「" + course.Name + "」吗？", dp, ds, "删除课程", "取消", true))
                {
                    dlg.Close();
                    tt.Courses.Remove(course);
                    _controller.SaveTimetable(tt);
                    RefreshTaskViews();
                }
            };

            btnRow.Children.Add(taskBtn);
            btnRow.Children.Add(editBtn);
            btnRow.Children.Add(skipBtn);
            btnRow.Children.Add(delBtn);
            stack.Children.Add(btnRow);

            dlg.ShowDialog();
        }

        private void HandleCourseDroppedOnCell(CourseItem course, int targetDay, int targetStartSec)
        {
            if (course == null || _controller.Data == null || _controller.Data.Timetable == null) return;
            TimetableData tt = _controller.Data.Timetable;
            int maxSec = tt.GetMaxSectionCount();
            int span = Math.Max(0, course.EndSection - course.StartSection);
            int clampedStart = Math.Max(1, Math.Min(Math.Max(1, maxSec - span), targetStartSec));
            int clampedEnd = Math.Min(maxSec, clampedStart + span);

            if (targetDay == course.DayOfWeek && clampedStart == course.StartSection) return;

            if (course.IsSingleWeekOnly(_viewingTimetableWeek))
            {
                tt.MoveCourse(course, targetDay, clampedStart, _viewingTimetableWeek, true);
                _controller.SaveTimetable(tt);
                RefreshTaskViews();
                return;
            }

            bool? singleOnly = ShowCourseMoveScopeDialog(course, targetDay, clampedStart, clampedEnd);
            if (!singleOnly.HasValue) return;

            tt.MoveCourse(course, targetDay, clampedStart, _viewingTimetableWeek, singleOnly.Value);
            _controller.SaveTimetable(tt);
            RefreshTaskViews();
        }

        private bool? ShowCourseMoveScopeDialog(CourseItem course, int targetDay, int clampedStart, int clampedEnd)
        {
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 0.98);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);

            bool? result = null;
            var stack = new StackPanel { Margin = new Thickness(18) };
            stack.Children.Add(new TextBlock
            {
                Text = "确认移动课程时间：",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = pal.TextPrimary,
                Margin = new Thickness(0, 0, 0, 8)
            });
            stack.Children.Add(new TextBlock
            {
                Text = string.Format("「{0}」：{1} 第{2}-{3}节  →  {4} 第{5}-{6}节",
                    course.Name,
                    CourseItem.GetWeekdayName(course.DayOfWeek), course.StartSection, course.EndSection,
                    CourseItem.GetWeekdayName(targetDay), clampedStart, clampedEnd),
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12.5,
                Foreground = pal.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            });

            Border outer;
            Window dlg = GlassControlStyles.CreateBorderlessDialog(this, "选择调课生效范围", pal, scale, 430, null, stack, out outer);

            var btnRow = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = GlassControlStyles.CreateGlassButton("取消", pal.HoverBg, pal.TextSecondary, pal.Border, 12, new Thickness(12, 5, 12, 5), 7);
            cancelBtn.Margin = new Thickness(0, 0, 6, 4);
            cancelBtn.Click += delegate { result = null; dlg.Close(); };

            var globalBtn = GlassControlStyles.CreateGlassButton("全局调整", pal.SurfaceBg, pal.TextPrimary, pal.Border, 12, new Thickness(12, 5, 12, 5), 7);
            globalBtn.Margin = new Thickness(0, 0, 6, 4);
            globalBtn.Click += delegate { result = false; dlg.Close(); };

            var singleBtn = GlassControlStyles.CreateGlassButton(
                string.Format("仅调整第 {0} 周", _viewingTimetableWeek),
                pal.AccentBg, pal.AccentFg, null, 12, new Thickness(12, 5, 12, 5), 7);
            singleBtn.FontWeight = FontWeights.SemiBold;
            singleBtn.Margin = new Thickness(0, 0, 0, 4);
            singleBtn.Click += delegate { result = true; dlg.Close(); };

            btnRow.Children.Add(cancelBtn);
            btnRow.Children.Add(globalBtn);
            btnRow.Children.Add(singleBtn);
            stack.Children.Add(btnRow);

            dlg.ShowDialog();
            return result;
        }
    }
}
