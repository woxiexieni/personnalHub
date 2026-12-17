using System.Globalization;
using PersonalHub.Client.Controls;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// R32 新增待办。选「能干的计划」这件事已经被日历页的 + 号隐含了 ——
    /// 这里不做类型选择，存下来就是 Kind=3 / PlanKind=0，直接进四象限 + 日历。
    ///
    /// 属性分两块：标签式的「类别 / 重复」+ 折叠区里的细节。重复默认「无」，
    /// 选「自定义」才露出目标次数/窗口/奖励 —— 一次性待办眼前不该被这些字段淹没。
    /// </summary>
    [QueryProperty(nameof(Day), "day")]
    public partial class TodoEntryPage : ContentPage
    {
        private static readonly Color ChipBg = Color.FromArgb("#F1EFE8");
        private static readonly Color ChipText = Color.FromArgb("#2C2C2A");
        private static readonly Color ChipActiveBg = Color.FromArgb("#185FA5");

        private readonly LocalRecordStore<LocalIdea> _ideas;
        private readonly RecordSyncService<LocalIdea> _ideaSync;
        private readonly TodoService _todos;

        /// <summary>日历页点 + 时带过来的锚点日期（一次性待办落在那天）。</summary>
        public string Day { get; set; } = string.Empty;

        private int _repeatMode;       // 0 无 / 1 自定义
        private bool _attrsOpen;
        private string _pickedCategory = string.Empty;   // 奖励库点选时带的类别，保存时用它入库

        public TodoEntryPage(
            LocalRecordStore<LocalIdea> ideas,
            RecordSyncService<LocalIdea> ideaSync,
            TodoService todos)
        {
            InitializeComponent();
            _ideas = ideas;
            _ideaSync = ideaSync;
            _todos = todos;

            BuildRepeatChips();
            ApplyRepeatUi();

            // TimePicker 没有 TimeSelected 事件（XAML 挂了报 XFC0009）—— 监听 Time 属性变化
            TimeField.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TimePicker.Time)) UpdateAttrSummary();
            };
        }

        // ============================================================
        // chips
        // ============================================================

        private void BuildRepeatChips()
        {
            RepeatRow.Children.Clear();
            AddChip(RepeatRow, "不重复", 0, OnRepeatClicked, 0);
            AddChip(RepeatRow, "自定义（打卡）", 1, OnRepeatClicked, 1);
        }

        private Button MakeChip(string text, object param)
        {
            return new Button
            {
                Text = text,
                FontSize = 12,
                HeightRequest = 36,
                Padding = new Thickness(10, 0),
                CornerRadius = 18,
                Margin = new Thickness(0),
                CommandParameter = param,
                BorderWidth = 0,
            };
        }

        private void AddChip(Grid row, string text, int value, EventHandler handler, int col)
        {
            var chip = MakeChip(text, value);
            StyleRepeatChip(chip, value);
            chip.Clicked += handler;
            Grid.SetColumn(chip, col);
            row.Children.Add(chip);
        }

        private void StyleRepeatChip(Button chip, int mode)
        {
            bool active = mode == _repeatMode;
            chip.BackgroundColor = active ? ChipActiveBg : ChipBg;
            chip.TextColor = active ? Colors.White : ChipText;
        }

        private void OnRepeatClicked(object? sender, EventArgs e)
        {
            if (sender is not Button b || b.CommandParameter is not int mode) return;
            _repeatMode = mode;
            ApplyRepeatUi();
            UpdateAttrSummary();
        }

        private void ApplyRepeatUi()
        {
            foreach (var chip in RepeatRow.Children.OfType<Button>())
            {
                bool active = chip.CommandParameter is int v && v == _repeatMode;
                chip.BackgroundColor = active ? ChipActiveBg : ChipBg;
                chip.TextColor = active ? Colors.White : ChipText;
            }

            bool custom = _repeatMode == 1;
            CustomRepeatBox.IsVisible = custom;
            RewardBox.IsVisible = custom;
        }

        private void OnToggleAttrs(object? sender, EventArgs e)
        {
            _attrsOpen = !_attrsOpen;
            AttrsBox.IsVisible = _attrsOpen;
            AttrChevron.Text = _attrsOpen ? "▾" : "▸";
        }

        /// <summary>
        /// 奖励库入口：点一个直接回填到奖励框，并展开属性区让用户看得见。
        /// 奖励只对自定义重复有意义，所以顺手把「自定义（打卡）」也选上 ——
        /// 否则用户选完奖励却看不到它生效，会以为没点上。
        /// </summary>
        private async void OnOpenRewardLibrary(object? sender, EventArgs e)
        {
            RewardItem? picked;
            try { picked = await RewardLibraryPage.ShowAsync(); }
            catch { return; }
            if (picked is null) return;

            RewardEntry.Text = picked.Name;
            _pickedCategory = picked.Category;
            _repeatMode = 1;
            ApplyRepeatUi();
            _attrsOpen = true;
            AttrsBox.IsVisible = true;
            AttrChevron.Text = "▾";
            UpdateAttrSummary();

            RewardHint.Text = "已选奖励 · 点这里换一个";
            RewardChosen.Text = $"{picked.Glyph} {picked.Name}";
            RewardChosen.IsVisible = true;
        }

        private void UpdateAttrSummary()
        {
            var parts = new List<string>();
            parts.Add(_repeatMode == 1 ? "打卡" : "一次性");
            if (_repeatMode == 1 && TimeField.Time != TimeSpan.Zero)
                parts.Add($"🕑{TimeField.Time.Hours:00}:{TimeField.Time.Minutes:00}");
            AttrSummary.Text = string.Join(" · ", parts);
        }

        // ============================================================
        // 保存
        // ============================================================

        private async void OnSave(object? sender, EventArgs e)
        {
            string text = (TextEditor.Text ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                StatusLabel.Text = "先写点什么。一句话就够。";
                return;
            }

            int target = ParsePositive(TargetEntry.Text, 5);

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string ideaId = Guid.NewGuid().ToString("N");

            // 一次性待办落在日历选中的那天（没带过来就是今天）
            string dayKey = string.IsNullOrEmpty(Day) ? TodoDays.Today() : Day;

            // 重复待办的「在几天内」不再手填：直接由截止日期推算（开始日 → 截止日，含首尾两天）。
            // 截止日期还是今天（DatePicker 默认值 = 没改）→ 视为没设，窗口退回 max(目标, 7) 天，保证攒得满。
            DateTime deadlineDate = DeadlinePicker.Date.Date;
            bool hasDeadline = deadlineDate > DateTime.Today;
            int window = 0;
            if (_repeatMode == 1)
            {
                if (!hasDeadline)
                {
                    window = Math.Max(target, 7);
                }
                else
                {
                    string deadlineKey = deadlineDate.ToString(TodoDays.Fmt, CultureInfo.InvariantCulture);
                    window = TodoDays.Diff(dayKey, deadlineKey) + 1;
                    if (window < 1)
                    {
                        StatusLabel.Text = "截止日期早于开始日，请换一个日期。";
                        return;
                    }
                    if (window < target)
                    {
                        StatusLabel.Text = $"从 {dayKey} 到 {deadlineKey} 只有 {window} 天，打不满 {target} 次卡 —— 把截止日期往后挪，或把目标次数调小。";
                        return;
                    }
                }
            }

            var idea = new LocalIdea
            {
                Id = ideaId,
                Text = text,
                Kind = 3,             // 计划行动
                PlanKind = 0,         // 能干的 → 进四象限 + 日历
                GoalId = string.Empty,
                Done = false,
                CreatedAt = now,
                UpdatedAt = now,
                Urgent = _repeatMode == 1,   // 用户拍板：重复的进Ⅲ象限（紧急不重要）
                Important = _repeatMode == 0, // 其他新待办先落Ⅱ（重要不紧急）
                TouchedAt = now,
                Deleted = false,
                Synced = false,
                SyncedAt = 0,
            };
            await _ideas.InsertAsync(idea);

            var rule = new LocalTodoRule
            {
                Id = ideaId,
                IdeaId = ideaId,
                RepeatMode = _repeatMode,
                TargetDays = _repeatMode == 1 ? target : 0,
                WindowDays = _repeatMode == 1 ? window : 0,
                Reward = _repeatMode == 1 ? (RewardEntry.Text ?? string.Empty).Trim() : string.Empty,
                DayTime = TimeField.Time == TimeSpan.Zero ? string.Empty
                    : $"{TimeField.Time.Hours:00}:{TimeField.Time.Minutes:00}",
                ReminderOn = false,   // UI 保留，本版不实现
                IsGoalStep = false,   // 目标小项不在本页建（它来自目标系统），录入的都是普通待办
                // 一次性：今天=未设（靠 RoundStart 锚点）；重复：没填截止日期=0（窗口从 RoundStart + WindowDays 推）
                Deadline = _repeatMode == 0
                    ? (deadlineDate == DateTime.Today ? 0 : new DateTimeOffset(deadlineDate).ToUnixTimeMilliseconds())
                    : (hasDeadline ? new DateTimeOffset(deadlineDate).ToUnixTimeMilliseconds() : 0),
                Round = 1,
                RoundStart = dayKey,
                Retired = false,
                CreatedAt = now,
                UpdatedAt = now,
            };
            await _todos.SaveRuleAsync(rule);

            // 就地学：手打或从库选的奖励都收进库，下次一点就有。纯本地，不进同步。
            string rewardText = (RewardEntry.Text ?? string.Empty).Trim();
            if (_repeatMode == 1 && rewardText.Length > 0)
                RewardLibrary.Learn(rewardText, _pickedCategory);

            TextEditor.Text = string.Empty;
            StatusLabel.Text = _repeatMode == 1
                ? $"已加入：{target} 次 / {window} 天内打卡。去日历点「打卡」攒进度。"
                : "已加入待办，去日历或四象限就能看到。";

            _pickedCategory = string.Empty;
            RewardEntry.Text = string.Empty;
            RewardHint.Text = "奖励库 · 点一个填进待办";
            RewardChosen.Text = string.Empty;
            RewardChosen.IsVisible = false;

            _ = _ideaSync.SyncAsync();
        }

        private static int ParsePositive(string? s, int fallback)
            => int.TryParse(s, out var n) && n > 0 ? n : fallback;
    }
}
