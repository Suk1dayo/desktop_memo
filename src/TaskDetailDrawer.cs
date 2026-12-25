using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopMemo
{
    public class TaskDetailDrawer : Border
    {
        private readonly TrayAndAppController _controller;
        private MemoTask _task;
        private bool _suppressEvents = false;
        private DispatcherTimer _autoSaveTimer;
        private TranslateTransform _slideTransform;
        private ThemePalette _pal;
        private UiScaleMetrics _scale;

        private Border _headerBar;
        private TextBlock _headerTitle;
        private Button _completeToggleBtn;
        private Button _openDialogBtn;
        private Button _closeBtn;

        private TextBox _titleBox;
        private readonly Button[] _quadBtns = new Button[5]; // 0=Q1,1=Q2,2=Q3,3=Q4,4=Unclassified
        private TextBox _ddlBox;
        private TextBox _remindBox;
        private TextBox _notesBox;

        private WrapPanel _attWrap;
        private TextBlock _attEmptyText;
        private Button _addAttBtn;
        private Button _pasteAttBtn;

        private Border _aiInfoCard;
        private TextBlock _aiInfoTitle;
        private TextBlock _aiInfoReason;

        private Border _footerBar;
        private Button _deleteBtn;

        private readonly List<TextBlock> _sectionLabels = new List<TextBlock>();
        private readonly List<Button> _presetBtns = new List<Button>();

        public string CurrentTaskId { get { return _task != null ? _task.Id : ""; } }
        public bool IsOpen { get { return Visibility == Visibility.Visible && _task != null; } }

        public event Action DrawerClosed;
        public event Action<MemoTask> OpenAdvancedDialogRequested;

        public TaskDetailDrawer(TrayAndAppController controller)
        {
            _controller = controller;
            _pal = ThemeService.GetPalette(controller.Config.PanelTheme, 0.99);
            _scale = ThemeService.GetScaleMetrics(controller.Config.UiScale, controller.Config.PanelFontSize);

            Width = 340;
            HorizontalAlignment = HorizontalAlignment.Right;
            VerticalAlignment = VerticalAlignment.Stretch;
            BorderThickness = new Thickness(1, 0, 0, 0);
            Visibility = Visibility.Collapsed;

            _slideTransform = new TranslateTransform(340, 0);
            RenderTransform = _slideTransform;

            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = -2,
                Direction = 180,
                Opacity = 0.14
            };

            _autoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _autoSaveTimer.Tick += delegate
            {
                _autoSaveTimer.Stop();
                CommitTextEdits(true);
            };

            BuildUi();
            ApplyTheme(_pal, _scale);
        }

        private void BuildUi()
        {
            var root = new DockPanel();

            // Header
            _headerBar = new Border
            {
                Padding = new Thickness(14, 10, 10, 10),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            var hDock = new DockPanel();

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _completeToggleBtn = GlassControlStyles.CreateIconButton(
                Icons.Make("check", 14, Brushes.Gray), Brushes.Transparent, Brushes.Gray, Brushes.Gray, new Thickness(6, 4, 6, 4), 6);
            _completeToggleBtn.Margin = new Thickness(0, 0, 4, 0);
            _completeToggleBtn.ToolTip = "标记完成 / 取消完成";
            _completeToggleBtn.Click += delegate
            {
                if (_task == null) return;
                CommitTextEdits(false);
                _controller.ToggleTaskCompleted(_task.Id, !_task.Completed);
                UpdateCompleteButtonVisual();
            };

            _openDialogBtn = GlassControlStyles.CreateGlassButton("弹窗编辑",
                Brushes.Transparent, Brushes.Gray, Brushes.Gray, 11, new Thickness(7, 3, 7, 3), 6);
            _openDialogBtn.Margin = new Thickness(0, 0, 4, 0);
            _openDialogBtn.ToolTip = "打开完整编辑弹窗";
            _openDialogBtn.Click += delegate
            {
                if (_task == null) return;
                CommitTextEdits(false);
                Action<MemoTask> h = OpenAdvancedDialogRequested;
                if (h != null) h(_task);
            };

            _closeBtn = GlassControlStyles.CreateIconButton(
                Icons.Make("close", 14, Brushes.Gray), Brushes.Transparent, Brushes.Gray, null, new Thickness(6, 4, 6, 4), 6);
            _closeBtn.ToolTip = "关闭详情 (Esc)";
            _closeBtn.Click += delegate { CloseDrawer(true); };

            rightBtns.Children.Add(_completeToggleBtn);
            rightBtns.Children.Add(_openDialogBtn);
            rightBtns.Children.Add(_closeBtn);
            DockPanel.SetDock(rightBtns, Dock.Right);
            hDock.Children.Add(rightBtns);

            _headerTitle = new TextBlock
            {
                Text = "待办详情",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            hDock.Children.Add(_headerTitle);
            _headerBar.Child = hDock;
            DockPanel.SetDock(_headerBar, Dock.Top);
            root.Children.Add(_headerBar);

            // Footer
            _footerBar = new Border
            {
                Padding = new Thickness(14, 10, 14, 10),
                BorderThickness = new Thickness(0, 1, 0, 0)
            };
            var footDock = new DockPanel();
            _deleteBtn = GlassControlStyles.CreateIconButton(
                Icons.MakeIconText("trash", "删除此待办", ThemeService.BrushFromHex("#DC2626"), 13, 12, 5),
                ThemeService.BrushFromHex("#FEE2E2"),
                ThemeService.BrushFromHex("#DC2626"),
                ThemeService.BrushFromHex("#FCA5A5"),
                new Thickness(11, 5, 11, 5),
                7);
            _deleteBtn.ToolTip = "立即删除（可通过底部胶囊或 Ctrl+Z 撤销）";
            _deleteBtn.Click += delegate
            {
                if (_task == null) return;
                _autoSaveTimer.Stop();
                string delId = _task.Id;
                _task = null;
                Visibility = Visibility.Collapsed;
                Action closed = DrawerClosed;
                if (closed != null) closed();
                _controller.DeleteTaskWithUndo(delId, true);
            };
            DockPanel.SetDock(_deleteBtn, Dock.Left);
            footDock.Children.Add(_deleteBtn);
            footDock.Children.Add(new TextBlock
            {
                Text = "修改自动保存",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = ThemeService.BrushFromHex("#94A3B8")
            });
            _footerBar.Child = footDock;
            DockPanel.SetDock(_footerBar, Dock.Bottom);
            root.Children.Add(_footerBar);

            // Scrollable Body
            var scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var body = new StackPanel { Margin = new Thickness(14, 12, 14, 14) };

            // Title
            body.Children.Add(MakeLabel("标题"));
            _titleBox = new TextBox
            {
                Padding = new Thickness(9, 6, 9, 6),
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 10)
            };
            _titleBox.TextChanged += delegate
            {
                if (_suppressEvents || _task == null) return;
                _autoSaveTimer.Stop();
                _autoSaveTimer.Start();
            };
            _titleBox.LostFocus += delegate
            {
                if (_suppressEvents || _task == null) return;
                _autoSaveTimer.Stop();
                CommitTextEdits(true);
            };
            _titleBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    _autoSaveTimer.Stop();
                    CommitTextEdits(true);
                    e.Handled = true;
                }
            };
            body.Children.Add(_titleBox);

            // Quadrant pills
            body.Children.Add(MakeLabel("象限优先级"));
            var qWrap = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
            string[] qLabels = new string[] { "Q1 立刻", "Q2 计划", "Q3 尽快", "Q4 稍后", "未分类" };
            int[] qValues = new int[] { 1, 2, 3, 4, 0 };
            for (int i = 0; i < 5; i++)
            {
                int qv = qValues[i];
                var btn = GlassControlStyles.CreateGlassButton(qLabels[i], Brushes.Transparent, Brushes.Black, Brushes.Gray, 11.5, new Thickness(8, 4, 8, 4), 7);
                btn.Margin = new Thickness(0, 0, 5, 5);
                btn.Click += delegate
                {
                    if (_task == null) return;
                    CommitTextEdits(false);
                    _task.Quadrant = qv;
                    _controller.SaveTaskEdits(_task, true);
                    UpdateQuadrantPills();
                };
                _quadBtns[i] = btn;
                qWrap.Children.Add(btn);
            }
            body.Children.Add(qWrap);

            // DDL
            body.Children.Add(MakeLabel("截止时间 (DDL)"));
            _ddlBox = new TextBox
            {
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 3, 0, 5),
                ToolTip = "格式：yyyy-MM-dd HH:mm，留空清除"
            };
            _ddlBox.LostFocus += delegate
            {
                if (_suppressEvents || _task == null) return;
                CommitTextEdits(true);
            };
            _ddlBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { CommitTextEdits(true); e.Handled = true; }
            };
            body.Children.Add(_ddlBox);

            var ddlPresets = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            ddlPresets.Children.Add(MakePresetBtn("清除", delegate { SetDdlAndSave(null); }));
            ddlPresets.Children.Add(MakePresetBtn("1h后", delegate { SetDdlAndSave(DateTime.Now.AddHours(1)); }));
            ddlPresets.Children.Add(MakePresetBtn("今晚", delegate { SetDdlAndSave(DateTime.Today.AddHours(23).AddMinutes(59)); }));
            ddlPresets.Children.Add(MakePresetBtn("明晚", delegate { SetDdlAndSave(DateTime.Today.AddDays(1).AddHours(23).AddMinutes(59)); }));
            ddlPresets.Children.Add(MakePresetBtn("3天后", delegate { SetDdlAndSave(DateTime.Today.AddDays(3).AddHours(20)); }));
            body.Children.Add(ddlPresets);

            // Reminder
            body.Children.Add(MakeLabel("提醒时间"));
            _remindBox = new TextBox
            {
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 3, 0, 5),
                ToolTip = "格式：yyyy-MM-dd HH:mm，留空清除"
            };
            _remindBox.LostFocus += delegate
            {
                if (_suppressEvents || _task == null) return;
                CommitTextEdits(true);
            };
            body.Children.Add(_remindBox);

            var remPresets = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            remPresets.Children.Add(MakePresetBtn("清除", delegate { SetRemindAndSave(null); }));
            remPresets.Children.Add(MakePresetBtn("DDL前30m", delegate
            {
                if (_task == null) return;
                DateTime? ddl = MemoTask.ParseIsoDateTime(_ddlBox.Text);
                if (ddl.HasValue) SetRemindAndSave(ddl.Value.AddMinutes(-30));
            }));
            remPresets.Children.Add(MakePresetBtn("1h后", delegate { SetRemindAndSave(DateTime.Now.AddHours(1)); }));
            body.Children.Add(remPresets);

            // Notes
            body.Children.Add(MakeLabel("详细备注"));
            _notesBox = new TextBox
            {
                MinHeight = 84,
                MaxHeight = 160,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 3, 0, 12)
            };
            _notesBox.TextChanged += delegate
            {
                if (_suppressEvents || _task == null) return;
                _autoSaveTimer.Stop();
                _autoSaveTimer.Start();
            };
            _notesBox.LostFocus += delegate
            {
                if (_suppressEvents || _task == null) return;
                _autoSaveTimer.Stop();
                CommitTextEdits(true);
            };
            body.Children.Add(_notesBox);

            // Attachments
            var attHead = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            var attBtns = new StackPanel { Orientation = Orientation.Horizontal };
            _addAttBtn = GlassControlStyles.CreateGlassButton("添加图片", Brushes.Transparent, Brushes.Black, Brushes.Gray, 11, new Thickness(7, 2, 7, 2), 6);
            _addAttBtn.Margin = new Thickness(0, 0, 4, 0);
            _addAttBtn.Click += OnAddAttachmentClicked;
            _pasteAttBtn = GlassControlStyles.CreateGlassButton("粘贴截图", Brushes.Transparent, Brushes.Black, Brushes.Gray, 11, new Thickness(7, 2, 7, 2), 6);
            _pasteAttBtn.Click += OnPasteAttachmentClicked;
            attBtns.Children.Add(_addAttBtn);
            attBtns.Children.Add(_pasteAttBtn);
            DockPanel.SetDock(attBtns, Dock.Right);
            attHead.Children.Add(attBtns);
            attHead.Children.Add(MakeLabel("图片附件"));
            body.Children.Add(attHead);

            _attWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            _attEmptyText = new TextBlock
            {
                Text = "暂无附件",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 10)
            };
            body.Children.Add(_attWrap);
            body.Children.Add(_attEmptyText);

            // AI Info Card
            _aiInfoCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 8, 0, 4),
                Visibility = Visibility.Collapsed
            };
            var aiStack = new StackPanel();
            _aiInfoTitle = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 2)
            };
            _aiInfoReason = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 16
            };
            aiStack.Children.Add(_aiInfoTitle);
            aiStack.Children.Add(_aiInfoReason);
            _aiInfoCard.Child = aiStack;
            body.Children.Add(_aiInfoCard);

            scroller.Content = body;
            root.Children.Add(scroller);
            Child = root;
        }

        private TextBlock MakeLabel(string text)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _sectionLabels.Add(tb);
            return tb;
        }

        private Button MakePresetBtn(string text, Action onClick)
        {
            var b = GlassControlStyles.CreateGlassButton(text, Brushes.Transparent, Brushes.Black, Brushes.Gray, 11, new Thickness(7, 2.5, 7, 2.5), 6);
            b.Margin = new Thickness(0, 0, 4, 4);
            b.Click += delegate { onClick(); };
            _presetBtns.Add(b);
            return b;
        }

        private void SetDdlAndSave(DateTime? dt)
        {
            if (_task == null) return;
            _suppressEvents = true;
            _ddlBox.Text = MemoTask.FormatIso(dt);
            _suppressEvents = false;
            CommitTextEdits(true);
        }

        private void SetRemindAndSave(DateTime? dt)
        {
            if (_task == null) return;
            _suppressEvents = true;
            _remindBox.Text = MemoTask.FormatIso(dt);
            _suppressEvents = false;
            _task.Reminded = false;
            CommitTextEdits(true);
        }

        public void OpenForTask(MemoTask task)
        {
            if (task == null) return;
            if (_task != null && _task.Id != task.Id)
            {
                _autoSaveTimer.Stop();
                CommitTextEdits(false);
            }

            _task = task;
            LoadValuesFromTask();
            bool wasHidden = Visibility != Visibility.Visible;
            Visibility = Visibility.Visible;

            if (wasHidden)
            {
                _slideTransform.X = 340;
                var anim = new DoubleAnimation(340, 0, new Duration(TimeSpan.FromMilliseconds(165)))
                {
                    EasingFunction = SpringAnimationHelper.CreateIosFluid()
                };
                Timeline.SetDesiredFrameRate(anim, SpringAnimationHelper.TargetFrameRate);
                _slideTransform.BeginAnimation(TranslateTransform.XProperty, anim);
            }
        }

        public void CloseDrawer(bool animate)
        {
            _autoSaveTimer.Stop();
            if (_task != null)
            {
                CommitTextEdits(false);
            }
            if (Visibility != Visibility.Visible)
            {
                _task = null;
                return;
            }

            _task = null;
            Action closed = DrawerClosed;
            if (!animate || PresentationSource.FromVisual(this) == null)
            {
                _slideTransform.BeginAnimation(TranslateTransform.XProperty, null);
                _slideTransform.X = 340;
                Visibility = Visibility.Collapsed;
                if (closed != null) closed();
                return;
            }

            var anim = new DoubleAnimation(340, new Duration(TimeSpan.FromMilliseconds(120)))
            {
                EasingFunction = SpringAnimationHelper.CreateIosFluid()
            };
            Timeline.SetDesiredFrameRate(anim, SpringAnimationHelper.TargetFrameRate);
            bool done = false;
            anim.Completed += delegate
            {
                if (done) return;
                done = true;
                Visibility = Visibility.Collapsed;
                if (closed != null) closed();
            };
            _slideTransform.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        public void RefreshIfOpen()
        {
            if (_task == null || Visibility != Visibility.Visible) return;
            MemoTask live = _controller.Data.Tasks.FirstOrDefault(t => t != null && t.Id == _task.Id);
            if (live == null)
            {
                CloseDrawer(false);
                return;
            }
            _task = live;
            if (!_titleBox.IsKeyboardFocused && !_notesBox.IsKeyboardFocused && !_ddlBox.IsKeyboardFocused && !_remindBox.IsKeyboardFocused)
            {
                LoadValuesFromTask();
            }
            else
            {
                UpdateCompleteButtonVisual();
                UpdateQuadrantPills();
                RenderAttachments();
            }
        }

        private void LoadValuesFromTask()
        {
            if (_task == null) return;
            _suppressEvents = true;
            try
            {
                _titleBox.Text = _task.Title ?? "";
                _ddlBox.Text = _task.DeadlineIso ?? "";
                _remindBox.Text = _task.RemindAtIso ?? "";
                _notesBox.Text = _task.Notes ?? "";
                UpdateCompleteButtonVisual();
                UpdateQuadrantPills();
                RenderAttachments();

                if (_task.AiScore > 0)
                {
                    _aiInfoCard.Visibility = Visibility.Visible;
                    _aiInfoTitle.Text = string.Format("AI 优先级评分：{0}", _task.AiScore);
                    _aiInfoReason.Text = string.IsNullOrWhiteSpace(_task.AiReason) ? "已由 AI 评估" : _task.AiReason;
                }
                else
                {
                    _aiInfoCard.Visibility = Visibility.Collapsed;
                }
            }
            finally
            {
                _suppressEvents = false;
            }
        }

        private void CommitTextEdits(bool refreshViews)
        {
            if (_task == null) return;
            bool changed = false;

            string newTitle = (_titleBox.Text ?? "").Trim();
            if (!string.IsNullOrEmpty(newTitle) && !string.Equals(_task.Title, newTitle, StringComparison.Ordinal))
            {
                _task.Title = newTitle;
                changed = true;
            }

            string newNotes = _notesBox.Text ?? "";
            if (!string.Equals(_task.Notes ?? "", newNotes, StringComparison.Ordinal))
            {
                _task.Notes = newNotes;
                changed = true;
            }

            string rawDdl = (_ddlBox.Text ?? "").Trim();
            string normDdl = string.IsNullOrEmpty(rawDdl) ? "" : MemoTask.FormatIso(MemoTask.ParseIsoDateTime(rawDdl));
            if (string.IsNullOrEmpty(rawDdl) || !string.IsNullOrEmpty(normDdl))
            {
                if (!string.Equals(_task.DeadlineIso ?? "", normDdl, StringComparison.Ordinal))
                {
                    _task.DeadlineIso = normDdl;
                    changed = true;
                }
            }

            string rawRem = (_remindBox.Text ?? "").Trim();
            string normRem = string.IsNullOrEmpty(rawRem) ? "" : MemoTask.FormatIso(MemoTask.ParseIsoDateTime(rawRem));
            if (string.IsNullOrEmpty(rawRem) || !string.IsNullOrEmpty(normRem))
            {
                if (!string.Equals(_task.RemindAtIso ?? "", normRem, StringComparison.Ordinal))
                {
                    _task.RemindAtIso = normRem;
                    _task.Reminded = false;
                    changed = true;
                }
            }

            if (changed)
            {
                _controller.SaveTaskEdits(_task, refreshViews);
            }
        }

        private void UpdateCompleteButtonVisual()
        {
            if (_task == null || _completeToggleBtn == null) return;
            if (_task.Completed)
            {
                _completeToggleBtn.Background = ThemeService.BrushFromHex("#10B981");
                _completeToggleBtn.BorderBrush = ThemeService.BrushFromHex("#10B981");
                _completeToggleBtn.BorderThickness = new Thickness(1);
                _completeToggleBtn.Content = Icons.Make("check", 13.5, Brushes.White);
            }
            else
            {
                _completeToggleBtn.Background = _pal.HoverBg;
                _completeToggleBtn.BorderBrush = _pal.Border;
                _completeToggleBtn.BorderThickness = new Thickness(1);
                _completeToggleBtn.Content = Icons.Make("check", 13.5, _pal.TextSecondary);
            }
        }

        private void UpdateQuadrantPills()
        {
            int[] qValues = new int[] { 1, 2, 3, 4, 0 };
            for (int i = 0; i < 5; i++)
            {
                Button b = _quadBtns[i];
                if (b == null) continue;
                bool active = _task != null && _task.Quadrant == qValues[i];
                QuadrantVisual qv = ThemeService.GetQuadrantVisual(qValues[i], _pal.IsDark);
                if (active)
                {
                    b.Background = ThemeService.BrushFromHex(qv.AccentHex);
                    b.Foreground = Brushes.White;
                    b.BorderBrush = ThemeService.BrushFromHex(qv.AccentHex);
                    b.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    b.Background = _pal.HoverBg;
                    b.Foreground = _pal.TextSecondary;
                    b.BorderBrush = _pal.Border;
                    b.FontWeight = FontWeights.Normal;
                }
            }
        }

        private void RenderAttachments()
        {
            _attWrap.Children.Clear();
            if (_task == null || _task.AttachmentFiles == null || _task.AttachmentFiles.Count == 0)
            {
                _attEmptyText.Visibility = Visibility.Visible;
                return;
            }
            _attEmptyText.Visibility = Visibility.Collapsed;

            var validPaths = new List<string>();
            for (int i = 0; i < _task.AttachmentFiles.Count; i++)
            {
                string p = _controller.Storage.GetAttachmentPath(_task.AttachmentFiles[i]);
                if (!string.IsNullOrEmpty(p) && File.Exists(p)) validPaths.Add(p);
            }

            for (int i = 0; i < _task.AttachmentFiles.Count; i++)
            {
                string fileName = _task.AttachmentFiles[i];
                string fullPath = _controller.Storage.GetAttachmentPath(fileName);
                var card = new Border
                {
                    Width = 56,
                    Height = 56,
                    CornerRadius = new CornerRadius(7),
                    BorderThickness = new Thickness(1),
                    BorderBrush = _pal.Border,
                    Background = _pal.HoverBg,
                    Margin = new Thickness(0, 0, 6, 6),
                    ClipToBounds = true,
                    Cursor = Cursors.Hand
                };
                var g = new Grid();
                if (!string.IsNullOrEmpty(fullPath) && File.Exists(fullPath))
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 120;
                        bmp.UriSource = new Uri(fullPath);
                        bmp.EndInit();
                        bmp.Freeze();
                        var img = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
                        g.Children.Add(img);
                        string capPath = fullPath;
                        img.MouseLeftButtonUp += delegate
                        {
                            int idx = validPaths.IndexOf(capPath);
                            ImageAttachmentHelper.ShowImagePreviewDialog(validPaths, idx < 0 ? 0 : idx, Window.GetWindow(this), _controller.Config.PanelTheme);
                        };
                    }
                    catch { }
                }
                else
                {
                    g.Children.Add(new TextBlock
                    {
                        Text = "待同步",
                        FontSize = 10,
                        Foreground = _pal.TextSecondary,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                string capName = fileName;
                var rmBtn = GlassControlStyles.CreateIconButton(
                    Icons.Make("close", 9.5, Brushes.White),
                    ThemeService.BrushFromHexAlpha("#111827", 190),
                    Brushes.White,
                    null,
                    new Thickness(3, 2, 3, 2),
                    4);
                rmBtn.HorizontalAlignment = HorizontalAlignment.Right;
                rmBtn.VerticalAlignment = VerticalAlignment.Top;
                rmBtn.Margin = new Thickness(2);
                rmBtn.Click += delegate
                {
                    if (_task == null) return;
                    _task.AttachmentFiles.Remove(capName);
                    _controller.SaveTaskEdits(_task, true);
                    RenderAttachments();
                };
                g.Children.Add(rmBtn);
                card.Child = g;
                _attWrap.Children.Add(card);
            }
        }

        private void OnAddAttachmentClicked(object sender, RoutedEventArgs e)
        {
            if (_task == null) return;
            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择附件图片",
                Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.webp",
                Multiselect = true
            };
            if (ofd.ShowDialog() != true) return;
            if (_task.AttachmentFiles == null) _task.AttachmentFiles = new List<string>();
            for (int i = 0; i < ofd.FileNames.Length; i++)
            {
                byte[] jpg = ImageAttachmentHelper.CompressImageFileToJpeg(ofd.FileNames[i], 1400, 82);
                if (jpg != null)
                {
                    string saved = _controller.Storage.SaveAttachmentBytes(jpg, ".jpg");
                    if (!string.IsNullOrEmpty(saved)) _task.AttachmentFiles.Add(saved);
                }
            }
            _controller.SaveTaskEdits(_task, true);
            RenderAttachments();
        }

        private void OnPasteAttachmentClicked(object sender, RoutedEventArgs e)
        {
            if (_task == null) return;
            try
            {
                if (!Clipboard.ContainsImage()) return;
                BitmapSource src = Clipboard.GetImage();
                if (src == null) return;
                byte[] jpg = ImageAttachmentHelper.CompressBitmapSourceToJpeg(src, 1400, 82);
                if (jpg == null) return;
                string saved = _controller.Storage.SaveAttachmentBytes(jpg, ".jpg");
                if (!string.IsNullOrEmpty(saved))
                {
                    if (_task.AttachmentFiles == null) _task.AttachmentFiles = new List<string>();
                    _task.AttachmentFiles.Add(saved);
                    _controller.SaveTaskEdits(_task, true);
                    RenderAttachments();
                }
            }
            catch { }
        }

        public void ApplyTheme(ThemePalette pal, UiScaleMetrics scale)
        {
            _pal = pal ?? ThemeService.GetPalette("claude_warm", 0.99);
            _scale = scale ?? ThemeService.GetScaleMetrics("standard", 13);

            Background = _pal.PopupBg;
            BorderBrush = _pal.Border;
            _headerBar.Background = _pal.HeaderBg;
            _headerBar.BorderBrush = _pal.Border;
            _headerTitle.Foreground = _pal.TextPrimary;
            _footerBar.Background = _pal.HeaderBg;
            _footerBar.BorderBrush = _pal.Border;

            _openDialogBtn.Background = _pal.HoverBg;
            _openDialogBtn.Foreground = _pal.TextPrimary;
            _openDialogBtn.BorderBrush = _pal.Border;
            _closeBtn.Content = Icons.Make("close", 14, _pal.TextSecondary);

            _deleteBtn.Background = ThemeService.BrushFromHex(_pal.IsDark ? "#4C1D24" : "#FEE2E2");
            _deleteBtn.BorderBrush = ThemeService.BrushFromHex("#FCA5A5");

            for (int i = 0; i < _sectionLabels.Count; i++)
            {
                _sectionLabels[i].Foreground = _pal.TextSecondary;
            }
            for (int i = 0; i < _presetBtns.Count; i++)
            {
                _presetBtns[i].Background = _pal.HoverBg;
                _presetBtns[i].Foreground = _pal.TextSecondary;
                _presetBtns[i].BorderBrush = _pal.Border;
            }
            _addAttBtn.Background = _pal.HoverBg;
            _addAttBtn.Foreground = _pal.TextPrimary;
            _addAttBtn.BorderBrush = _pal.Border;
            _pasteAttBtn.Background = _pal.HoverBg;
            _pasteAttBtn.Foreground = _pal.TextPrimary;
            _pasteAttBtn.BorderBrush = _pal.Border;
            _attEmptyText.Foreground = _pal.TextSecondary;

            _aiInfoCard.Background = _pal.HoverBg;
            _aiInfoCard.BorderBrush = _pal.Border;
            _aiInfoTitle.Foreground = _pal.AccentBg;
            _aiInfoReason.Foreground = _pal.TextSecondary;

            UpdateCompleteButtonVisual();
            UpdateQuadrantPills();
        }
    }
}
