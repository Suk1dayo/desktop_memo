using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopMemo
{
    public partial class DashboardWindow
    {
        private StackPanel _stickiesListPanel;
        private Button _stkNewPureBtn;
        private Button _stkNewRichBtn;
        private Button _stkNewAllBtn;
        private Button _stkNewTtBtn;
        private Button _stkNewParcelBtn;
        private Button _stkShowAllBtn;
        private Button _stkLockAllBtn;
        private Button _stkUnlockAllBtn;

        private void BuildStickiesView()
        {
            _stickiesView = new Grid { Visibility = Visibility.Collapsed };
            _stickiesView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _stickiesView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };

            _stkNewPureBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "新建纯待办便签" }, Brushes.Gray, Brushes.White, null, new Thickness(11, 5, 11, 5), 8);
            _stkNewPureBtn.Margin = new Thickness(0, 0, 8, 6);
            _stkNewPureBtn.Click += delegate { _controller.CreateNewStickyNote("custom", false); };

            _stkNewRichBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "新建图文随手记" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(10, 5, 10, 5), 8);
            _stkNewRichBtn.Margin = new Thickness(0, 0, 8, 6);
            _stkNewRichBtn.Click += delegate { _controller.CreateNewStickyNote("custom", true); };

            _stkNewAllBtn = GlassControlStyles.CreateGlassButton("贴出「全部日程」", Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(10, 5, 10, 5), 8);
            _stkNewAllBtn.Margin = new Thickness(0, 0, 8, 6);
            _stkNewAllBtn.Click += delegate { _controller.CreateNewStickyNote("all", false); };

            _stkNewTtBtn = GlassControlStyles.CreateGlassButton("贴出「今日课表」", Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(10, 5, 10, 5), 8);
            _stkNewTtBtn.Margin = new Thickness(0, 0, 8, 6);
            _stkNewTtBtn.Click += delegate { _controller.OpenOrFocusTimetableStickyNote(); };

            _stkNewParcelBtn = GlassControlStyles.CreateGlassButton("贴出「取件盒」", Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(10, 5, 10, 5), 8);
            _stkNewParcelBtn.Margin = new Thickness(0, 0, 8, 6);
            _stkNewParcelBtn.Click += delegate { _controller.OpenOrFocusParcelsStickyNote(); };

            _stkShowAllBtn = GlassControlStyles.CreateGlassButton("显示全部", Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(10, 5, 10, 5), 8);
            _stkShowAllBtn.Margin = new Thickness(0, 0, 8, 6);
            _stkShowAllBtn.Click += delegate { _controller.SetAllStickiesVisible(true); };

            _stkLockAllBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "锁定全部" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(10, 5, 10, 5), 8);
            _stkLockAllBtn.Margin = new Thickness(0, 0, 8, 6);
            _stkLockAllBtn.ToolTip = "仅锁定所有独立桌面便签，不影响主面板";
            _stkLockAllBtn.Click += delegate { _controller.SetAllStickiesLocked(true); };

            _stkUnlockAllBtn = GlassControlStyles.CreateIconButton(new TextBlock { Text = "解锁全部" }, Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(10, 5, 10, 5), 8);
            _stkUnlockAllBtn.Margin = new Thickness(0, 0, 0, 6);
            _stkUnlockAllBtn.Click += delegate { _controller.SetAllStickiesLocked(false); };

            toolbar.Children.Add(_stkNewPureBtn);
            toolbar.Children.Add(_stkNewRichBtn);
            toolbar.Children.Add(_stkNewAllBtn);
            toolbar.Children.Add(_stkNewTtBtn);
            toolbar.Children.Add(_stkNewParcelBtn);
            toolbar.Children.Add(_stkShowAllBtn);
            toolbar.Children.Add(_stkLockAllBtn);
            toolbar.Children.Add(_stkUnlockAllBtn);
            Grid.SetRow(toolbar, 0);
            _stickiesView.Children.Add(toolbar);

            var scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _stickiesListPanel = new StackPanel();
            scroller.Content = _stickiesListPanel;
            Grid.SetRow(scroller, 1);
            _stickiesView.Children.Add(scroller);
        }

        private void RefreshStickiesToolbarTheme(ThemePalette pal)
        {
            if (_stkNewPureBtn != null)
            {
                _stkNewPureBtn.Background = pal.AccentBg;
                _stkNewPureBtn.Content = Icons.MakeIconText("plus", "新建纯待办便签", pal.AccentFg, 13, 12, 5);
            }
            if (_stkNewRichBtn != null)
            {
                _stkNewRichBtn.Background = pal.HoverBg;
                _stkNewRichBtn.BorderBrush = pal.Border;
                _stkNewRichBtn.BorderThickness = new Thickness(1);
                _stkNewRichBtn.Content = Icons.MakeIconText("sticky", "新建图文随手记", pal.AccentBg, 13, 12, 5);
            }
            Button[] secBtns = new Button[] { _stkNewAllBtn, _stkNewTtBtn, _stkNewParcelBtn, _stkShowAllBtn };
            for (int i = 0; i < secBtns.Length; i++)
            {
                if (secBtns[i] == null) continue;
                secBtns[i].Background = pal.SurfaceBg;
                secBtns[i].Foreground = pal.TextPrimary;
                secBtns[i].BorderBrush = pal.Border;
                secBtns[i].BorderThickness = new Thickness(1);
            }
            if (_stkLockAllBtn != null)
            {
                _stkLockAllBtn.Background = pal.SurfaceBg;
                _stkLockAllBtn.BorderBrush = pal.Border;
                _stkLockAllBtn.BorderThickness = new Thickness(1);
                _stkLockAllBtn.Content = Icons.MakeIconText("lock", "锁定全部", pal.TextPrimary, 12.5, 12, 4);
            }
            if (_stkUnlockAllBtn != null)
            {
                _stkUnlockAllBtn.Background = pal.SurfaceBg;
                _stkUnlockAllBtn.BorderBrush = pal.Border;
                _stkUnlockAllBtn.BorderThickness = new Thickness(1);
                _stkUnlockAllBtn.Content = Icons.MakeIconText("unlock", "解锁全部", pal.TextPrimary, 12.5, 12, 4);
            }
        }

        public void RefreshStickiesManagerView()
        {
            _stickiesDirty = false;
            if (_stickiesListPanel == null) return;
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, _controller.Config.PanelOpacity);
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);
            _stickiesListPanel.Children.Clear();

            List<StickyNote> notes = _controller.Data.StickyNotes;
            if (notes.Count == 0)
            {
                _stickiesListPanel.Children.Add(new TextBlock
                {
                    Text = "还没有独立桌面便签，点击上方「新建纯待办便签」即可贴出一张。",
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = scale.FontSize,
                    Foreground = pal.TextSecondary,
                    Margin = new Thickness(6, 12, 6, 6)
                });
                return;
            }

            for (int i = 0; i < notes.Count; i++)
            {
                StickyNote note = notes[i];
                ThemePalette ntp = ThemeService.GetPalette(note.Theme, 1.0);

                var row = new Border
                {
                    Background = pal.SurfaceBg,
                    BorderBrush = pal.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(scale.CornerRadius),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                var dock = new DockPanel();
                var swatch = new Border
                {
                    Width = 18,
                    Height = 18,
                    CornerRadius = new CornerRadius(5),
                    Background = ThemeService.BrushFromHex(ntp.SwatchHex),
                    BorderBrush = pal.Border,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(swatch, Dock.Left);
                dock.Children.Add(swatch);

                var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                infoStack.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(note.Title) ? "（未命名便签）" : note.Title,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = scale.FontSize + 0.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = pal.TextPrimary
                });
                var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
                metaRow.Children.Add(new TextBlock
                {
                    Text = string.Format("类型：{0} · 主题：{1} · {2} · ",
                        StickyNote.GetFilterModeLabel(note.FilterMode),
                        ntp.DisplayName,
                        Win32Native.GetPinModeLabel(note.PinMode)),
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = scale.SmallFontSize,
                    Foreground = pal.TextSecondary,
                    VerticalAlignment = VerticalAlignment.Center
                });
                metaRow.Children.Add(Icons.MakeIconText(
                    note.Locked ? "lock" : "unlock",
                    note.Locked ? "已锁定" : "未锁定",
                    pal.TextSecondary,
                    11,
                    scale.SmallFontSize,
                    3));
                infoStack.Children.Add(metaRow);
                dock.Children.Add(infoStack);

                var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                var visBtn = GlassControlStyles.CreateGlassButton(note.Visible ? "隐藏" : "贴到桌面",
                    note.Visible ? pal.HoverBg : pal.AccentBg,
                    note.Visible ? pal.TextPrimary : pal.AccentFg,
                    note.Visible ? pal.Border : null,
                    scale.SmallFontSize + 1, scale.SmallButtonPadding, 7);
                visBtn.Margin = new Thickness(0, 0, 6, 0);
                visBtn.Click += delegate
                {
                    if (!note.Visible && _controller.Config.DisplayMode == "panel")
                    {
                        _controller.SetDisplayMode("both");
                    }
                    _controller.SetStickyNoteVisible(note.Id, !note.Visible);
                };

                var delBtn = GlassControlStyles.CreateGlassButton("删除",
                    ThemeService.BrushFromHex(pal.IsDark ? "#4C1D24" : "#FEE2E2"),
                    ThemeService.BrushFromHex("#DC2626"),
                    ThemeService.BrushFromHex("#FCA5A5"),
                    scale.SmallFontSize + 1, scale.SmallButtonPadding, 7);
                delBtn.Click += delegate
                {
                    if (GlassControlStyles.ShowConfirmDialog(this, "确认删除", "确定删除便签「" + note.Title + "」吗？", pal, scale, "删除便签", "取消", true))
                    {
                        _controller.DeleteStickyNote(note.Id);
                    }
                };

                btns.Children.Add(visBtn);
                btns.Children.Add(delBtn);
                DockPanel.SetDock(btns, Dock.Right);
                dock.Children.Add(btns);

                row.Child = dock;
                _stickiesListPanel.Children.Add(row);
            }
        }
    }
}
