using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopMemo
{
    public partial class DashboardWindow
    {
        private readonly Border[] _aiActionCards = new Border[3];
        private readonly FrameworkElement[] _aiActionIconHosts = new FrameworkElement[3];
        private readonly TextBlock[] _aiActionTitles = new TextBlock[3];
        private readonly TextBlock[] _aiActionDescs = new TextBlock[3];
        private Border[] _aiActionIconBoxes = new Border[3];
        private Button _aiViewUndoBtn;

        private ComboBox _aiPresetCombo;
        private TextBox _aiBaseUrlBox;
        private PasswordBox _aiKeyPasswordBox;
        private TextBox _aiKeyPlainBox;
        private bool _showPlainKey = false;
        private TextBox _aiModelBox;
        private TextBox _aiCustomPromptBox;
        private TextBox _wxExportOutBox;
        private TextBlock _aiTestResultText;

        private void BuildAiView()
        {
            _aiView = new ScrollViewer
            {
                Visibility = Visibility.Collapsed,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            var stack = new StackPanel { Margin = new Thickness(0, 0, 4, 12) };

            // Quick-action cards row
            var actionGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            string[] actIcons = new string[] { "image", "sparkles", "package" };
            string[] actTitles = new string[] { "聊天 / 截图提取", "四象限智能排序", "短信取件码提取" };
            string[] actDescs = new string[]
            {
                "粘贴聊天文本、截图或导出文件，自动拆解待办与 DDL。",
                "结合紧迫度与个人偏好，自动评估优先级并归类。",
                "粘贴快递短信或调用云端 AI，快速入库待取件。"
            };

            for (int i = 0; i < 3; i++)
            {
                int capI = i;
                var card = new Border
                {
                    CornerRadius = new CornerRadius(11),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 13, 14, 13),
                    Margin = new Thickness(i == 0 ? 0 : 6, 0, i == 2 ? 0 : 6, 0),
                    Cursor = Cursors.Hand
                };
                var cs = new StackPanel();
                var iconBox = new Border
                {
                    Width = 34,
                    Height = 34,
                    CornerRadius = new CornerRadius(9),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 9)
                };
                _aiActionIconBoxes[i] = iconBox;
                _aiActionIconHosts[i] = Icons.Make(actIcons[i], 17, Brushes.Gray);
                iconBox.Child = _aiActionIconHosts[i];
                cs.Children.Add(iconBox);

                var tTb = new TextBlock
                {
                    Text = actTitles[i],
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 13.5,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 4)
                };
                _aiActionTitles[i] = tTb;
                cs.Children.Add(tTb);

                var dTb = new TextBlock
                {
                    Text = actDescs[i],
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 17
                };
                _aiActionDescs[i] = dTb;
                cs.Children.Add(dTb);

                if (i == 1)
                {
                    _aiViewUndoBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton(
                        "撤销上次排序", Brushes.Transparent, Brushes.Black, Brushes.Gray, 11, new Thickness(8, 3, 8, 3), 6));
                    _aiViewUndoBtn.HorizontalAlignment = HorizontalAlignment.Left;
                    _aiViewUndoBtn.Margin = new Thickness(0, 8, 0, 0);
                    _aiViewUndoBtn.Visibility = _controller.CanUndoAiSort ? Visibility.Visible : Visibility.Collapsed;
                    _aiViewUndoBtn.Click += delegate(object s, RoutedEventArgs e)
                    {
                        e.Handled = true;
                        _controller.UndoLastAiSort();
                    };
                    cs.Children.Add(_aiViewUndoBtn);
                }

                card.Child = cs;
                card.MouseLeftButtonUp += delegate
                {
                    if (capI == 0) _controller.OpenChatExtractDialog("", this);
                    else if (capI == 1) OnAiSortClicked(this, new RoutedEventArgs());
                    else OpenAddParcelDialog();
                };
                _aiActionCards[i] = card;
                Grid.SetColumn(card, i);
                actionGrid.Children.Add(card);
            }
            stack.Children.Add(actionGrid);

            // AI Provider Config Card
            var aiCard = CreateThemedCard("sliders", "AI 服务配置");
            var aiBodyStack = (StackPanel)aiCard.Child;
            var aiGrid = new Grid();
            aiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(126) });
            aiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _aiPresetCombo = new ComboBox { Margin = new Thickness(0, 3, 0, 6) };
            for (int i = 0; i < AiSortService.Presets.Length; i++)
            {
                _aiPresetCombo.Items.Add(new ComboBoxItem { Content = AiSortService.Presets[i].DisplayName, Tag = AiSortService.Presets[i].Key });
            }
            _aiPresetCombo.SelectionChanged += delegate
            {
                if (_suppressSettingEvents) return;
                var sel = _aiPresetCombo.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null)
                {
                    AiPreset preset = AiSortService.FindPreset(sel.Tag.ToString());
                    _controller.Config.AiProviderPreset = preset.Key;
                    if (!string.IsNullOrEmpty(preset.BaseUrl)) _aiBaseUrlBox.Text = preset.BaseUrl;
                    if (!string.IsNullOrEmpty(preset.DefaultModel)) _aiModelBox.Text = preset.DefaultModel;
                    SaveAiInputsToConfig();
                }
            };
            AddSettingRow(aiGrid, "服务商预设：", _aiPresetCombo);

            _aiBaseUrlBox = new TextBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 3, 0, 6) };
            _aiBaseUrlBox.LostFocus += delegate { if (!_suppressSettingEvents) SaveAiInputsToConfig(); };
            AddSettingRow(aiGrid, "API Base URL：", _aiBaseUrlBox);

            var keyRow = new Grid { Margin = new Thickness(0, 3, 0, 6) };
            keyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            keyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _aiKeyPasswordBox = new PasswordBox { Padding = new Thickness(8, 5, 8, 5) };
            _aiKeyPlainBox = new TextBox { Padding = new Thickness(8, 5, 8, 5), Visibility = Visibility.Collapsed };
            _aiKeyPasswordBox.LostFocus += delegate { if (!_suppressSettingEvents) SaveAiInputsToConfig(); };
            _aiKeyPlainBox.LostFocus += delegate { if (!_suppressSettingEvents) SaveAiInputsToConfig(); };
            Grid.SetColumn(_aiKeyPasswordBox, 0);
            Grid.SetColumn(_aiKeyPlainBox, 0);
            keyRow.Children.Add(_aiKeyPasswordBox);
            keyRow.Children.Add(_aiKeyPlainBox);

            var toggleKeyBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("显示",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 11.5, new Thickness(10, 4, 10, 4), 7));
            toggleKeyBtn.Margin = new Thickness(6, 0, 0, 0);
            toggleKeyBtn.Click += delegate
            {
                _showPlainKey = !_showPlainKey;
                if (_showPlainKey)
                {
                    _aiKeyPlainBox.Text = _aiKeyPasswordBox.Password;
                    _aiKeyPasswordBox.Visibility = Visibility.Collapsed;
                    _aiKeyPlainBox.Visibility = Visibility.Visible;
                    toggleKeyBtn.Content = "隐藏";
                }
                else
                {
                    _aiKeyPasswordBox.Password = _aiKeyPlainBox.Text;
                    _aiKeyPlainBox.Visibility = Visibility.Collapsed;
                    _aiKeyPasswordBox.Visibility = Visibility.Visible;
                    toggleKeyBtn.Content = "显示";
                }
            };
            Grid.SetColumn(toggleKeyBtn, 1);
            keyRow.Children.Add(toggleKeyBtn);
            AddSettingRow(aiGrid, "API Key：", keyRow);

            _aiModelBox = new TextBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 3, 0, 6) };
            _aiModelBox.LostFocus += delegate { if (!_suppressSettingEvents) SaveAiInputsToConfig(); };
            AddSettingRow(aiGrid, "模型名称：", _aiModelBox);

            _aiCustomPromptBox = new TextBox
            {
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 3, 0, 8),
                ToolTip = "可选：例如「考试、论文、面试最优先，日常琐事排在后面」"
            };
            _aiCustomPromptBox.LostFocus += delegate { if (!_suppressSettingEvents) SaveAiInputsToConfig(); };
            AddSettingRow(aiGrid, "个人排序偏好：", _aiCustomPromptBox);

            var wxOutRow = new Grid { Margin = new Thickness(0, 3, 0, 8) };
            wxOutRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            wxOutRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _wxExportOutBox = new TextBox
            {
                Padding = new Thickness(8, 5, 8, 5),
                ToolTip = "可选：聊天记录导出默认根目录（支持 .md / .jsonl / .txt）"
            };
            _wxExportOutBox.LostFocus += delegate { if (!_suppressSettingEvents) SaveAiInputsToConfig(); };
            Grid.SetColumn(_wxExportOutBox, 0);
            wxOutRow.Children.Add(_wxExportOutBox);
            var browseWxOutBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("浏览…",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 11.5, new Thickness(10, 4, 10, 4), 7));
            browseWxOutBtn.Margin = new Thickness(6, 0, 0, 0);
            browseWxOutBtn.Click += delegate
            {
                using (var fbd = new System.Windows.Forms.FolderBrowserDialog { Description = "选择聊天记录默认导出目录" })
                {
                    if (!string.IsNullOrWhiteSpace(_wxExportOutBox.Text) && Directory.Exists(_wxExportOutBox.Text.Trim()))
                    {
                        fbd.SelectedPath = _wxExportOutBox.Text.Trim();
                    }
                    if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        _wxExportOutBox.Text = fbd.SelectedPath;
                        SaveAiInputsToConfig();
                    }
                }
            };
            Grid.SetColumn(browseWxOutBtn, 1);
            wxOutRow.Children.Add(browseWxOutBtn);
            AddSettingRow(aiGrid, "导出默认目录：", wxOutRow);

            aiBodyStack.Children.Add(aiGrid);

            var aiBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            var testBtn = RegisterSecondaryBtn(GlassControlStyles.CreateGlassButton("测试连接",
                Brushes.Transparent, Brushes.Black, Brushes.Gray, 12, new Thickness(12, 5, 12, 5), 8));
            testBtn.Margin = new Thickness(0, 0, 8, 0);
            testBtn.Click += OnTestAiConnectionClicked;

            var saveAiBtn = RegisterPrimaryBtn(GlassControlStyles.CreateGlassButton("保存 AI 配置",
                Brushes.Gray, Brushes.White, null, 12, new Thickness(14, 5, 14, 5), 8));
            saveAiBtn.Click += delegate
            {
                SaveAiInputsToConfig();
                _aiTestResultText.Text = "已保存到本地配置文件。";
                _aiTestResultText.Foreground = ThemeService.BrushFromHex("#059669");
                _aiTestResultText.Visibility = Visibility.Visible;
            };
            aiBtnRow.Children.Add(testBtn);
            aiBtnRow.Children.Add(saveAiBtn);
            aiBodyStack.Children.Add(aiBtnRow);

            _aiTestResultText = new TextBlock
            {
                FontFamily = ThemeService.AppFontFamily,
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            aiBodyStack.Children.Add(_aiTestResultText);
            stack.Children.Add(aiCard);

            _aiView.Content = stack;
        }

        private void RefreshAiActionCardsTheme(ThemePalette pal)
        {
            string[] actIcons = new string[] { "image", "sparkles", "package" };
            for (int i = 0; i < 3; i++)
            {
                if (_aiActionCards[i] == null) continue;
                _aiActionCards[i].Background = pal.SurfaceBg;
                _aiActionCards[i].BorderBrush = pal.Border;
                if (_aiActionIconBoxes[i] != null)
                {
                    _aiActionIconBoxes[i].Background = pal.HoverBg;
                    _aiActionIconBoxes[i].Child = Icons.Make(actIcons[i], 17, pal.AccentBg);
                }
                if (_aiActionTitles[i] != null) _aiActionTitles[i].Foreground = pal.TextPrimary;
                if (_aiActionDescs[i] != null) _aiActionDescs[i].Foreground = pal.TextSecondary;
            }
            if (_aiViewUndoBtn != null)
            {
                _aiViewUndoBtn.Visibility = _controller.CanUndoAiSort ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private async void OnTestAiConnectionClicked(object sender, RoutedEventArgs e)
        {
            SaveAiInputsToConfig();
            ThemePalette pal = ThemeService.GetPalette(_controller.Config.PanelTheme, 1.0);
            _aiTestResultText.Text = "正在测试连接…";
            _aiTestResultText.Foreground = pal.TextSecondary;
            _aiTestResultText.Visibility = Visibility.Visible;

            AiConnectionTestOutcome res = await AiSortService.TestConnectionAsync(_controller.Config);
            _aiTestResultText.Text = res.Message;
            _aiTestResultText.Foreground = ThemeService.BrushFromHex(res.Success ? "#059669" : "#DC2626");
        }

        private void SaveAiInputsToConfig()
        {
            AppConfig cfg = _controller.Config;
            if (_aiBaseUrlBox != null) cfg.AiBaseUrl = (_aiBaseUrlBox.Text ?? "").Trim();
            if (_aiKeyPasswordBox != null && _aiKeyPlainBox != null)
            {
                cfg.AiApiKey = _showPlainKey ? (_aiKeyPlainBox.Text ?? "").Trim() : (_aiKeyPasswordBox.Password ?? "").Trim();
            }
            if (_aiModelBox != null) cfg.AiModel = (_aiModelBox.Text ?? "").Trim();
            if (_aiCustomPromptBox != null) cfg.AiCustomInstruction = (_aiCustomPromptBox.Text ?? "").Trim();
            if (_wxExportOutBox != null) cfg.WeChatExportOutputDir = (_wxExportOutBox.Text ?? "").Trim();
            _controller.ScheduleConfigSave();
        }
    }
}
