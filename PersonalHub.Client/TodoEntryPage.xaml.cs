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
    [QueryProperty(nameof(Id), "id")]
    public partial class TodoEntryPage : ContentPage
    {
        private static readonly Color ChipBg = Color.FromArgb("#F1EFE8");
        private static readonly Color ChipText = Color.FromArgb("#2C2C2A");
        private static readonly Color ChipActiveBg = Color.FromArgb("#185FA5");

        private readonly LocalRecordStore<LocalIdea> _ideas;
        private readonly RecordSyncService<LocalIdea> _ideaSync;
        private readonly TodoService _todos;
        private readonly TodoReminderService _reminder;

        /// <summary>日历页点 + 时带过来的锚点日期（一次性待办落在那天）。</summary>
        public string Day { get; set; } = string.Empty;

        /// <summary>R44：带 ?id= 进来 = 编辑已有想法（象限卡片 →「详细」）。空 = 新建。</summary>
        public string Id { get; set; } = string.Empty;

        private bool _editing;
        private LocalIdea? _editingIdea;
        private bool _loadedEdit;

        private int _repeatMode;       // 0 无 / 1 自定义
        private bool _attrsOpen;
        private string _pickedCategory = string.Empty;   // 奖励库点选时带的类别，保存时用它入库

        public TodoEntryPage(
            LocalRecordStore<LocalIdea> ideas,
            RecordSyncService<LocalIdea> ideaSync,
            TodoService todos,
            TodoReminderService reminder)
        {
            InitializeComponent();
            _ideas = ideas;
            _ideaSync = ideaSync;
            _todos = todos;
            _reminder = reminder;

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
        // R44：编辑模式（?id=）——把已有想法 + 规则回填进表单
        // ============================================================

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await RefreshReminderLabelAsync(); // 从提醒页返回时刷新按钮文字
            if (_loadedEdit || string.IsNullOrEmpty(Id)) return;
            _loadedEdit = true;

            try
            {
                var idea = await _ideas.FindAsync(Id);
                if (idea is null || idea.Deleted)
                {
                    StatusLabel.Text = "这条想法已不在了。";
                    return;
                }

                _editing = true;
                _editingIdea = idea;
                Title = "待办设置";
                SaveBtn.Text = "保存修改";
                TextEditor.Text = idea.Text ?? string.Empty;

                var rule = await _todos.GetRuleAsync(idea.Id);
                if (rule is null)
                {
                    // 想法库来的（没有规则行）：打开就是给它配待办属性，默认一次性、锚点今天
                    rule = TodoService.DefaultRule(idea.Id, idea.CreatedAt);
                }

                _repeatMode = rule.RepeatMode;
                ApplyRepeatUi();

                if (rule.TargetDays > 0) TargetEntry.Text = rule.TargetDays.ToString();
                if (!string.IsNullOrEmpty(rule.Reward)) RewardEntry.Text = rule.Reward;

                if (!string.IsNullOrEmpty(rule.DayTime) &&
                    TimeSpan.TryParse(rule.DayTime, out var time))
                    TimeField.Time = time;

                if (rule.Deadline > 0)
                {
                    var d = TodoDays.Parse(TodoDays.ToKey(rule.Deadline));
                    DeadlinePicker.Date = new DateTime(d.Year, d.Month, d.Day);
                }

                // 已经有属性的（重复 / 有截止日 / 有奖励 / 有时间）默认展开属性区，省一次点击
                if (rule.RepeatMode == 1 || rule.Deadline > 0 || !string.IsNullOrEmpty(rule.Reward)
                    || !string.IsNullOrEmpty(rule.DayTime))
                {
                    _attrsOpen = true;
                    AttrsBox.IsVisible = true;
                    AttrChevron.Text = "▾";
                }
                UpdateAttrSummary();
            }
            catch (Exception ex)
            {
                StatusLabel.Text = "读取失败：" + ex.Message;
            }
        }

        // ============================================================
        // 提醒（R46）
        // ============================================================

        private async void OnReminderClicked(object? sender, EventArgs e)
        {
            // 新建态 Id 为空：先自动保存当前表单，拿到 ideaId 再进提醒页（不让用户先保存再回来）
            string? targetId = Id;
            if (string.IsNullOrEmpty(targetId))
            {
                targetId = await SaveCoreAsync();
                if (targetId is null) return; // 内容没填，StatusLabel 已提示
                Id = targetId;               // 记住：从提醒页返回后 OnAppearing 能刷新按钮文字
                _editing = true;
                _editingIdea = await _ideas.FindAsync(targetId);
            }
            await Shell.Current.GoToAsync($"{RecordCatalog.ReminderRoute}?id={Uri.EscapeDataString(targetId)}");
        }

        private async Task RefreshReminderLabelAsync()
        {
            if (string.IsNullOrEmpty(Id)) return;
            var rule = await _todos.GetRuleAsync(Id);
            int n = TodoReminderService.ParseMinutes(rule?.ReminderMinutes).Count;
            ReminderBtn.Text = n > 0 ? $"⏰ 已设 {n} 个提醒 ›" : "⏰ 到点提醒 ›";
        }

        // ============================================================
        // 保存
        // ============================================================

        private async void OnSave(object? sender, EventArgs e)
        {
            string? savedId = await SaveCoreAsync();
            if (savedId is null) return; // 校验没过，StatusLabel 已写好原因

            TextEditor.Text = string.Empty;
            StatusLabel.Text = _repeatMode == 1
                ? "已加入：去日历点「打卡」攒进度。"
                : "已加入待办，去日历或四象限就能看到。";

            _pickedCategory = string.Empty;
            RewardEntry.Text = string.Empty;
            RewardHint.Text = "奖励库 · 点一个填进待办";
            RewardChosen.Text = string.Empty;
            RewardChosen.IsVisible = false;

            _ = _ideaSync.SyncAsync();

            // 编辑保存完直接回上一页（象限/日历会自己重读）
            if (_editing && Shell.Current.Navigation.NavigationStack.Count > 1)
                await Shell.Current.GoToAsync("..");
        }

        /// <summary>
        /// 把当前表单存成待办 + 规则，返回 ideaId；校验失败返回 null（StatusLabel 写明原因）。
        /// 抽出来给「保存」和「点提醒」共用：点提醒时先自动保存，避免新建态 Id 为空被拦。
        /// </summary>
        private async Task<string?> SaveCoreAsync()
        {
            string text = (TextEditor.Text ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                StatusLabel.Text = "先写点什么。一句话就够。";
                return null;
            }

            int target = ParsePositive(TargetEntry.Text, 5);

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            bool editing = _editing && _editingIdea is not null;
            string ideaId = editing ? _editingIdea!.Id : Guid.NewGuid().ToString("N");

            // 一次性待办落在日历选中的那天（没带过来就是今天）
            string dayKey = string.IsNullOrEmpty(Day) ? TodoDays.Today() : Day;

            // R44 编辑：保留原规则（轮次 / 起始日 / 已领奖轮次 / 收口状态），只改用户能改的字段。
            // 没有规则行（想法库来的计划行动）→ 这次保存才第一次给它建规则行，此后它就是真待办。
            LocalTodoRule? existingRule = editing ? await _todos.GetRuleAsync(ideaId) : null;
            string startKey = existingRule is { RoundStart.Length: > 0 } ? existingRule.RoundStart : dayKey;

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
                    window = TodoDays.Diff(startKey, deadlineKey) + 1;
                    if (window < 1)
                    {
                        StatusLabel.Text = "截止日期早于开始日，请换一个日期。";
                        return null;
                    }
                    if (window < target)
                    {
                        StatusLabel.Text = $"从 {startKey} 到 {deadlineKey} 只有 {window} 天，打不满 {target} 次卡 —— 把截止日期往后挪，或把目标次数调小。";
                        return null;
                    }
                }
            }

            if (editing)
            {
                // 只改正文；Urgent/Important/GoalId 等象限真值不动 —— 那是用户自己摆的位置
                var idea = _editingIdea!;
                idea.Text = text;
                idea.UpdatedAt = now;
                idea.TouchedAt = now;
                idea.Synced = false;
                await _ideas.UpdateAsync(idea);
            }
            else
            {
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
            }

            var rule = existingRule ?? new LocalTodoRule
            {
                Id = ideaId,
                IdeaId = ideaId,
                Round = 1,
                RoundStart = startKey,
                CreatedAt = now,
            };
            rule.RepeatMode = _repeatMode;
            rule.TargetDays = _repeatMode == 1 ? target : 0;
            rule.WindowDays = _repeatMode == 1 ? window : 0;
            rule.Reward = _repeatMode == 1 ? (RewardEntry.Text ?? string.Empty).Trim() : string.Empty;
            rule.DayTime = TimeField.Time == TimeSpan.Zero ? string.Empty
                : $"{TimeField.Time.Hours:00}:{TimeField.Time.Minutes:00}";
            // ReminderMinutes 由「提醒设置」页写入，这里不碰（编辑时保留用户已选的提醒时刻）
            // IsGoalStep 保留原值（新建默认 false：目标小项不在本页建，它来自目标系统）
            // 一次性：今天=未设（靠 RoundStart 锚点）；重复：没填截止日期=0（窗口从 RoundStart + WindowDays 推）
            rule.Deadline = _repeatMode == 0
                ? (deadlineDate == DateTime.Today ? 0 : new DateTimeOffset(deadlineDate).ToUnixTimeMilliseconds())
                : (hasDeadline ? new DateTimeOffset(deadlineDate).ToUnixTimeMilliseconds() : 0);
            // 编辑时若从重复改成一次性（或反过来），收口状态清零，让新形态能正常铺卡
            if (editing && existingRule is not null) rule.Retired = false;
            await _todos.SaveRuleAsync(rule);
            await _reminder.RescheduleAsync(ideaId); // R46：按新规则重排提醒

            // 就地学：手打或从库选的奖励都收进库，下次一点就有。纯本地，不进同步。
            string rewardText = (RewardEntry.Text ?? string.Empty).Trim();
            if (_repeatMode == 1 && rewardText.Length > 0)
                RewardLibrary.Learn(rewardText, _pickedCategory);

            _ = _ideaSync.SyncAsync();

            return ideaId;
        }

        private static int ParsePositive(string? s, int fallback)
            => int.TryParse(s, out var n) && n > 0 ? n : fallback;
    }
}
