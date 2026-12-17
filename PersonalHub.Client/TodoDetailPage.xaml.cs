using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// R33 待办详情：从日历页点卡片进来（QueryProperty id = 想法 id）。
    /// 只读地把 TodoService 算好的字段摊开给人看，动作收敛在底部一条 —— 
    /// 完成/打卡、改期、接续、放弃都走 TodoService，跟日历页同一套真值。
    /// </summary>
    [QueryProperty(nameof(TodoId), "id")]
    public partial class TodoDetailPage : ContentPage
    {
        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#888780");
        private static readonly Color LinkBlue = Color.FromArgb("#185FA5");
        private static readonly Color GoalRed = Color.FromArgb("#A32D2D");
        private static readonly Color CardBg = Color.FromArgb("#F7F6F1");
        private static readonly Color CardStroke = Color.FromArgb("#EFEDE5");
        private static readonly Color DotGreen = Color.FromArgb("#4A8F3C");

        private readonly TodoService _todos;
        private TodoCard? _card;

        private string _id = string.Empty;
        public string TodoId
        {
            get => _id;
            set
            {
                _id = value ?? string.Empty;
                _ = LoadAsync();
            }
        }

        public TodoDetailPage(TodoService todos)
        {
            InitializeComponent();
            _todos = todos;
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            if (_card is null && !string.IsNullOrEmpty(_id)) _ = LoadAsync();
        }

        private async Task LoadAsync()
        {
            if (string.IsNullOrEmpty(_id)) return;
            try
            {
                _card = await _todos.GetCardAsync(_id);
                if (_card is null)
                {
                    StatusLabel.Text = "这条待办已不在库里。";
                    Body.Children.Clear();
                    return;
                }
                Render(_card);
            }
            catch (Exception ex)
            {
                StatusLabel.Text = "读取失败：" + ex.Message;
            }
        }

        private void Render(TodoCard card)
        {
            Body.Children.Clear();
            ActionBar.Children.Clear();

            // 主卡：正文 + 状态标签
            var headCard = MakeCard(out var headStack);
            headStack.Children.Add(new Label
            {
                Text = card.Text,
                FontSize = 18,
                FontAttributes = FontAttributes.Bold,
                TextColor = Ink,
                LineBreakMode = LineBreakMode.WordWrap,
            });
            var statusChip = new Label
            {
                Text = StatusChipText(card),
                FontSize = 12,
                TextColor = card.OverdueDays > 0 ? GoalRed : (card.Done || card.Achieved ? DotGreen : LinkBlue),
                Margin = new Thickness(0, 6, 0, 0),
            };
            headStack.Children.Add(statusChip);
            Body.Children.Add(headCard);

            // 明细表：一行一项
            var rows = new (string Key, string Value)[]
            {
                ("类型", card.IsRepeat ? "重复打卡" : "一次性待办"),
                ("所在象限", QuadrantName(card)),
            };
            var detailCard = MakeCard(out var detailStack);
            foreach (var (key, value) in rows)
                detailStack.Children.Add(MakeRow(key, value));
            Body.Children.Add(detailCard);

            // 重复规则 / 进度
            if (card.IsRepeat && card.Rule is not null)
            {
                var repeatCard = MakeCard(out var repeatStack);
                repeatStack.Children.Add(MakeRow("目标", $"{card.Rule.TargetDays} 次 / {card.Rule.WindowDays} 天内"));
                repeatStack.Children.Add(MakeRow("本轮进度", $"{card.ProgressDone}/{card.ProgressTarget}"));
                repeatStack.Children.Add(MakeRow("本轮起始", ToDateLabel(card.Rule.RoundStart)));
                if (!string.IsNullOrEmpty(card.DayTime))
                    repeatStack.Children.Add(MakeRow("时间", card.DayTime));
                if (!string.IsNullOrEmpty(card.Reward))
                    repeatStack.Children.Add(MakeRow("奖励", card.Reward + (card.RewardClaimed ? "（已领）" : string.Empty)));
                if (!string.IsNullOrEmpty(card.TodayChecksText))
                    repeatStack.Children.Add(MakeRow("打卡明细", card.TodayChecksText));
                Body.Children.Add(repeatCard);
            }
            else
            {
                var onceCard = MakeCard(out var onceStack);
                if (!string.IsNullOrEmpty(card.DueLabel))
                    onceStack.Children.Add(MakeRow("到期日", card.DueLabel));
                if (card.OverdueDays > 0)
                    onceStack.Children.Add(MakeRow("延期", $"{card.OverdueDays} 天"));
                if (!string.IsNullOrEmpty(card.DayTime))
                    onceStack.Children.Add(MakeRow("时间", card.DayTime));
                onceStack.Children.Add(MakeRow("创建日", ToDateLabel(card.Idea.CreatedAt)));
                Body.Children.Add(onceCard);
            }

            BuildActions(card);
        }

        private void BuildActions(TodoCard card)
        {
            // 主操作：完成 / 打卡（重复待办打卡记今天）
            var primary = new Button
            {
                Text = PrimaryActionText(card),
                FontSize = 14,
                HeightRequest = 44,
                CornerRadius = 22,
                BackgroundColor = card.IsRepeat && card.CheckedOnDay ? DotGreen : LinkBlue,
                TextColor = Colors.White,
            };
            primary.Clicked += async (_, _) => await OnPrimaryAsync(card);
            Grid.SetColumn(primary, 0);
            ActionBar.Children.Add(primary);

            // 次操作：达标→接续 / 逾期→改期 / 普通→作废（随状态变）
            var secondary = new Button
            {
                Text = SecondaryActionText(card),
                FontSize = 14,
                HeightRequest = 44,
                CornerRadius = 22,
                BackgroundColor = Color.FromArgb("#F1EFE8"),
                TextColor = Ink,
            };
            secondary.Clicked += async (_, _) => await OnSecondaryAsync(card);
            Grid.SetColumn(secondary, 1);
            ActionBar.Children.Add(secondary);
        }

        // ============================================================
        // 动作
        // ============================================================

        private async Task OnPrimaryAsync(TodoCard card)
        {
            try
            {
                if (card.IsRepeat)
                {
                    string day = string.IsNullOrEmpty(card.CardDay) ? TodoDays.Today() : card.CardDay;
                    bool on = await _todos.ToggleCheckInAsync(card.Idea.Id, card.Rule!.Round, day);
                    StatusLabel.Text = on ? "已打卡 ✓" : "已取消这次打卡";
                }
                else
                {
                    await _todos.MarkIdeaDoneAsync(card.Idea.Id, !card.Done);
                    StatusLabel.Text = card.Done ? "已取消落实" : "已落实 ✓";
                }
                await ReloadAsync();
            }
            catch (Exception ex) { StatusLabel.Text = "操作失败：" + ex.Message; }
        }

        private async Task OnSecondaryAsync(TodoCard card)
        {
            try
            {
                if (card.Achieved)
                {
                    await _todos.ContinueRoundAsync(card.Idea.Id);
                    StatusLabel.Text = "已开启新一轮，进度归零。";
                }
                else if (card.OverdueDays > 0)
                {
                    await _todos.RescheduleAsync(card.Idea.Id, TodoDays.Today());
                    StatusLabel.Text = "已改期到今天。";
                }
                else
                {
                    await _todos.RetireAsVoidAsync(card.Idea.Id);
                    StatusLabel.Text = "已放弃（留在库里，标为作废）。";
                }
                await ReloadAsync();
            }
            catch (Exception ex) { StatusLabel.Text = "操作失败：" + ex.Message; }
        }

        private async Task ReloadAsync()
        {
            _card = await _todos.GetCardAsync(_id);
            if (_card is not null) Render(_card);
        }

        // ============================================================
        // 辅助
        // ============================================================

        private static string PrimaryActionText(TodoCard card)
        {
            if (card.IsRepeat) return card.CheckedOnDay ? "✓ 已打卡（点此取消）" : "打卡今天";
            return card.Done ? "✓ 已落实（点此取消）" : "标记落实";
        }

        private static string SecondaryActionText(TodoCard card)
        {
            if (card.Achieved) return "再来一轮";
            if (card.OverdueDays > 0) return "改期到今天";
            return "放弃";
        }

        private static string StatusChipText(TodoCard card)
        {
            if (card.Done) return "已落实";
            if (card.Achieved) return "已达标 · 待接续";
            if (card.OverdueDays > 0) return $"延期 {card.OverdueDays} 天 · 原定 {card.DueLabel}";
            if (card.IsRepeat) return $"打卡中 · {card.ProgressDone}/{card.ProgressTarget}";
            return "待办";
        }

        private static string QuadrantName(TodoCard card)
        {
            bool u = card.Idea.Urgent, i = card.Idea.Important;
            return u && i ? "Ⅰ 重要且紧急" : (!u && i ? "Ⅱ 重要不紧急" : (u && !i ? "Ⅲ 紧急不重要" : "Ⅳ 不紧急不重要"));
        }

        private static string ToDateLabel(long unixMs)
        {
            if (unixMs <= 0) return "—";
            var dt = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToOffset(TimeSpan.FromHours(8));
            return dt.ToString("yyyy-MM-dd");
        }

        private static string ToDateLabel(string dayKey)
            => string.IsNullOrEmpty(dayKey) ? "—" : dayKey;

        private static Border MakeCard(out VerticalStackLayout stack)
        {
            stack = new VerticalStackLayout { Spacing = 10 };
            return new Border
            {
                BackgroundColor = CardBg,
                Stroke = CardStroke,
                StrokeThickness = 1,
                Padding = new Thickness(16, 14),
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                Content = stack,
            };
        }

        private static View MakeRow(string key, string value)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(72),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 10,
            };
            var keyLabel = new Label { Text = key, FontSize = 12, TextColor = Muted, VerticalOptions = LayoutOptions.Start };
            var valueLabel = new Label { Text = value, FontSize = 13, TextColor = Ink, LineBreakMode = LineBreakMode.WordWrap };
            Grid.SetColumn(keyLabel, 0);
            Grid.SetColumn(valueLabel, 1);
            grid.Children.Add(keyLabel);
            grid.Children.Add(valueLabel);
            return grid;
        }

        private async void OnBack(object? sender, EventArgs e)
        {
            if (Shell.Current is not null && Shell.Current.Navigation.NavigationStack.Count > 1)
                await Shell.Current.GoToAsync("..");
        }
    }
}
