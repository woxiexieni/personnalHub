using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Controls;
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
        private readonly TodoReminderService _reminder;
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

        public TodoDetailPage(TodoService todos, TodoReminderService reminder)
        {
            InitializeComponent();
            _todos = todos;
            _reminder = reminder;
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
            // 缩小版：正文上方标出"已缩小到"，原文立即跟在下面，两个都看得见、谁也没被覆盖。
            if (card.HasShrunk)
            {
                headStack.Children.Add(new Label
                {
                    Text = "已缩小到：" + card.ShrunkText,
                    FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = GoalRed,
                    LineBreakMode = LineBreakMode.WordWrap, Margin = new Thickness(0, 8, 0, 0),
                });
                headStack.Children.Add(new Label
                {
                    Text = "原文：" + card.Text,
                    FontSize = 12, TextColor = Muted, LineBreakMode = LineBreakMode.WordWrap,
                });
            }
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

            // R46：提醒入口（可点，跳提醒设置页）
            int reminderCount = TodoReminderService.ParseMinutes(card.Rule?.ReminderMinutes).Count;
            var reminderCard = MakeCard(out var reminderStack);
            var reminderRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(72), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 10,
            };
            var reminderKey = new Label { Text = "提醒", FontSize = 12, TextColor = Muted, VerticalOptions = LayoutOptions.Center };
            var reminderText = new Label
            {
                Text = reminderCount > 0 ? $"已设 {reminderCount} 个" : "未设置",
                FontSize = 13, TextColor = reminderCount > 0 ? DotGreen : Muted, VerticalOptions = LayoutOptions.Center,
            };
            var arrow = new Label { Text = "›", FontSize = 18, TextColor = LinkBlue, VerticalOptions = LayoutOptions.Center };
            reminderRow.Add(reminderKey, 0, 0);
            reminderRow.Add(reminderText, 0, 1);
            reminderRow.Add(arrow, 0, 2);
            reminderStack.Children.Add(reminderRow);
            var rTap = new TapGestureRecognizer();
            string rid = _id;
            rTap.Tapped += (_, _) => _ = Shell.Current.GoToAsync(
                $"{RecordCatalog.ReminderRoute}?id={Uri.EscapeDataString(rid)}");
            reminderCard.GestureRecognizers.Add(rTap);
            Body.Children.Add(reminderCard);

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
            // 逾期：完整 5 步法（用户原创，昨天想法里冻结的定义）。
            // 态度金句在前，①~⑤ 五个动作各自一行，点了直接执行，不再藏进 ⋯ 菜单。
            if (card.OverdueDays > 0 && !card.Achieved)
            {
                ActionBar.Children.Add(new Label
                {
                    Text = "逾期了 · 对事实诚实，对自己温和，对下一步严格。",
                    FontSize = 12, TextColor = Muted, LineBreakMode = LineBreakMode.WordWrap,
                    Margin = new Thickness(2, 0, 2, 2),
                });
                AddFiveStep("① 立刻做（5~15 分钟能完）", LinkBlue, true, async () => await OnPrimaryAsync(card));
                AddFiveStep("② 缩小到 60 分最小版", Ink, false, async () => await OnShrinkAsync(card));
                AddFiveStep("③ 拆出今天可执行的一小步", Ink, false, async () => await OnSplitAsync(card));
                AddFiveStep(card.IsRepeat ? "④ 再给一次机会（选延长起点）" : "④ 改期（选新时间）",
                    Ink, false, async () => await OnRescheduleAsync(card));
                AddFiveStep("⑤ 放弃（这事已不重要）", GoalRed, false, async () => await OnGiveUpAsync(card));
                return;
            }

            // 其他状态：两枚并排按钮（达标→接续 / 普通→作废）
            var row = new Grid { ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)
            }, ColumnSpacing = 10 };

            var primary = new Button
            {
                Text = PrimaryActionText(card), FontSize = 14, HeightRequest = 44, CornerRadius = 22,
                BackgroundColor = card.IsRepeat && card.CheckedOnDay ? DotGreen : LinkBlue,
                TextColor = Colors.White,
            };
            primary.Clicked += async (_, _) => await OnPrimaryAsync(card);
            row.Children.Add(primary);

            var secondary = new Button
            {
                Text = SecondaryActionText(card), FontSize = 14, HeightRequest = 44, CornerRadius = 22,
                BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Ink,
            };
            secondary.Clicked += async (_, _) => await OnSecondaryAsync(card);
            Grid.SetColumn(secondary, 1);
            row.Children.Add(secondary);
            ActionBar.Children.Add(row);
        }

        /// <summary>五步法的一行按钮：主色实心 / 其余浅底，统一高度。</summary>
        private void AddFiveStep(string text, Color color, bool filled, Func<Task> action)
        {
            var btn = new Button
            {
                Text = text, FontSize = 14, HeightRequest = 42, CornerRadius = 12,
                HorizontalOptions = LayoutOptions.Fill,
                BackgroundColor = filled ? color : Color.FromArgb("#F1EFE8"),
                TextColor = filled ? Colors.White : color,
            };
            btn.Clicked += async (_, _) =>
            {
                try { await action(); }
                catch (Exception ex) { StatusLabel.Text = "操作失败：" + ex.Message; }
            };
            ActionBar.Children.Add(btn);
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
                    // R46：一次性待办落实后不再提醒；取消落实则按当前规则重排
                    if (card.Done) await _reminder.RescheduleAsync(card.Idea.Id);
                    else await _reminder.CancelAsync(card.Idea.Id);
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
                else
                {
                    await _todos.RetireAsVoidAsync(card.Idea.Id);
                    StatusLabel.Text = "已放弃（留在库里，标为作废）。";
                }
                await ReloadAsync();
            }
            catch (Exception ex) { StatusLabel.Text = "操作失败：" + ex.Message; }
        }

        // ---- 逾期 5 步法 ②~⑤ ----

        /// <summary>②缩小：填一个 60 分最小版，原文不覆盖，卡片改显示最小版。</summary>
        private async Task OnShrinkAsync(TodoCard card)
        {
            string? min = await TextEditorPage.ShowAsync(
                "缩小到 60 分最小版",
                card.HasShrunk ? card.ShrunkText : string.Empty,
                "原文：" + card.Text + "\n\n做不完整体，最小做到哪一步就算数？",
                compact: true);
            if (string.IsNullOrWhiteSpace(min)) return;
            await _todos.ShrinkAsync(card.Idea.Id, min);
            StatusLabel.Text = "已缩小为最小版，原文仍保留在详情里。";
            await ReloadAsync();
        }

        /// <summary>③拆分：把"今天能做的第一小步"落成一条新的独立待办（落今天）。</summary>
        private async Task OnSplitAsync(TodoCard card)
        {
            string? step = await TextEditorPage.ShowAsync(
                "拆出今天的一小步",
                null,
                "今天做哪一小步就算往前走了？（会生成一条新待办，落在今天）",
                compact: true);
            if (string.IsNullOrWhiteSpace(step)) return;
            await _todos.SplitOffStepAsync(card.Idea.Id, step);
            StatusLabel.Text = "已生成一小步待办，落在今天。原待办仍在，稍后自己处理。";
            await ReloadAsync();
        }

        /// <summary>④改期：明确选新时间，不无条件滚明天。</summary>
        private async Task OnRescheduleAsync(TodoCard card)
        {
            string today = TodoDays.Today();
            string tomorrow = TodoDays.AddDays(today, 1);
            string nextWeek = TodoDays.AddDays(today, 7);
            string? choice = await DisplayActionSheet(
                card.IsRepeat ? $"再给一次机会 · {card.Text}" : $"改期 · {card.Text}", "取消", null,
                "今天", "明天", "下周同一天", "自己选日期");
            if (choice is null || choice == "取消") return;

            if (choice == "今天" || choice == "明天" || choice == "下周同一天")
            {
                string day = choice == "今天" ? today : choice == "明天" ? tomorrow : nextWeek;
                await _todos.RescheduleAsync(card.Idea.Id, day);
                StatusLabel.Text = card.IsRepeat
                    ? $"已按还差几次从 {TodoDays.ToLabel(day)} 起延长截止日，历史打卡全保留。"
                    : $"已改期到 {TodoDays.ToLabel(day)}。";
                await ReloadAsync();
                return;
            }

            // 自己选日期：在动作区就地展开 DatePicker，确认才落库，取消不动数据。
            ShowDatePicker(card, today);
        }

        /// <summary>在动作区就地展开一个日期选择行（不弹层、不用手打格式）。</summary>
        private void ShowDatePicker(TodoCard card, string today)
        {
            ActionBar.Children.Clear();
            ActionBar.Children.Add(new Label
            {
                Text = "选一个新日期（逾期项改到这里，不自动滚明天）",
                FontSize = 12, TextColor = Muted, LineBreakMode = LineBreakMode.WordWrap,
            });
            var picker = new DatePicker
            {
                Format = "yyyy-MM-dd", FontSize = 15,
                Date = TodoDays.Parse(today).DateTime,
                HorizontalOptions = LayoutOptions.Fill,
            };
            ActionBar.Children.Add(picker);

            var row = new Grid { ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)
            }, ColumnSpacing = 10 };
            var confirm = new Button
            {
                Text = "确认改到这天", FontSize = 14, HeightRequest = 42, CornerRadius = 12,
                BackgroundColor = LinkBlue, TextColor = Colors.White,
            };
            confirm.Clicked += async (_, _) =>
            {
                try
                {
                    string day = picker.Date.ToString(TodoDays.Fmt);
                    await _todos.RescheduleAsync(card.Idea.Id, day);
                    StatusLabel.Text = card.IsRepeat
                        ? $"已按还差几次从 {TodoDays.ToLabel(day)} 起延长截止日，历史打卡全保留。"
                        : $"已改期到 {TodoDays.ToLabel(day)}。";
                    await ReloadAsync();
                }
                catch (Exception ex) { StatusLabel.Text = "操作失败：" + ex.Message; }
            };
            row.Children.Add(confirm);
            var cancel = new Button
            {
                Text = "取消", FontSize = 14, HeightRequest = 42, CornerRadius = 12,
                BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Ink,
            };
            cancel.Clicked += (_, _) => Render(card);   // 重新渲染动作区，放弃这次改期
            Grid.SetColumn(cancel, 1);
            row.Children.Add(cancel);
            ActionBar.Children.Add(row);
        }

        /// <summary>⑤放弃：收口 + 作废想法（留痕），四象限也不再显示。</summary>
        private async Task OnGiveUpAsync(TodoCard card)
        {
            await _todos.RetireAsVoidAsync(card.Idea.Id);
            await _reminder.CancelAsync(card.Idea.Id); // R46：放弃后不再提醒
            StatusLabel.Text = "已放弃（留在库里，标为作废）。";
            await ReloadAsync();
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
            if (card.OverdueDays > 0) return card.IsRepeat ? "再给一次机会" : "改期到今天";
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
