using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>
    /// 时间线设置子页（R27）：滑块 + 右侧输入框调数值，Wi-Fi 场景标记列表。
    /// 每一项改完立即写 Preferences，切片引擎下次读时用新值 —— 不用保存、不用重启。
    /// </summary>
    public sealed class TimelineSettingsPage : ContentPage
    {
        private readonly LocalRecordStore<LocalPendingSegment>? _segments;
        private readonly PieceSettings? _pieces;
        private VerticalStackLayout _wifiList = new();

        public TimelineSettingsPage(
            LocalRecordStore<LocalPendingSegment>? segments,
            PieceSettings? pieces)
        {
            _segments = segments;
            _pieces = pieces;
            Title = "时间线设置";
            BackgroundColor = Color.FromArgb("#FAFAF8");
            Content = new ScrollView { Content = BuildContent() };
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await LoadWifiAsync();
        }

        private View BuildContent()
        {
            var stack = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(18, 16) };

            stack.Children.Add(new Label
            {
                Text = "Wi-Fi 场景标记",
                FontSize = 14,
                FontAttributes = FontAttributes.Bold,
            });
            stack.Children.Add(new Label
            {
                Text = "给常连的 Wi-Fi 标上场景。时间片会用它判断家 / 公司 / 运动 —— 这是大块时间划分的主要依据。",
                FontSize = 11,
                TextColor = Color.FromArgb("#8A8A8E"),
            });
            _wifiList = new VerticalStackLayout { Spacing = 6 };
            stack.Children.Add(_wifiList);

            stack.Children.Add(new BoxView { HeightRequest = 1, Color = Color.FromArgb("#E3E0D8") });

            stack.Children.Add(new Label
            {
                Text = "时间阈值（分钟）",
                FontSize = 14,
                FontAttributes = FontAttributes.Bold,
            });

            stack.Children.Add(BuildSliderRow(
                "睡觉判定时长",
                TimelineSettings.DefaultSleepMinutes, 5, 120, 5,
                () => TimelineSettings.SleepMinutes,
                v => TimelineSettings.SetSleepMinutes(v),
                "熄屏 + 家 Wi-Fi + 静止，持续这么久算睡觉"));

            stack.Children.Add(BuildSliderRow(
                "短段丢弃",
                TimelineSettings.DefaultMinSegmentMinutes, 1, 30, 1,
                () => TimelineSettings.MinSegmentMinutes,
                v => TimelineSettings.SetMinSegmentMinutes((int)v),
                "不足这个时长的段不生成"));

            stack.Children.Add(BuildSliderRow(
                "相邻合并窗口",
                TimelineSettings.DefaultMergeGapMinutes, 0, 60, 5,
                () => TimelineSettings.MergeGapMinutes,
                v => TimelineSettings.SetMergeGapMinutes((int)v),
                "同标签、间隔小于这个值就合并成一段"));

            stack.Children.Add(new BoxView { HeightRequest = 1, Color = Color.FromArgb("#E3E0D8") });

            stack.Children.Add(new Label
            {
                Text = "通勤判定",
                FontSize = 14,
                FontAttributes = FontAttributes.Bold,
            });
            stack.Children.Add(BuildSliderRow(
                "移动判定距离（米）",
                TimelineSettings.DefaultMovedMeters, 20, 500, 20,
                () => TimelineSettings.MovedMeters,
                v => TimelineSettings.SetMovedMeters((float)v),
                "断 Wi-Fi 后移动超过这个距离，加上连上已知 Wi-Fi = 通勤"));

            stack.Children.Add(new BoxView { HeightRequest = 1, Color = Color.FromArgb("#E3E0D8") });

            var oldRule = new Switch { IsToggled = TimelineSettings.UseNewRules };
            oldRule.Toggled += (_, e) => TimelineSettings.SetUseNewRules(e.Value);
            stack.Children.Add(new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                Children =
                {
                    new VerticalStackLayout
                    {
                        Spacing = 2,
                        Children =
                        {
                            new Label { Text = "用新划分规则", FontSize = 13 },
                            new Label
                            {
                                Text = "关掉 = 退回旧的亮灭屏切段 + app 映射",
                                FontSize = 11,
                                TextColor = Color.FromArgb("#8A8A8E"),
                            },
                        },
                    },
                    oldRule,
                },
            });

            // 用户把片名改成"短视频"之类导致看不懂时，一键恢复
            if (_pieces is not null)
            {
                var resetNames = new Button
                {
                    Text = "恢复片名为默认",
                    FontSize = 12,
                    HeightRequest = 34,
                    Padding = new Thickness(12, 0),
                    HorizontalOptions = LayoutOptions.Start,
                    BackgroundColor = Color.FromArgb("#F1EFE8"),
                    TextColor = Color.FromArgb("#5F5E5A"),
                };
                resetNames.Clicked += async (_, _) =>
                {
                    _pieces.ResetAllNames();
                    await DisplayAlert("已恢复", "所有片的显示名已恢复为默认。", "好");
                };
                stack.Children.Add(resetNames);
            }

            return stack;
        }

        /// <summary>滑块 + 右侧数字输入，改完立即写 Preferences。</summary>
        private View BuildSliderRow(
            string label, double fallback, double min, double max, double step,
            Func<double> get, Action<double> set, string hint)
        {
            var entry = new Entry
            {
                Text = get().ToString("0.#"),
                Keyboard = Keyboard.Numeric,
                WidthRequest = 64,
                HorizontalTextAlignment = TextAlignment.Center,
                FontSize = 12,
            };
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = get(),
            };

            slider.ValueChanged += (_, e) =>
            {
                double v = Math.Round(e.NewValue / step) * step;
                slider.Value = v;
                set(v);
                if (entry.Text != v.ToString("0.#")) entry.Text = v.ToString("0.#");
            };
            entry.Completed += (_, _) =>
            {
                if (!double.TryParse(entry.Text, out double v)) { entry.Text = get().ToString("0.#"); return; }
                v = Math.Max(min, Math.Min(max, v));
                v = Math.Round(v / step) * step;
                slider.Value = v;
                entry.Text = v.ToString("0.#");
                set(v);
            };

            return new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    new Grid
                    {
                        ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                        Children = { new Label { Text = label, FontSize = 13, VerticalOptions = LayoutOptions.Center }, entry },
                    },
                    slider,
                    new Label { Text = hint, FontSize = 11, TextColor = Color.FromArgb("#8A8A8E") },
                },
            };
        }

        private async Task LoadWifiAsync()
        {
            _wifiList.Children.Clear();

            var ssids = _segments is null
                ? new List<string>()
                : await TimelineSettings.KnownSsidsAsync(_segments).ConfigureAwait(false);

            // 已标记的排前面（哪怕历史段里暂时没有），没标记的 SSID 跟在后面
            var tagged = TimelineSettings.AllTags().Keys.ToList();
            var ordered = tagged.Concat(ssids.Where(s => !tagged.Contains(s, StringComparer.Ordinal))).Distinct().ToList();

            if (ordered.Count == 0)
            {
                _wifiList.Children.Add(new Label
                {
                    Text = "还没连过能识别的 Wi-Fi。用几天后这里会自动出现候选。",
                    FontSize = 11,
                    TextColor = Color.FromArgb("#8A8A8E"),
                });
                return;
            }

            foreach (var ssid in ordered)
            {
                var picker = new Picker { Title = "选场景", FontSize = 12, HorizontalOptions = LayoutOptions.Fill };
                var choices = TimelineSettings.TagChoices();
                foreach (var c in choices) picker.Items.Add(c);
                string current = TimelineSettings.TagOf(ssid);
                picker.SelectedItem = string.IsNullOrEmpty(current) ? TimelineSettings.TagNone : current;
                picker.SelectedIndexChanged += (_, _) =>
                {
                    if (picker.SelectedItem is string tag) TimelineSettings.SetTag(ssid, tag);
                };
                _wifiList.Children.Add(new Grid
                {
                    ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                    Padding = new Thickness(10, 6),
                    BackgroundColor = Color.FromArgb("#FFFFFF"),
                    Children =
                    {
                        new Label { Text = ssid, FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation },
                        picker,
                    },
                });
            }
        }
    }
}
