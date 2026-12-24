using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>
    /// 时间线设置子页（R27）：滑块 + 右侧输入框调数值，Wi-Fi 场景标记列表。
    /// 每一项改完立即写 Preferences，切片引擎下次读时用新值 —— 不用保存、不用重启。
    /// 界面骨架在 TimelineSettingsPage.xaml，这里只留取值/写回和动态 Wi-Fi 列表逻辑。
    /// </summary>
    public sealed partial class TimelineSettingsPage : ContentPage
    {
        private readonly LocalRecordStore<LocalPendingSegment>? _segments;
        private readonly PieceSettings? _pieces;

        public TimelineSettingsPage(
            LocalRecordStore<LocalPendingSegment>? segments,
            PieceSettings? pieces)
        {
            InitializeComponent();
            _segments = segments;
            _pieces = pieces;

            // 四组滑块：初始值和"改完即写 Preferences"的逻辑都接到统一方法上
            WireSliderRow(SleepSlider, SleepEntry,
                TimelineSettings.DefaultSleepMinutes, 5, 120, 5,
                () => TimelineSettings.SleepMinutes,
                v => TimelineSettings.SetSleepMinutes(v));

            WireSliderRow(MinSegSlider, MinSegEntry,
                TimelineSettings.DefaultMinSegmentMinutes, 1, 30, 1,
                () => TimelineSettings.MinSegmentMinutes,
                v => TimelineSettings.SetMinSegmentMinutes((int)v));

            WireSliderRow(MergeGapSlider, MergeGapEntry,
                TimelineSettings.DefaultMergeGapMinutes, 0, 60, 5,
                () => TimelineSettings.MergeGapMinutes,
                v => TimelineSettings.SetMergeGapMinutes((int)v));

            WireSliderRow(MovedSlider, MovedEntry,
                TimelineSettings.DefaultMovedMeters, 20, 500, 20,
                () => TimelineSettings.MovedMeters,
                v => TimelineSettings.SetMovedMeters((float)v));

            UseNewRulesSwitch.IsToggled = TimelineSettings.UseNewRules;
            UseNewRulesSwitch.Toggled += (_, e) => TimelineSettings.SetUseNewRules(e.Value);

            // 只有传入了 PieceSettings 才显示"恢复片名"按钮
            ResetNamesButton.IsVisible = _pieces is not null;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await LoadWifiAsync();
        }

        private async void OnResetNamesClicked(object? sender, EventArgs e)
        {
            if (_pieces is null) return;
            _pieces.ResetAllNames();
            await DisplayAlert("已恢复", "所有片的显示名已恢复为默认。", "好");
        }

        /// <summary>滑块 + 右侧数字输入，改完立即写 Preferences。</summary>
        private static void WireSliderRow(
            Slider slider, Entry entry, double fallback, double min, double max, double step,
            Func<double> get, Action<double> set)
        {
            slider.Value = get();
            entry.Text = get().ToString("0.#");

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
        }

        private async Task LoadWifiAsync()
        {
            WifiList.Children.Clear();

            var ssids = _segments is null
                ? new List<string>()
                : await TimelineSettings.KnownSsidsAsync(_segments).ConfigureAwait(false);

            // 已标记的排前面（哪怕历史段里暂时没有），没标记的 SSID 跟在后面
            var tagged = TimelineSettings.AllTags().Keys.ToList();
            var ordered = tagged.Concat(ssids.Where(s => !tagged.Contains(s, StringComparer.Ordinal))).Distinct().ToList();

            if (ordered.Count == 0)
            {
                WifiList.Children.Add(new Label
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
                WifiList.Children.Add(new Grid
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
