using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopMemo
{
    public partial class DashboardWindow
    {
        private TextBlock _parcelCountText;
        private TextBlock _parcelHintText;
        private Button _parcelAddBtn;
        private Button _parcelPinBtn;
        private Button _parcelClearHistBtn;
        private WrapPanel _parcelActivePanel;
        private Expander _parcelHistoryExpander;
        private StackPanel _parcelHistoryPanel;

        private void BuildParcelsView()
        {
            _parcelsView = new Grid { Visibility = Visibility.Collapsed };
            _parcelsView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _parcelsView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var leftRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _parcelCountText = new TextBlock
            {
                Text = "0 件待取",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(2, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _parcelHintText = new TextBlock
            {
                Text = "点击取件码复制 · 点击「已取」可撤销",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            leftRow.Children.Add(_parcelCountText);
            leftRow.Children.Add(_parcelHintText);
            DockPanel.SetDock(leftRow, Dock.Left);
            topBar.Children.Add(leftRow);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _parcelPinBtn = GlassControlStyles.CreateIconButton(
                new TextBlock { Text = "贴桌面便签" },
                Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(10, 5, 10, 5), 8);
            _parcelPinBtn.Margin = new Thickness(0, 0, 8, 0);
            _parcelPinBtn.ToolTip = "在桌面贴一张同步待取快递码的悬浮小便签";
            _parcelPinBtn.Click += delegate { _controller.OpenOrFocusParcelsStickyNote(); };

            _parcelAddBtn = GlassControlStyles.CreateIconButton(
                new TextBlock { Text = "录入取件码" },
                Brushes.Gray, Brushes.White, null, new Thickness(12, 5, 12, 5), 8);
            _parcelAddBtn.Click += delegate { OpenAddParcelDialog(); };

            rightBtns.Children.Add(_parcelPinBtn);
            rightBtns.Children.Add(_parcelAddBtn);
            DockPanel.SetDock(rightBtns, Dock.Right);
            topBar.Children.Add(rightBtns);

            Grid.SetRow(topBar, 0);
            _parcelsView.Children.Add(topBar);

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var stack = new StackPanel { Margin = new Thickness(0, 0, 4, 8) };

            _parcelActivePanel = new WrapPanel { Orientation = Orientation.Horizontal };
            stack.Children.Add(_parcelActivePanel);

            _parcelHistoryPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var histFooter = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            _parcelClearHistBtn = GlassControlStyles.CreateIconButton(
                new TextBlock { Text = "清空已取记录" },
                Brushes.Transparent, Brushes.Black, Brushes.Gray, new Thickness(10, 4, 10, 4), 7);
            _parcelClearHistBtn.Click += delegate { _controller.ClearCompletedParcelsWithUndo(true); };
            histFooter.Children.Add(_parcelClearHistBtn);

            var histBody = new StackPanel();
            histBody.Children.Add(_parcelHistoryPanel);
            histBody.Children.Add(histFooter);

            _parcelHistoryExpander = new Expander
            {
                Header = "已取记录 (0)",
                Margin = new Thickness(0, 14, 0, 4),
                Content = histBody,
                Visibility = Visibility.Collapsed
            };
            stack.Children.Add(_parcelHistoryExpander);

            scroll.Content = stack;
            Grid.SetRow(scroll, 1);
            _parcelsView.Children.Add(scroll);
        }

        private void RefreshParcelsView()
        {
            _parcelsDirty = false;
            if (_parcelActivePanel == null) return;

            AppConfig cfg = _controller.Config;
            ThemePalette pal = ThemeService.GetPalette(cfg.PanelTheme, cfg.PanelOpacity);
            List<ParcelItem> all = _controller.Data.Parcels ?? new List<ParcelItem>();
            List<ParcelItem> active = all.Where(p => p != null && !p.Completed && !string.IsNullOrWhiteSpace(p.Code)).ToList();
            List<ParcelItem> done = all.Where(p => p != null && p.Completed && !string.IsNullOrWhiteSpace(p.Code)).ToList();

            if (_parcelPinBtn != null)
            {
                _parcelPinBtn.Background = pal.HoverBg;
                _parcelPinBtn.BorderBrush = pal.Border;
                _parcelPinBtn.BorderThickness = new Thickness(1);
                _parcelPinBtn.Content = Icons.MakeIconText("pin", "贴桌面便签", pal.AccentBg, 12.5, 12, 4);
            }
            if (_parcelAddBtn != null)
            {
                _parcelAddBtn.Background = pal.AccentBg;
                _parcelAddBtn.Content = Icons.MakeIconText("plus", "录入取件码", pal.AccentFg, 13, 12, 5);
            }
            if (_parcelClearHistBtn != null)
            {
                _parcelClearHistBtn.Background = pal.SurfaceBg;
                _parcelClearHistBtn.BorderBrush = pal.Border;
                _parcelClearHistBtn.BorderThickness = new Thickness(1);
                _parcelClearHistBtn.Content = Icons.MakeIconText("trash", "清空已取记录", pal.TextSecondary, 12, 11.5, 4);
            }

            _parcelCountText.Text = string.Format("{0} 件待取", active.Count);
            _parcelCountText.Foreground = pal.TextPrimary;
            _parcelHintText.Foreground = pal.TextSecondary;
            _parcelActivePanel.Children.Clear();
            _parcelHistoryPanel.Children.Clear();

            if (active.Count == 0)
            {
                var emptyCard = new Border
                {
                    Width = 520,
                    Padding = new Thickness(20, 26, 20, 26),
                    CornerRadius = new CornerRadius(12),
                    BorderThickness = new Thickness(1),
                    BorderBrush = pal.Border,
                    Background = pal.SurfaceBg,
                    Margin = new Thickness(2, 4, 2, 4)
                };
                var empStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                empStack.Children.Add(Icons.Make("package", 28, pal.TextSecondary, 1.4));
                empStack.Children.Add(new TextBlock
                {
                    Text = "暂无待取包裹，点击右上角「录入取件码」粘贴短信或使用 AI 识别。",
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 13,
                    Foreground = pal.TextSecondary,
                    Margin = new Thickness(0, 8, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                emptyCard.Child = empStack;
                _parcelActivePanel.Children.Add(emptyCard);
            }
            else
            {
                for (int i = 0; i < active.Count; i++)
                {
                    _parcelActivePanel.Children.Add(BuildParcelCard(active[i], pal));
                }
            }

            if (done.Count == 0)
            {
                _parcelHistoryExpander.Visibility = Visibility.Collapsed;
            }
            else
            {
                _parcelHistoryExpander.Visibility = Visibility.Visible;
                _parcelHistoryExpander.Header = string.Format("已取记录 ({0})", done.Count);
                _parcelHistoryExpander.Foreground = pal.TextSecondary;
                for (int i = 0; i < done.Count; i++)
                {
                    ParcelItem hItem = done[i];
                    var row = new Border
                    {
                        CornerRadius = new CornerRadius(10),
                        BorderThickness = new Thickness(1),
                        BorderBrush = pal.Border,
                        Background = pal.SurfaceBg,
                        Padding = new Thickness(12, 8, 10, 8),
                        Margin = new Thickness(0, 0, 0, 6)
                    };
                    var dp = new DockPanel();
                    var restoreBtn = GlassControlStyles.CreateGlassButton(
                        "放回",
                        pal.HoverBg,
                        pal.TextPrimary,
                        pal.Border,
                        11.5,
                        new Thickness(10, 3, 10, 3),
                        7);
                    restoreBtn.Click += delegate { _controller.RestoreParcel(hItem.Id); };
                    DockPanel.SetDock(restoreBtn, Dock.Right);
                    dp.Children.Add(restoreBtn);

                    var infoStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    infoStack.Children.Add(new TextBlock
                    {
                        Text = hItem.Code,
                        FontFamily = ThemeService.AppFontFamily,
                        FontSize = 13.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = pal.TextSecondary,
                        TextDecorations = TextDecorations.Strikethrough,
                        Margin = new Thickness(0, 0, 10, 0)
                    });
                    string metaStr = string.Join(" · ", new string[] { hItem.Station ?? "", hItem.Courier ?? "", hItem.CompletedAtIso ?? "" }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray());
                    infoStack.Children.Add(new TextBlock
                    {
                        Text = metaStr,
                        FontFamily = ThemeService.AppFontFamily,
                        FontSize = 12,
                        Foreground = pal.TextSecondary,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    dp.Children.Add(infoStack);

                    row.Child = dp;
                    _parcelHistoryPanel.Children.Add(row);
                }
            }
        }

        private Border BuildParcelCard(ParcelItem parcel, ThemePalette pal)
        {
            var outer = new Border
            {
                Width = 344,
                Margin = new Thickness(0, 0, 12, 12),
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                BorderBrush = pal.Border,
                Background = pal.SurfaceBg
            };
            var leftAccent = ThemeService.BrushFromHex("#C59B6D");

            var cardGrid = new Grid();
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var trim = new Border
            {
                Background = leftAccent,
                CornerRadius = new CornerRadius(11, 0, 0, 11)
            };
            Grid.SetColumn(trim, 0);
            cardGrid.Children.Add(trim);

            var bodyStack = new StackPanel { Margin = new Thickness(14, 12, 14, 10) };

            var headDock = new DockPanel();
            var doneBtn = GlassControlStyles.CreateIconButton(
                Icons.MakeIconText("check", "已取", pal.TextPrimary, 12.5, 11.5, 4),
                pal.HoverBg,
                pal.TextPrimary,
                pal.Border,
                new Thickness(10, 4, 11, 4),
                12);
            doneBtn.Click += delegate
            {
                SlashEffectAdorner.PlaySlashAndCollapse(
                    outer,
                    Color.FromRgb(197, 155, 109),
                    _controller.Config.EnableSlashAnimation,
                    delegate { _controller.CompleteParcelWithUndo(parcel.Id, true); });
            };
            DockPanel.SetDock(doneBtn, Dock.Right);
            headDock.Children.Add(doneBtn);

            var stStack = new StackPanel();
            stStack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(parcel.Station) ? "待确认驿站" : parcel.Station,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = pal.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrWhiteSpace(parcel.Courier))
            {
                stStack.Children.Add(new TextBlock
                {
                    Text = parcel.Courier,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 11.5,
                    Foreground = pal.TextSecondary,
                    Margin = new Thickness(0, 1, 0, 0)
                });
            }
            headDock.Children.Add(stStack);
            bodyStack.Children.Add(headDock);

            var codeContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            codeContent.Children.Add(new TextBlock
            {
                Text = parcel.Code,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 27,
                FontWeight = FontWeights.ExtraBold,
                Foreground = pal.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });
            var copyIcon = Icons.Make("copy", 13.5, pal.TextSecondary);
            copyIcon.Margin = new Thickness(8, 3, 0, 0);
            codeContent.Children.Add(copyIcon);

            var codeBtn = new Button
            {
                Content = codeContent,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 6, 8, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
                Cursor = Cursors.Hand,
                Focusable = false,
                ToolTip = "点击复制取件码"
            };
            codeBtn.Click += delegate
            {
                try
                {
                    Clipboard.SetText(parcel.Code);
                    _parcelHintText.Text = "已复制取件码：" + parcel.Code;
                }
                catch { }
            };
            bodyStack.Children.Add(codeBtn);

            bodyStack.Children.Add(new Border
            {
                Height = 1,
                Background = pal.Border,
                Margin = new Thickness(0, 4, 0, 6)
            });

            var footDock = new DockPanel();
            var tagTb = new TextBlock
            {
                Text = "待取件",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = leftAccent
            };
            DockPanel.SetDock(tagTb, Dock.Right);
            footDock.Children.Add(tagTb);
            footDock.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(parcel.Note) ? "轻拿轻放" : parcel.Note,
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                Foreground = pal.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            bodyStack.Children.Add(footDock);

            Grid.SetColumn(bodyStack, 1);
            cardGrid.Children.Add(bodyStack);
            outer.Child = cardGrid;
            return outer;
        }

        private void OpenAddParcelDialog()
        {
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, Math.Max(0.96, _controller.Config.PanelOpacity));
            UiScaleMetrics scale = ThemeService.GetScaleMetrics(_controller.Config.UiScale, _controller.Config.PanelFontSize);

            var root = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
            root.Children.Add(new TextBlock
            {
                Text = "粘贴取件短信（本地自动解析，也可点击 AI 智能识别）",
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.TextSecondary,
                Margin = new Thickness(0, 0, 0, 5)
            });
            var smsBox = new TextBox
            {
                Height = 76,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(8, 6, 8, 6)
            };
            root.Children.Add(smsBox);

            var parseStatus = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 11.5,
                Foreground = ThemeService.BrushFromHex("#059669"),
                Margin = new Thickness(0, 4, 0, 8),
                TextWrapping = TextWrapping.Wrap
            };
            root.Children.Add(parseStatus);

            var codeBox = new TextBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8) };
            var courierBox = new TextBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8) };
            var stationBox = new TextBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8) };
            var noteBox = new TextBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 14) };

            root.Children.Add(new TextBlock { Text = "取件码 *", FontSize = 12, Foreground = pal.TextSecondary, Margin = new Thickness(0, 0, 0, 2) });
            root.Children.Add(codeBox);
            root.Children.Add(new TextBlock { Text = "快递品牌", FontSize = 12, Foreground = pal.TextSecondary, Margin = new Thickness(0, 0, 0, 2) });
            root.Children.Add(courierBox);
            root.Children.Add(new TextBlock { Text = "驿站 / 快递柜位置", FontSize = 12, Foreground = pal.TextSecondary, Margin = new Thickness(0, 0, 0, 2) });
            root.Children.Add(stationBox);
            root.Children.Add(new TextBlock { Text = "备注（选填）", FontSize = 12, Foreground = pal.TextSecondary, Margin = new Thickness(0, 0, 0, 2) });
            root.Children.Add(noteBox);

            smsBox.TextChanged += delegate
            {
                ParcelSmsParseResult parsed = ParcelSmsParser.Parse(smsBox.Text);
                if (parsed == null)
                {
                    parseStatus.Text = "";
                    return;
                }
                if (!string.IsNullOrEmpty(parsed.Code)) codeBox.Text = parsed.Code;
                if (!string.IsNullOrEmpty(parsed.Courier)) courierBox.Text = parsed.Courier;
                if (!string.IsNullOrEmpty(parsed.Station)) stationBox.Text = parsed.Station;
                parseStatus.Foreground = ThemeService.BrushFromHex("#059669");
                parseStatus.Text = "已本地识别：" + parsed.Code + (string.IsNullOrEmpty(parsed.Station) ? "" : " · " + parsed.Station);
            };

            Border outer;
            Window dlg = GlassControlStyles.CreateBorderlessDialog(this, "录入取件码", pal, scale, 456, null, root, out outer);

            var btnRow = new DockPanel();
            var aiBtn = GlassControlStyles.CreateIconButton(
                Icons.MakeIconText("sparkles", "AI 智能识别", pal.TextPrimary, 13, 12, 5),
                pal.HoverBg,
                pal.TextPrimary,
                pal.Border,
                new Thickness(12, 6, 12, 6),
                8);
            aiBtn.Click += async delegate
            {
                string text = (smsBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(text))
                {
                    parseStatus.Foreground = ThemeService.BrushFromHex("#DC2626");
                    parseStatus.Text = "请先粘贴短信内容";
                    return;
                }
                aiBtn.IsEnabled = false;
                parseStatus.Foreground = pal.TextSecondary;
                parseStatus.Text = "正在调用云端 AI 识别…";
                ParcelExtractResult ext = await CloudSyncService.ExtractParcelsViaCloudAsync(
                    _controller.EffectiveCloudServerUrl,
                    _controller.Config.CloudAuthToken,
                    text);
                aiBtn.IsEnabled = true;
                if (!ext.Success)
                {
                    parseStatus.Foreground = ThemeService.BrushFromHex("#DC2626");
                    parseStatus.Text = "AI 识别失败：" + ext.ErrorMessage;
                    return;
                }
                if (ext.Parcels.Count == 1)
                {
                    ParcelItem one = ext.Parcels[0];
                    codeBox.Text = one.Code;
                    courierBox.Text = one.Courier;
                    stationBox.Text = one.Station;
                    noteBox.Text = one.Note;
                    parseStatus.Foreground = ThemeService.BrushFromHex("#059669");
                    parseStatus.Text = "已识别 1 个包裹：" + one.Code;
                }
                else if (ext.Parcels.Count > 1)
                {
                    for (int i = ext.Parcels.Count - 1; i >= 0; i--)
                    {
                        _controller.AddParcel(ext.Parcels[i]);
                    }
                    dlg.Close();
                }
                else
                {
                    parseStatus.Foreground = pal.TextSecondary;
                    parseStatus.Text = "未识别到明确的取件码";
                }
            };
            DockPanel.SetDock(aiBtn, Dock.Left);
            btnRow.Children.Add(aiBtn);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = GlassControlStyles.CreateGlassButton("取消", pal.HoverBg, pal.TextPrimary, pal.Border, 12, new Thickness(12, 6, 12, 6), 8);
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);
            cancelBtn.Click += delegate { dlg.Close(); };

            var saveBtn = GlassControlStyles.CreateGlassButton("添加", pal.AccentBg, pal.AccentFg, null, 12, new Thickness(15, 6, 15, 6), 8);
            saveBtn.FontWeight = FontWeights.SemiBold;
            saveBtn.Click += delegate
            {
                string code = (codeBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(code))
                {
                    parseStatus.Foreground = ThemeService.BrushFromHex("#DC2626");
                    parseStatus.Text = "请输入取件码";
                    codeBox.Focus();
                    return;
                }
                _controller.AddParcel(new ParcelItem
                {
                    Code = code,
                    Courier = (courierBox.Text ?? "").Trim(),
                    Station = (stationBox.Text ?? "").Trim(),
                    Note = (noteBox.Text ?? "").Trim()
                });
                dlg.Close();
            };
            rightBtns.Children.Add(cancelBtn);
            rightBtns.Children.Add(saveBtn);
            btnRow.Children.Add(rightBtns);
            root.Children.Add(btnRow);

            dlg.ShowDialog();
        }
    }
}
