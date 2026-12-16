using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 目标总览：唯一的目标管理界面。
    ///
    /// R19 的三处改动（2026-11-28）：
    ///   1. 表格不再固定 660px + 横向 ScrollView —— 手机上不用左右划，
    ///      列宽按屏宽等分，长文字尾部截断。原来那套宽度也让输入框很难点中。
    ///   2. 整张卡的点击手势撤掉，改成只点箭头展开。手势挂在 Border 上时，
    ///      点任何地方都会先触发「展开/收起」→ Render() 重建所有行。
    ///      目标名 / 小项名现在都是**只读 Label**（名字由「计划」转入时定下，不留编辑入口），
    ///      这条手势只可能误伤，所以连名称上的点击手势也一并去掉。
    ///   3. 小项的操作收进底部面板（⋯ 打开）：状态 / 计时 / 详情 / 删除。
    ///      表格里只剩一个按钮，行高和列宽都稳了。
    ///
    /// 计时（R19.5）：页面上不再显示倒计时和暂停/结束按钮 ——
    /// 开始之后全部交给通知栏（前台服务的常驻通知带「暂停/继续」「结束」），
    /// 因为手机上这块 UI 一旦被页面盖住就再也点不到，而在通知栏随时都在。
    /// </summary>
    public partial class GoalListPage : ContentPage
    {
        // ---- 双主题成对色（浅 / 深），新画的控件一律走这对 ----
        private const string StrokeL = "#E3E0D8";       private const string StrokeD = "#3A3A36";
        private const string StrokeStrongL = "#CFCBC0"; private const string StrokeStrongD = "#4A4A44";
        private const string MutedL = "#78766E";        private const string MutedD = "#9C9A92";
        private const string TextL = "#5F5E5A";         private const string TextD = "#C9C7BF";
        private const string HeadBgL = "#F3F1EB";       private const string HeadBgD = "#2A2A27";
        private const string FoldBgL = "#FAF9F5";       private const string FoldBgD = "#262624";
        private const string BlueBgL = "#E7F0F9";       private const string BlueBgD = "#16283A";
        private const string BlueFgL = "#185FA5";       private const string BlueFgD = "#7FB3E3";
        private const string GreenBgL = "#EAF3DE";      private const string GreenBgD = "#1D3313";
        private const string GreenFgL = "#3B6D11";      private const string GreenFgD = "#9FDB8B";
        private const string PurpleBgL = "#EEEDFE";     private const string PurpleBgD = "#241F45";
        private const string PurpleFgL = "#534AB7";     private const string PurpleFgD = "#B7AFFF";
        private const string RedBgL = "#F9E7E7";        private const string RedBgD = "#3A211E";
        private const string RedFgL = "#B3261E";        private const string RedFgD = "#E28C84";
        private const string GrayBgL = "#F1EFE8";       private const string GrayBgD = "#333330";
        private const string GrayFgL = "#5F5E5A";       private const string GrayFgD = "#C9C7BF";

        private sealed record GoalVm(
            LocalGoal Goal,
            string SourceTitle,
            int TotalMinutes,
            List<LocalGoalStep> Steps);

        private readonly LocalRecordStore<LocalGoal> _goals;
        private readonly LocalRecordStore<LocalBlock> _blocks;
        private readonly LocalRecordStore<LocalIdea> _ideas;
        private readonly LocalRecordStore<LocalGoalStep> _goalSteps;
        private readonly RecordSyncService<LocalGoal> _goalSync;
        private readonly RecordSyncService<LocalGoalStep> _goalStepSync;
        private readonly RecordSyncService<LocalIdea> _ideaSync;
        private readonly BlockMirrorService _mirror;
        private readonly PieceSettings _settings;
        private readonly AiAssistService _ai;

        private List<GoalVm> _items = new();
        private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
        private Dictionary<string, int> _stepActualMin = new(StringComparer.Ordinal);
        private bool _busy;
        private bool _reloadPending;
        private bool _reviewBusy;

        private sealed class ReviewStepControls
        {
            public Entry Title { get; init; } = null!;
            public Picker Piece { get; init; } = null!;
            public Entry Minutes { get; init; } = null!;
            public Editor DefinitionOfDone { get; init; } = null!;
        }

        /// <summary>面板里编辑了一半的字段：面板一关就统一落盘，不依赖 Unfocused 有没有触发。</summary>
        private readonly List<Func<Task>> _sheetSaves = new();

        public GoalListPage(
            LocalRecordStore<LocalGoal> goals,
            LocalRecordStore<LocalBlock> blocks,
            LocalRecordStore<LocalIdea> ideas,
            LocalRecordStore<LocalGoalStep> goalSteps,
            RecordSyncService<LocalGoal> goalSync,
            RecordSyncService<LocalGoalStep> goalStepSync,
            RecordSyncService<LocalIdea> ideaSync,
            BlockMirrorService mirror,
            PieceSettings settings,
            AiAssistService ai)
        {
            InitializeComponent();
            _goals = goals;
            _blocks = blocks;
            _ideas = ideas;
            _goalSteps = goalSteps;
            _goalSync = goalSync;
            _goalStepSync = goalStepSync;
            _ideaSync = ideaSync;
            _mirror = mirror;
            _settings = settings;
            _ai = ai;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();

            // 只需要「结束」这一个事件：页面不再显示倒计时（那是通知栏的活），
            // 但结束之后要把小项的「实际 X 分」刷新出来。
            PomodoroState.Finished += OnPomodoroFinished;

            await ReloadAsync();
            _ = SyncAndReloadAsync();
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            PomodoroState.Finished -= OnPomodoroFinished;
        }

        private async Task ReloadAsync()
        {
            // 重入要排队，不能直接丢弃。
            // 以前是 `if (_busy) return;` —— 番茄钟一停就立刻要重算「实际 X 分」，
            // 而那一刻后台同步常常正在 Reload，这次刷新就被静静丢掉，
            // 表现就是「刚记完的时间，表格里的实际分钟还是 0」，而且要等下次进页面才对。
            if (_busy)
            {
                _reloadPending = true;
                return;
            }

            _busy = true;

            try
            {
                var allGoals = (await _goals.GetByRangeAsync(0, long.MaxValue))
                    .Where(g => !g.Deleted)
                    .ToList();

                // 表格只列"还在路上"的目标；已完成 / 已放弃的只进统计，不占行。
                // 它们不是被删了，而是从"要做的事"变成"做过的事"。
                var goals = allGoals.Where(g => g.Status != 2 && g.Status != 3).ToList();

                var ideas = (await _ideas.GetAllAsync())
                    .Where(i => !i.Deleted)
                    .GroupBy(i => i.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

                var liveSteps = (await _goalSteps.GetAllAsync())
                    .Where(s => !s.Deleted)
                    .ToList();

                var steps = liveSteps
                    .GroupBy(s => s.GoalId, StringComparer.Ordinal)
                    .ToDictionary(
                        g => g.Key,
                        g => g.OrderBy(s => s.SortOrder).ThenBy(s => s.CreatedAt).ToList(),
                        StringComparer.Ordinal);

                // R18：实际/累计口径统一为「全部时间块之和」（手动块 + 番茄钟 + 自动入库都算）。
                var blocks = await _blocks.GetAllAsync();
                var totals = blocks
                    .Where(b => !string.IsNullOrEmpty(b.GoalId))
                    .GroupBy(b => b.GoalId, StringComparer.Ordinal)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Sum(x => Math.Max(0, x.DurationMin)),
                        StringComparer.Ordinal);
                _stepActualMin = blocks
                    .Where(b => !string.IsNullOrEmpty(b.GoalStepId))
                    .GroupBy(b => b.GoalStepId, StringComparer.Ordinal)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Sum(x => Math.Max(0, x.DurationMin)),
                        StringComparer.Ordinal);

                // 这里**不再**做"没指到小项就算给唯一进行中的那个"。
                // 试过一版：刚把某个小项改成进行中，它立刻显示几百分钟 ——
                // 那是这个目标历史上所有没指小项的块堆过来的，不是这个动作的功劳。
                // 宁可显示 0，也不能让数字骗人。

                _items = goals.Select(goal =>
                {
                    totals.TryGetValue(goal.Id, out int total);
                    steps.TryGetValue(goal.Id, out var mine);
                    mine ??= new List<LocalGoalStep>();

                    string source = string.Empty;
                    if (!string.IsNullOrEmpty(goal.SourceIdeaId)
                        && ideas.TryGetValue(goal.SourceIdeaId, out var idea))
                    {
                        source = idea.Text ?? string.Empty;
                    }

                    return new GoalVm(goal, source, total, mine);
                })
                .OrderByDescending(x => x.Goal.IsCurrent)
                .ThenByDescending(x => x.Goal.StartedAt)
                .ToList();

                // 顶部统计：只回答"还剩多少"，不打分、不算连续天数。
                // 完成的目标不进表格，但必须在这里留下痕迹 —— 否则收掉一个目标
                // 等于它从系统里消失，看着像白做。
                int activeGoals = goals.Count;
                int doneGoals = allGoals.Count(g => g.Status == 2);
                int doneSteps = liveSteps.Count(s => s.Status == 2);
                StatsLabel.Text = activeGoals + doneGoals == 0
                    ? string.Empty
                    : $"{activeGoals} 个目标在进行 · 小项 {doneSteps}/{liveSteps.Count} 已完成"
                      + (doneGoals > 0 ? $" · {doneGoals} 个目标已收" : string.Empty);

                Render();
            }
            catch (Exception ex)
            {
                StatusLabel.Text = "读取失败：" + ex.Message;
            }
            finally
            {
                _busy = false;

                // 期间有人要过刷新 → 补一次，保证最后一次写入一定能反映到界面
                if (_reloadPending)
                {
                    _reloadPending = false;
                    _ = ReloadAsync();
                }
            }
        }

        private async Task SyncAndReloadAsync()
        {
            try
            {
                await _goalSync.SyncAsync();
                await _goalStepSync.SyncAsync();
                _ = _mirror.FetchGoalsAsync();
                await MainThread.InvokeOnMainThreadAsync(ReloadAsync);
            }
            catch
            {
                // 离线时保留本地表格
            }
        }

        private void Render()
        {
            GoalRows.Children.Clear();

            foreach (var item in _items)
            {
                GoalRows.Children.Add(BuildGoalTableRow(item));
            }

            EmptyLabel.IsVisible = _items.Count == 0;
            EmptyLabel.Text = _items.Count == 0
                ? "还没有目标。请从「计划 · 还没形状」转入一条目标。"
                : string.Empty;
        }

        // ============================================================
        // 目标行
        // ============================================================

        private View BuildGoalTableRow(GoalVm item)
        {
            bool open = _expanded.Contains(item.Goal.Id);
            int done = item.Steps.Count(s => s.Status == 2);
            var current = item.Steps.FirstOrDefault(s => s.Id == item.Goal.CurrentStepId)
                          ?? item.Steps.FirstOrDefault(s => s.Status == 1);

            // 目标名是**只读**的：名字由「计划」转入时定下来，之后不给编辑入口。
            // 改名会让「这个目标在时间块里叫什么」对不上历史，也会让来源计划
            // 与目标的对应关系变得讲不清；名字这里只负责显示（整句折行，不截断）。
            var title = new Label
            {
                Text = item.Goal.Title,
                FontSize = 13,
                FontAttributes = FontAttributes.Bold,
                LineBreakMode = LineBreakMode.WordWrap,
                VerticalOptions = LayoutOptions.Center,
            };

            // 箭头是唯一的展开入口。手势不挂在整张卡上：点卡片任何位置都触发展开，
            // 会让「只想看看」变成一次无意的重建，行里正在看的内容也会被刷掉。
            // padding 给到 10 是为了让手指好按 —— 30px 宽的小箭头在手机上是勉强能点中的。
            var chevron = new Label
            {
                Text = open ? "⌄" : "›",
                FontSize = 16,
                VerticalOptions = LayoutOptions.Center,
                Padding = new Thickness(10, 10, 10, 10),
            };
            ThemeLabel(chevron, MutedL, MutedD);
            var chevronTap = new TapGestureRecognizer();
            chevronTap.Tapped += (_, _) =>
            {
                if (_expanded.Contains(item.Goal.Id)) _expanded.Remove(item.Goal.Id);
                else _expanded.Add(item.Goal.Id);
                Render();
            };
            chevron.GestureRecognizers.Add(chevronTap);

            // Grid 而不是 HorizontalStackLayout：Entry 必须拿到"剩余宽度"这个确定值，
            // 否则它会按内容要宽，把右边两列顶出屏幕。
            var titleRow = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 2,
            };
            titleRow.Add(chevron, 0);
            titleRow.Add(title, 1);
            if (item.Goal.IsCurrent)
            {
                titleRow.Add(Pill("当前", BlueBgL, "#FFFFFF", BlueBgD, BlueFgD), 2);
            }

            var goalCell = new VerticalStackLayout { Spacing = 1 };
            goalCell.Children.Add(titleRow);

            var sourceLabel = new Label
            {
                Text = string.IsNullOrWhiteSpace(item.SourceTitle)
                    ? "来源：未关联计划"
                    : "来源：" + Shorten(item.SourceTitle, 30),
                FontSize = 10,
                MaxLines = 1,
                LineBreakMode = LineBreakMode.TailTruncation,
                Margin = new Thickness(6, 0, 0, 0),
            };
            ThemeLabel(sourceLabel, MutedL, MutedD);
            goalCell.Children.Add(sourceLabel);

            var summary = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 8,
            };
            summary.Add(goalCell, 0);

            var doneLabel = new Label
            {
                Text = current is null ? "未选小项" : $"{done}/{item.Steps.Count}",
                FontSize = 11,
                VerticalOptions = LayoutOptions.Center,
            };
            ThemeLabel(doneLabel, TextL, TextD);
            summary.Add(doneLabel, 1);
            summary.Add(Pill(item.Goal.Status == 1 ? "暂停" : "进行中",
                item.Goal.Status == 1 ? GrayBgL : GreenBgL,
                item.Goal.Status == 1 ? GrayFgL : GreenFgL,
                item.Goal.Status == 1 ? GrayBgD : GreenBgD,
                item.Goal.Status == 1 ? GrayFgD : GreenFgD), 2);

            var stack = new VerticalStackLayout { Spacing = 8 };
            stack.Children.Add(summary);

            if (open)
            {
                var line1 = new BoxView { HeightRequest = 1 };
                line1.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb(StrokeL), Color.FromArgb(StrokeD));
                stack.Children.Add(line1);

                var invested = new Label
                {
                    Text = $"累计投入 {BlockEntryPage.FormatMinutes(item.TotalMinutes)}",
                    FontSize = 10,
                };
                ThemeLabel(invested, MutedL, MutedD);
                stack.Children.Add(invested);

                var planSummary = BuildGoalPlanSummary(item.Goal);
                if (planSummary is not null) stack.Children.Add(planSummary);

                stack.Children.Add(BuildGoalActions(item.Goal));

                var table = new VerticalStackLayout { Spacing = 0 };
                table.Children.Add(BuildStepHeader());
                var phaseTitles = GoalPlanJson.ParsePhases(item.Goal.PhasePlanJson);
                int lastPhase = -1;
                foreach (var step in item.Steps)
                {
                    if (step.Phase > 0 && step.Phase != lastPhase)
                    {
                        string phaseTitle = step.Phase <= phaseTitles.Count
                            ? phaseTitles[step.Phase - 1]
                            : string.Empty;
                        table.Children.Add(BuildPhaseHeader(
                            $"阶段 {step.Phase}" + (phaseTitle.Length > 0 ? " · " + phaseTitle : string.Empty)));
                        lastPhase = step.Phase;
                    }
                    table.Children.Add(BuildStepRow(item.Goal, step));
                }
                table.Children.Add(BuildAddStepRow(item));

                // 不再套横向 ScrollView：表格宽度 = 卡片宽度，手机上不用左右划
                stack.Children.Add(table);
            }

            var border = new Border
            {
                StrokeThickness = item.Goal.IsCurrent ? 2 : 1,
                Padding = new Thickness(10, 8),
                Content = stack,
            };
            border.SetAppThemeColor(Border.StrokeProperty,
                Color.FromArgb(item.Goal.IsCurrent ? "#C9D8EA" : StrokeL),
                Color.FromArgb(item.Goal.IsCurrent ? "#3D5875" : StrokeD));

            return border;
        }

        private View? BuildGoalPlanSummary(LocalGoal goal)
        {
            var phases = GoalPlanJson.ParsePhases(goal.PhasePlanJson);
            var keyResults = GoalPlanJson.ParseKeyResults(goal.KeyResultsJson);
            if (phases.Count == 0 && keyResults.Count == 0) return null;

            var stack = new VerticalStackLayout { Spacing = 5 };

            if (phases.Count > 0)
            {
                var route = new Label
                {
                    Text = "阶段：" + string.Join(" → ", phases),
                    FontSize = 10,
                    LineBreakMode = LineBreakMode.WordWrap,
                };
                ThemeLabel(route, MutedL, MutedD);
                stack.Children.Add(route);
            }

            if (keyResults.Count > 0)
            {
                var heading = new Label
                {
                    Text = "关键结果",
                    FontSize = 10,
                    FontAttributes = FontAttributes.Bold,
                };
                ThemeLabel(heading, MutedL, MutedD);
                stack.Children.Add(heading);

                for (int i = 0; i < keyResults.Count; i++)
                {
                    var kr = keyResults[i];
                    if (string.IsNullOrWhiteSpace(kr.Statement)) continue;

                    var row = new Grid
                    {
                        ColumnDefinitions =
                        {
                            new ColumnDefinition(GridLength.Auto),
                            new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                        },
                        ColumnSpacing = 6,
                    };
                    row.Add(Pill($"KR{i + 1}", BlueBgL, BlueFgL, BlueBgD, BlueFgD), 0);

                    var detail = new VerticalStackLayout { Spacing = 1 };
                    detail.Children.Add(new Label
                    {
                        Text = kr.Statement,
                        FontSize = 11,
                        LineBreakMode = LineBreakMode.WordWrap,
                    });
                    ThemeLabel((Label)detail.Children[0], TextL, TextD);

                    var meta = new List<string>();
                    if (!string.IsNullOrWhiteSpace(kr.TargetText))
                        meta.Add("目标：" + kr.TargetText);
                    if (!string.IsNullOrWhiteSpace(kr.Evidence))
                        meta.Add("验收：" + kr.Evidence);
                    if (meta.Count > 0)
                    {
                        var metaLabel = new Label
                        {
                            Text = string.Join(" · ", meta),
                            FontSize = 9,
                            LineBreakMode = LineBreakMode.WordWrap,
                        };
                        ThemeLabel(metaLabel, MutedL, MutedD);
                        detail.Children.Add(metaLabel);
                    }

                    row.Add(detail, 1);
                    stack.Children.Add(row);
                }
            }

            return stack;
        }

        // ============================================================
        // 小项表格（三列按屏宽分配：名称 * / 状态 1.2* / 操作 40）
        // ============================================================

        private View BuildStepHeader()
        {
            var header = new Border
            {
                StrokeThickness = 1,
                Content = StepGrid(
                    HeaderLabel("小项名称"),
                    HeaderLabel("状态"),
                    HeaderLabel("操作")),
            };
            header.SetAppThemeColor(Border.StrokeProperty,
                Color.FromArgb(StrokeStrongL), Color.FromArgb(StrokeStrongD));
            header.SetAppThemeColor(Border.BackgroundColorProperty,
                Color.FromArgb(HeadBgL), Color.FromArgb(HeadBgD));
            return header;
        }

        private View BuildPhaseHeader(string text)
        {
            var label = new Label
            {
                Text = text,
                FontSize = 10,
                FontAttributes = FontAttributes.Bold,
            };
            ThemeLabel(label, TextL, TextD);

            var header = new Border
            {
                StrokeThickness = 0,
                Padding = new Thickness(8, 6),
                Content = label,
            };
            header.SetAppThemeColor(Border.BackgroundColorProperty,
                Color.FromArgb(FoldBgL), Color.FromArgb(FoldBgD));
            return header;
        }

        private View BuildStepRow(LocalGoal goal, LocalGoalStep step)
        {
            bool current = goal.CurrentStepId == step.Id;

            // 小项名同样只读：改名字等于换一件事，历史时间块还挂在旧名字上，
            // 所以「改名」这件事不做成随手可点的操作 —— 要换内容就删了重加。
            //
            // 表格里限 2 行：名字是从想法转过来的话可能是整段话，全展开会把
            // 整张表撑到看不出行与行的分界（试过，一行能顶半屏）。想读全名就点 ⋯，
            // 面板标题是完整折行的，那才是"看内容"的地方。
            var title = new Label
            {
                Text = step.Title,
                FontSize = 11,
                MaxLines = 2,
                LineBreakMode = LineBreakMode.TailTruncation,
                VerticalOptions = LayoutOptions.Center,
            };

            var titleCell = new VerticalStackLayout
            {
                Spacing = 1,
                VerticalOptions = LayoutOptions.Center,
                Children = { title },
            };
            if (!string.IsNullOrWhiteSpace(step.DefinitionOfDone))
            {
                var doneWhen = new Label
                {
                    Text = "验收：" + Shorten(step.DefinitionOfDone, 28),
                    FontSize = 9,
                    MaxLines = 1,
                    LineBreakMode = LineBreakMode.TailTruncation,
                };
                ThemeLabel(doneWhen, MutedL, MutedD);
                titleCell.Children.Add(doneWhen);
            }

            // 已完成 / 阻塞 / 放弃的行：点名字直接看那一套只读记录。
            // 为什么只有停下来的行挂手势：这时名字不会再变，点它没有"是不是要编辑"的歧义；
            // 而且这些面板只读、不重建行，不存在抢焦点的问题。
            if (step.Status >= 2)
            {
                var tap = new TapGestureRecognizer();
                tap.Tapped += async (_, _) => await OpenStepSheetAsync(goal, step);
                titleCell.GestureRecognizers.Add(tap);
            }

            var more = SmallButton("⋯", GrayBgL, GrayFgL, GrayBgD, GrayFgD);
            more.FontSize = 15;
            more.WidthRequest = 34;
            more.HorizontalOptions = LayoutOptions.Center;
            more.VerticalOptions = LayoutOptions.Center;
            more.Clicked += async (_, _) => await OpenStepSheetAsync(goal, step);

            var stack = new VerticalStackLayout { Spacing = 4 };
            stack.Children.Add(StepGrid(titleCell, BuildStatusCell(step), more));

            var border = new Border
            {
                StrokeThickness = 1,
                Content = stack,
            };
            border.SetAppThemeColor(Border.StrokeProperty, Color.FromArgb(StrokeL), Color.FromArgb(StrokeD));
            if (current)
                border.SetAppThemeColor(Border.BackgroundColorProperty,
                    Color.FromArgb("#F2F7FC"), Color.FromArgb("#16222E"));
            return border;
        }

        /// <summary>
        /// 状态列的"变身"工厂：不同状态返回不同的内容与配色。
        /// 待办=预计；进行中=实际/预计（绿）；阻塞=原因（红）；完成=✓；放弃=原因（灰）。
        /// deadline 设了就显示，超期且未完成标红（只提醒，不拦操作）。
        /// 「打开成果」搬进了 ⋯ 面板 —— 状态列只放状态，行高才稳。
        /// </summary>
        private View BuildStatusCell(LocalGoalStep step)
        {
            var stack = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };

            // 实际投入先算出来，**不只在「进行中」时才用**：
            // 用户可能只是点了计时、忘了把状态改成进行中，以前这一列就只会显示「待办」，
            // 计过的时间一分都看不见 —— 于是被当成"实际时间一直是 0"。
            int actual = _stepActualMin.TryGetValue(step.Id, out int a) ? a : 0;
            string effort = step.EstimateMin > 0
                ? $"实际 {Hours(actual)}/预计 {Hours(step.EstimateMin)}"
                : $"实际 {Hours(actual)}";

            string main;
            string bgL, bgD, fgL, fgD;
            switch (step.Status)
            {
                case 1:
                    main = effort;
                    bgL = GreenBgL; bgD = GreenBgD; fgL = GreenFgL; fgD = GreenFgD;
                    break;
                case 2:
                    main = "✓ 已完成";
                    bgL = "#EFEDE6"; bgD = "#333330"; fgL = "#78766E"; fgD = "#C9C7BF";
                    break;
                case 3:
                    main = "放弃：" + Shorten(step.Reason, 12);
                    bgL = GrayBgL; bgD = GrayBgD; fgL = GrayFgL; fgD = GrayFgD;
                    break;
                case 4:
                    main = "阻塞：" + Shorten(step.Reason, 12);
                    bgL = RedBgL; bgD = RedBgD; fgL = RedFgL; fgD = RedFgD;
                    break;
                default:
                    // 待办且没投入过 → 只说预计；已经有投入 → 把实际摆出来
                    main = actual > 0
                        ? effort
                        : (step.EstimateMin > 0 ? $"预计 {Hours(step.EstimateMin)}" : "待办");
                    bgL = "transparent"; bgD = "transparent"; fgL = TextL; fgD = TextD;
                    break;
            }

            var mainLabel = new Label
            {
                Text = main,
                FontSize = 10,
                Padding = new Thickness(5, 3),
                VerticalOptions = LayoutOptions.Center,
                MaxLines = 1,
                LineBreakMode = LineBreakMode.TailTruncation,
            };
            if (bgL != "transparent")
            {
                mainLabel.SetAppThemeColor(Label.BackgroundColorProperty,
                    Color.FromArgb(bgL), Color.FromArgb(bgD));
            }
            mainLabel.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb(fgL), Color.FromArgb(fgD));
            stack.Children.Add(mainLabel);

            if (step.Deadline > 0)
            {
                var d = DateTimeOffset.FromUnixTimeMilliseconds(step.Deadline).LocalDateTime;
                bool overdue = step.Status is 0 or 1 or 4 && d.Date < DateTime.Today;
                var dl = new Label
                {
                    Text = "截止 " + d.ToString("MM-dd"),
                    FontSize = 9,
                    Padding = new Thickness(5, 0),
                    MaxLines = 1,
                };
                dl.SetAppThemeColor(Label.TextColorProperty,
                    Color.FromArgb(overdue ? RedFgL : MutedL),
                    Color.FromArgb(overdue ? RedFgD : MutedD));
                stack.Children.Add(dl);
            }

            // 完成态又留了成果链接 → 表格里直接给一个「📄 成果」小按钮，跟想法库卡上那颗同款。
            // 为什么放回来：现在「打开成果」只在 ⋯ 面板里，等于"成果在哪儿"要靠记忆去翻；
            // 而这件事恰是完成之后最常被点的一下。只在会有值时出现，行高只影响这一行。
            if (step.Status == 2 && !string.IsNullOrEmpty(step.ArtifactUri))
            {
                var open = SmallButton("📄 成果", GreenBgL, GreenFgL, GreenBgD, GreenFgD);
                open.HeightRequest = 22;
                open.HorizontalOptions = LayoutOptions.Start;
                open.Clicked += async (_, _) => await OpenArtifactAsync(step.ArtifactUri);
                stack.Children.Add(open);
            }

            return stack;
        }

        private View BuildAddStepRow(GoalVm item)
        {
            // 名字不限长：表格里 2 行截断兜显示，点 ⋯ 的面板能滚，多长都读得到。
            // 以前写死 MaxLength=40，遇到"想写清楚一点"的时候会被输入框直接吃掉（还看不见被吃了哪些）。
            var title = new Entry
            {
                Placeholder = "输入小项名称",
                FontSize = 11,
                HeightRequest = 32,
            };
            var hint = new Label
            {
                Text = "细节加完在 ⋯ 里补",
                FontSize = 10,
                VerticalOptions = LayoutOptions.Center,
                MaxLines = 1,
                LineBreakMode = LineBreakMode.TailTruncation,
            };
            ThemeLabel(hint, MutedL, MutedD);

            var add = SmallButton("添加", BlueBgL, "#FFFFFF", BlueBgD, BlueFgD);
            add.Clicked += async (_, _) =>
            {
                string text = (title.Text ?? string.Empty).Trim();
                if (text.Length == 0)
                {
                    StatusLabel.Text = "先填写小项名称。";
                    return;
                }

                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var step = new LocalGoalStep
                {
                    Id = Guid.NewGuid().ToString("N"),
                    GoalId = item.Goal.Id,
                    Title = text,
                    Status = string.IsNullOrEmpty(item.Goal.CurrentStepId) ? 1 : 0,
                    PieceCode = "work",
                    EstimateMin = 0,
                    DefinitionOfDone = string.Empty,
                    Phase = item.Steps.Count == 0 ? 1 : Math.Max(1, item.Steps.Max(s => s.Phase)),
                    SortOrder = item.Steps.Count == 0 ? 10 : item.Steps.Max(s => s.SortOrder) + 10,
                    CreatedAt = now,
                    UpdatedAt = now,
                    Deleted = false,
                    Synced = false,
                };
                await _goalSteps.InsertAsync(step);

                if (string.IsNullOrEmpty(item.Goal.CurrentStepId))
                {
                    item.Goal.CurrentStepId = step.Id;
                    TouchGoal(item.Goal);
                    await _goals.UpdateAsync(item.Goal);
                    _ = _goalSync.SyncAsync();
                }

                _ = _goalStepSync.SyncAsync();
                await ReloadAsync();
            };

            var addBorder = new Border
            {
                StrokeThickness = 1,
                Content = StepGrid(title, hint, add),
            };
            addBorder.SetAppThemeColor(Border.StrokeProperty,
                Color.FromArgb(StrokeStrongL), Color.FromArgb(StrokeStrongD));
            addBorder.SetAppThemeColor(Border.BackgroundColorProperty,
                Color.FromArgb(FoldBgL), Color.FromArgb(FoldBgD));
            return addBorder;
        }

        // ============================================================
        // 底部操作面板
        // ============================================================

        private async Task OpenStepSheetAsync(LocalGoal goal, LocalGoalStep step)
        {
            // 已完成的小项：这一刻人想看的是"它什么时候完成的、花了多少、成果在哪"，
            // 不是再改它。所以走一套只读的信息面板（见 OpenDoneSheetAsync）。
            if (step.Status == 2)
            {
                await OpenDoneSheetAsync(goal, step);
                return;
            }

            // 阻塞 / 放弃：已经停下来了，点开是为了"看清为什么停的、还接不接"，
            // 不是来调事情片和预计。走另一套面板（见 OpenStuckSheetAsync）。
            if (step.Status is 3 or 4)
            {
                await OpenStuckSheetAsync(goal, step);
                return;
            }

            SheetTitle.Text = step.Title;
            SheetContent.Children.Clear();
            _sheetSaves.Clear();

            // ---- 详情：四行，每行「标签 + 输入」，铺满面板宽度 ----
            SheetContent.Children.Add(SheetSection("详情"));

            var piece = new Picker { FontSize = 12, HeightRequest = 38 };
            foreach (var p in Pieces.All) piece.Items.Add(_settings.DisplayName(p.Code));
            int pieceIndex = Pieces.All.ToList().FindIndex(p =>
                string.Equals(p.Code, Pieces.Canonical(step.PieceCode), StringComparison.Ordinal));
            piece.SelectedIndex = pieceIndex >= 0 ? pieceIndex : 0;

            async Task SavePieceAsync()
            {
                if (piece.SelectedIndex < 0) return;
                string code = Pieces.All[piece.SelectedIndex].Code;
                if (code == step.PieceCode) return;
                step.PieceCode = code;
                TouchStep(step);
                await _goalSteps.UpdateAsync(step);
                _ = _goalStepSync.SyncAsync();
            }
            piece.SelectedIndexChanged += async (_, _) => await SavePieceAsync();
            _sheetSaves.Add(SavePieceAsync);
            SheetContent.Children.Add(SheetFieldRow("事情片", piece));

            var estimate = new Entry
            {
                Text = step.EstimateMin > 0 ? step.EstimateMin.ToString() : string.Empty,
                Placeholder = "预计分钟",
                Keyboard = Keyboard.Numeric,
                FontSize = 12,
                HeightRequest = 38,
            };
            async Task SaveEstimateAsync()
            {
                int.TryParse((estimate.Text ?? string.Empty).Trim(), out int minutes);
                minutes = Math.Clamp(minutes, 0, 1440);
                if (minutes == step.EstimateMin) return;
                step.EstimateMin = minutes;
                TouchStep(step);
                await _goalSteps.UpdateAsync(step);
                _ = _goalStepSync.SyncAsync();
            }
            estimate.Unfocused += async (_, _) => await SaveEstimateAsync();
            estimate.Completed += async (_, _) => await SaveEstimateAsync();
            _sheetSaves.Add(SaveEstimateAsync);
            SheetContent.Children.Add(SheetFieldRow("预计", estimate));

            var doneWhen = new Editor
            {
                Text = step.DefinitionOfDone,
                Placeholder = "怎么算做完：留下可检查的结果",
                MaxLength = 500,
                FontSize = 12,
                HeightRequest = 62,
            };
            async Task SaveDoneWhenAsync()
            {
                string next = (doneWhen.Text ?? string.Empty).Trim();
                if (next == step.DefinitionOfDone) return;
                step.DefinitionOfDone = next;
                TouchStep(step);
                await _goalSteps.UpdateAsync(step);
                _ = _goalStepSync.SyncAsync();
            }
            doneWhen.Unfocused += async (_, _) => await SaveDoneWhenAsync();
            _sheetSaves.Add(SaveDoneWhenAsync);
            SheetContent.Children.Add(SheetFieldRow("验收", doneWhen));

            // ---- 截止日期：选择器，不是文本框 ----
            // 也不给"设截止"开关：不选就是没有截止日（库里 0），多一个开关就是多一步。
            // 选择器旁边只放一个「清除」，只有设过的时候才出现。
            var deadlinePicker = new DatePicker
            {
                Format = "yyyy-MM-dd",
                FontSize = 12,
                HeightRequest = 38,
                Date = step.Deadline > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(step.Deadline).LocalDateTime.Date
                    : DateTime.Today,
            };

            var deadlineHint = new Label
            {
                Text = step.Deadline > 0 ? string.Empty : "未设置（点日期即设置）",
                FontSize = 10,
            };
            ThemeLabel(deadlineHint, MutedL, MutedD);

            var clearDeadline = SmallButton("清除", GrayBgL, GrayFgL, GrayBgD, GrayFgD);
            clearDeadline.IsVisible = step.Deadline > 0;
            clearDeadline.VerticalOptions = LayoutOptions.Center;

            // 只取「日」：截止是日期，不是时刻。存本地午夜的毫秒，
            // 显示时转回本地日期，跨时区也不会差一天。
            static long DayMs(DateTime d) =>
                new DateTimeOffset(new DateTime(d.Year, d.Month, d.Day, 0, 0, 0, DateTimeKind.Local))
                    .ToUnixTimeMilliseconds();

            async Task SaveDeadlineAsync(long next)
            {
                if (next == step.Deadline) return;
                step.Deadline = next;
                TouchStep(step);
                await _goalSteps.UpdateAsync(step);
                _ = _goalStepSync.SyncAsync();
            }

            deadlinePicker.DateSelected += async (_, e) =>
            {
                await SaveDeadlineAsync(DayMs(e.NewDate));
                clearDeadline.IsVisible = true;
                deadlineHint.Text = string.Empty;
            };

            clearDeadline.Clicked += async (_, _) =>
            {
                await SaveDeadlineAsync(0);
                clearDeadline.IsVisible = false;
                deadlineHint.Text = "未设置（点日期即设置）";
            };

            var deadlineRow = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 6,
            };
            deadlineRow.Add(deadlinePicker, 0);
            deadlineRow.Add(clearDeadline, 1);

            var deadlineBox = new VerticalStackLayout { Spacing = 2 };
            deadlineBox.Children.Add(deadlineRow);
            deadlineBox.Children.Add(deadlineHint);

            SheetContent.Children.Add(SheetFieldRow("截止", deadlineBox));

            var artifact = new Entry
            {
                Text = step.ArtifactUri,
                Placeholder = "obsidian:// …（可空）",
                FontSize = 12,
                HeightRequest = 38,
            };
            async Task SaveArtifactAsync()
            {
                string next = (artifact.Text ?? string.Empty).Trim();
                if (next == step.ArtifactUri) return;
                step.ArtifactUri = next;
                TouchStep(step);
                await _goalSteps.UpdateAsync(step);
                _ = _goalStepSync.SyncAsync();
            }
            artifact.Unfocused += async (_, _) => await SaveArtifactAsync();
            artifact.Completed += async (_, _) => await SaveArtifactAsync();
            _sheetSaves.Add(SaveArtifactAsync);

            // 「📄 打开」就在输入框右边，**不要求先保存、不要求重开面板** ——
            // 粘上链接的第一反应就是点一下试试；以前要"关掉面板再点 ⋯ 进来"才看得到按钮，
            // 相当于没有入口。跟着输入框走之后，改完立刻能验证这条链接对不对。
            // 样式跟想法库那张卡上的「📄 成果」一致（绿底绿字），两个页面同一个动作长得一样。
            var openArtifact = SmallButton("📄 打开", GreenBgL, GreenFgL, GreenBgD, GreenFgD);
            openArtifact.FontSize = 11;          // SmallButton 默认 9pt，放在面板里太小
            openArtifact.HeightRequest = 34;      // 和输入框(38) 视觉齐平
            openArtifact.VerticalOptions = LayoutOptions.Center;
            openArtifact.IsEnabled = !string.IsNullOrWhiteSpace(step.ArtifactUri);
            openArtifact.Clicked += async (_, _) =>
                await OpenArtifactAsync(artifact.Text ?? string.Empty);
            artifact.TextChanged += (_, e) =>
                openArtifact.IsEnabled = !string.IsNullOrWhiteSpace(e.NewTextValue);

            var artifactRow = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 6,
            };
            artifactRow.Add(artifact, 0);
            artifactRow.Add(openArtifact, 1);

            SheetContent.Children.Add(SheetFieldRow("成果", artifactRow));

            // ---- 改状态 / 计时：按「先看细节，再动手」的顺序放在最下面 ----
            // 以前这两个在最上面，人一点开面板先看到两个动作按钮，反而看不到这条小项
            // 现在是什么状态、预计多久。现在字段在上、动作在下，动作按钮离拇指更近。
            var quick = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                },
                ColumnSpacing = 8,
            };
            var change = SheetButton("改状态", BlueBgL, BlueFgL, BlueBgD, BlueFgD);
            change.Clicked += async (_, _) =>
            {
                await HideSheetAsync();
                await ChangeStepStatusAsync(goal, step);
            };
            quick.Add(change, 0);

            var timer = SheetButton("计时", PurpleBgL, PurpleFgL, PurpleBgD, PurpleFgD);
            timer.Clicked += async (_, _) =>
            {
                await HideSheetAsync();
                await OpenTimerSheetAsync(goal, step);
            };
            quick.Add(timer, 1);
            SheetContent.Children.Add(quick);

            // ---- 保存 ----
            // 字段其实一直是即时落盘的（失焦存一次、关面板再统一存一次）。
            // 但界面上看不到「保存」，人就会以为"改了没存住"，然后反复退出重进。
            // 这个按钮的职责是**给一个确定的终点**：点它 = 落盘 + 关面板 + 刷新表格。
            var saveBtn = SheetButton("保存并关闭", BlueBgL, "#FFFFFF", BlueBgD, BlueFgD);
            saveBtn.FontSize = 14;
            saveBtn.HeightRequest = 44;
            saveBtn.Clicked += async (_, _) =>
            {
                await HideSheetAsync();   // 里面会先把 _sheetSaves 全部跑一遍
                await ReloadAsync();
                StatusLabel.Text = "已保存。";
            };
            SheetContent.Children.Add(saveBtn);

            // ---- 低频破坏性操作放最下面 ----
            var del = SheetButton("删除小项", RedBgL, RedFgL, RedBgD, RedFgD);
            del.Clicked += async (_, _) =>
            {
                await HideSheetAsync();
                await DeleteStepAsync(goal, step);
            };
            SheetContent.Children.Add(del);

            // 不再有「取消」：面板外的那层遮罩点一下就关，底部再放一个取消
            // 等于同一个动作给了两个入口，还占掉了拇指区。
            await ShowSheetAsync();
        }

        /// <summary>
        /// 已完成小项的面板：只读的完成记录 + 「重新打开 / 删除」。
        ///
        /// 完成之后再点它，人想看的是"这条什么时候收掉的、花了多少、成果在哪"，
        /// 而不是再调事情片和预计。把这些摊开比给一排可编辑控件有用得多；
        /// 唯一还需要能改的是"我收早了，接着做"。
        /// </summary>
        private async Task OpenDoneSheetAsync(LocalGoal goal, LocalGoalStep step)
        {
            SheetTitle.Text = step.Title;
            SheetContent.Children.Clear();
            _sheetSaves.Clear();

            SheetContent.Children.Add(SheetSection("完成记录"));

            string doneAt = step.CompletedAt > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(step.CompletedAt).LocalDateTime
                    .ToString("yyyy-MM-dd HH:mm")
                : "未记录";
            SheetContent.Children.Add(ReadonlyRow("完成于", doneAt));

            AddStepFacts(step);

            // 留 / 改成果链接：完成面板以前是纯只读的，"当时没填"就永远补不上 ——
            // 而成果常常是做完过一会儿才整理出来的（写完笔记才知道放哪）。
            // 文案跟想法库的菜单项一个说法（「留成果链接」/「改成果链接」），两处同一个动作。
            var editArtifact = SheetButton(
                string.IsNullOrEmpty(step.ArtifactUri) ? "📄 留成果链接" : "改成果链接",
                GreenBgL, GreenFgL, GreenBgD, GreenFgD);
            editArtifact.Clicked += async (_, _) =>
            {
                await HideSheetAsync();
                await EditArtifactAsync(step);
                await ReloadAsync();
                await OpenStepSheetAsync(goal, step);   // 重开一次，让人看见刚填的链接
            };
            SheetContent.Children.Add(editArtifact);

            // ---- 还能做的两件事 ----
            var reopen = SheetButton("重新打开", PurpleBgL, PurpleFgL, PurpleBgD, PurpleFgD);
            reopen.Clicked += async (_, _) =>
            {
                await HideSheetAsync();
                await ReopenStepAsync(goal, step);
                await ReloadAsync();
                StatusLabel.Text = "已重新打开。";
            };
            SheetContent.Children.Add(reopen);

            var del = SheetButton("删除小项", RedBgL, RedFgL, RedBgD, RedFgD);
            del.Clicked += async (_, _) =>
            {
                await HideSheetAsync();
                await DeleteStepAsync(goal, step);
            };
            SheetContent.Children.Add(del);

            await ShowSheetAsync();
        }

        /// <summary>
        /// 阻塞 / 放弃面板：小项已经停下来了，点开它想看的是"为什么停、停了多久、还接不接"。
        /// 所以顺序是：原因（整段折行，是它现在唯一有效的信息）→ 投入与背景 → 四个动作。
        /// 动作里保留「改状态」当通用出口，否则从阻塞到"完成"只能先重开再改，绕两步。
        /// </summary>
        private async Task OpenStuckSheetAsync(LocalGoal goal, LocalGoalStep step)
        {
            bool blocked = step.Status == 4;

            SheetTitle.Text = step.Title;
            SheetContent.Children.Clear();
            _sheetSaves.Clear();

            SheetContent.Children.Add(SheetSection(blocked ? "阻塞记录" : "放弃记录"));

            // 原因用红/灰实色，别用灰底小字：这条小项现在只剩这句话有信息量。
            // 空原因不显示空白，明说"没写"，否则看着像界面没加载出来。
            SheetContent.Children.Add(ReadonlyRow(blocked ? "卡在" : "原因",
                string.IsNullOrWhiteSpace(step.Reason) ? "（没写原因）" : step.Reason,
                blocked ? RedFgL : GrayFgL,
                blocked ? RedFgD : GrayFgD));

            // 库里没有"阻塞于 / 放弃于"这种精确时刻（只存 UpdatedAt），
            // 就如实写「最近更新」，不把粗略时间说成精确时间。
            if (step.UpdatedAt > 0)
                SheetContent.Children.Add(ReadonlyRow("最近更新",
                    DateTimeOffset.FromUnixTimeMilliseconds(step.UpdatedAt).LocalDateTime
                        .ToString("yyyy-MM-dd HH:mm"),
                    MutedL, MutedD));

            AddStepFacts(step);

            // ---- 先给"接着做"，这是一眼看不出选项时最想要的那个 ----
            var reopen = SheetButton("重新打开", PurpleBgL, PurpleFgL, PurpleBgD, PurpleFgD);
            reopen.Clicked += async (_, _) =>
            {
                await HideSheetAsync();
                await ReopenStepAsync(goal, step);
                await ReloadAsync();
                StatusLabel.Text = blocked ? "已解除阻塞，接着做。" : "已重新打开。";
            };
            SheetContent.Children.Add(reopen);

            var change = SheetButton("改状态", BlueBgL, BlueFgL, BlueBgD, BlueFgD);
            change.Clicked += async (_, _) =>
            {
                await HideSheetAsync();
                await ChangeStepStatusAsync(goal, step);
            };
            SheetContent.Children.Add(change);

            var editReason = SheetButton(blocked ? "改阻塞原因" : "改放弃原因",
                GrayBgL, GrayFgL, GrayBgD, GrayFgD);
            editReason.Clicked += async (_, _) =>
            {
                string? next = await DisplayPromptAsync(
                    blocked ? "阻塞原因" : "放弃原因",
                    blocked ? "卡在哪？" : "为什么放弃？",
                    "确定", "取消", maxLength: 60, initialValue: step.Reason);
                if (string.IsNullOrWhiteSpace(next)) return;

                step.Reason = next.Trim();
                TouchStep(step);
                await _goalSteps.UpdateAsync(step);
                _ = _goalStepSync.SyncAsync();

                // 就地重开一次，让人看见改完之后的样子（不然只能靠记忆确认）
                await HideSheetAsync();
                await OpenStuckSheetAsync(goal, step);
            };
            SheetContent.Children.Add(editReason);

            var del = SheetButton("删除小项", RedBgL, RedFgL, RedBgD, RedFgD);
            del.Clicked += async (_, _) =>
            {
                await HideSheetAsync();
                await DeleteStepAsync(goal, step);
            };
            SheetContent.Children.Add(del);

            await ShowSheetAsync();
        }

        /// <summary>
        /// 实际 / 预计 / 截止 / 事情片 / 成果 —— 完成面板和阻塞面板共用的后半段。
        /// 三个面板各写一遍的话，改一处颜色就得记得改三处。
        /// </summary>
        private void AddStepFacts(LocalGoalStep step)
        {
            int actual = _stepActualMin.TryGetValue(step.Id, out int a) ? a : 0;
            SheetContent.Children.Add(ReadonlyRow("实际", Hours(actual),
                actual > 0 ? GreenFgL : MutedL,
                actual > 0 ? GreenFgD : MutedD));

            if (step.EstimateMin > 0)
                SheetContent.Children.Add(ReadonlyRow("预计", Hours(step.EstimateMin)));

            if (!string.IsNullOrWhiteSpace(step.DefinitionOfDone))
                SheetContent.Children.Add(ReadonlyRow("验收", step.DefinitionOfDone));

            if (step.Deadline > 0)
                SheetContent.Children.Add(ReadonlyRow("截止",
                    DateTimeOffset.FromUnixTimeMilliseconds(step.Deadline).LocalDateTime
                        .ToString("yyyy-MM-dd")));

            string pieceName = _settings.DisplayName(Pieces.Canonical(step.PieceCode));
            SheetContent.Children.Add(ReadonlyRow("事情片",
                string.IsNullOrEmpty(pieceName) ? "未设" : pieceName));

            // 成果：有链接就做成可点的一行；没有就直说"没记"——
            // 留白会让人以为界面没加载出来。
            if (string.IsNullOrEmpty(step.ArtifactUri))
            {
                SheetContent.Children.Add(ReadonlyRow("成果", "没有记录链接", MutedL, MutedD));
                return;
            }

            var openArtifact = SheetButton("📄 打开成果", GreenBgL, GreenFgL, GreenBgD, GreenFgD);
            openArtifact.Clicked += async (_, _) => await OpenArtifactAsync(step.ArtifactUri);
            SheetContent.Children.Add(openArtifact);
        }

        /// <summary>
        /// 留 / 改成果链接（完成之后补也来得及）。留空 = 清掉。
        /// 只改数据不关面板：调用方决定要不要重开一次让人看结果。
        /// </summary>
        private async Task EditArtifactAsync(LocalGoalStep step)
        {
            string? uri = await DisplayPromptAsync(
                string.IsNullOrEmpty(step.ArtifactUri) ? "留成果链接" : "改成果链接",
                "笔记 / 文件的地址（obsidian:// …）。留空 = 清掉。",
                "保存", "取消",
                maxLength: 500,
                initialValue: step.ArtifactUri);

            if (uri is null) return;   // 取消：不动

            uri = uri.Trim();
            if (uri == step.ArtifactUri) return;

            step.ArtifactUri = uri;
            TouchStep(step);
            await _goalSteps.UpdateAsync(step);
            _ = _goalStepSync.SyncAsync();

            StatusLabel.Text = uri.Length == 0 ? "成果链接已清掉。" : "成果链接已保存。";
        }

        /// <summary>
        /// 跳到成果所在的笔记/文件（obsidian:// 之类），和想法库的「📄 成果」一个口径：
        /// 打不开（没装 app / URI 失效 / 平台不认这个 scheme）就把链接复制到剪贴板，
        /// 提示一句就完事，不弹错误框 —— 这条链路坏掉是常事，不该变成一次报错。
        /// </summary>
        private async Task OpenArtifactAsync(string? uri)
        {
            uri = (uri ?? string.Empty).Trim();
            if (uri.Length == 0)
            {
                StatusLabel.Text = "还没有成果链接 —— 先在「成果」里填一个。";
                return;
            }

            bool opened = false;
            try { opened = await Launcher.TryOpenAsync(uri); }
            catch { /* URI 格式坏 / 平台不认：按"没打开"处理，走复制兜底 */ }

            if (opened) return;

            await Clipboard.SetTextAsync(uri);
            StatusLabel.Text = "没能直接打开，链接已复制 —— 粘到浏览器或 Obsidian 里。";
        }

        /// <summary>
        /// 重新打开：改回「进行中」，并把聚点挪回这条（同目标其他进行中自动退回待办）。
        /// 完成 / 阻塞 / 放弃三个面板共用 —— 原来是复制粘贴的，一处改了另两处会漏。
        /// </summary>
        private async Task ReopenStepAsync(LocalGoal goal, LocalGoalStep step)
        {
            step.Status = 1;
            step.CompletedAt = 0;
            TouchStep(step);
            await _goalSteps.UpdateAsync(step);

            // R29 双向同步：小项收早了重新打开，来源想法的「已落实」跟着撤 ——
            // 不然想法库里显示做完了，目标页这摊又开了，两边对不上。
            await UnmarkSourceIdeaDoneAsync(step.SourceIdeaId);

            foreach (var other in _items.SelectMany(x => x.Steps)
                         .Where(s => s.GoalId == goal.Id && s.Id != step.Id && s.Status == 1))
            {
                other.Status = 0;
                TouchStep(other);
                await _goalSteps.UpdateAsync(other);
            }

            goal.CurrentStepId = step.Id;
            TouchGoal(goal);
            await _goals.UpdateAsync(goal);

            _ = _goalStepSync.SyncAsync();
            _ = _goalSync.SyncAsync();
        }

        /// <summary>删除小项：确认 → 软删 → 若它是当前小项就清掉聚点。三个面板共用。</summary>
        private async Task DeleteStepAsync(LocalGoal goal, LocalGoalStep step)
        {
            bool ok = await DisplayAlert("删除小项",
                "删除「" + Shorten(step.Title, 20) + "」？记录软删并同步，表格里消失。",
                "删除", "取消");
            if (!ok) return;

            step.Deleted = true;
            TouchStep(step);
            await _goalSteps.UpdateAsync(step);
            _ = _goalStepSync.SyncAsync();

            if (goal.CurrentStepId == step.Id)
            {
                goal.CurrentStepId = string.Empty;
                TouchGoal(goal);
                await _goals.UpdateAsync(goal);
                _ = _goalSync.SyncAsync();
            }

            await ReloadAsync();
        }

        /// <summary>只读的「标签 + 值」一行，标签列宽和 SheetFieldRow 对齐（52）。</summary>
        private static Grid ReadonlyRow(string label, string value,
            string fgL = TextL, string fgD = TextD)
        {
            var grid = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(52)),
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                },
                ColumnSpacing = 8,
            };

            var l = new Label { Text = label, FontSize = 11, VerticalOptions = LayoutOptions.Start };
            l.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb(MutedL), Color.FromArgb(MutedD));

            var v = new Label
            {
                Text = value,
                FontSize = 12,
                LineBreakMode = LineBreakMode.WordWrap,
                VerticalOptions = LayoutOptions.Start,
            };
            v.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb(fgL), Color.FromArgb(fgD));

            grid.Add(l, 0);
            grid.Add(v, 1);
            return grid;
        }

        /// <summary>
        /// 计时设置面板：只负责「选模式 + 分钟 + 开始」。
        /// 开始之后这个面板就关掉 —— 倒计时、暂停、结束全部在通知栏，
        /// 页面上不再留一块随时被挡住、点不到的计时 UI。
        /// </summary>
        private async Task OpenTimerSheetAsync(LocalGoal goal, LocalGoalStep step,
            PomodoroMode mode = PomodoroMode.Countdown)
        {
            if (PomodoroState.Running)
            {
                StatusLabel.Text = "已经有一个番茄钟在跑，暂停 / 结束在通知栏。";
                return;
            }

            SheetTitle.Text = "计时 · " + Shorten(step.Title, 16);
            SheetContent.Children.Clear();
            _sheetSaves.Clear();

            var modes = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                },
                ColumnSpacing = 8,
            };
            var countdown = SheetButton("倒计时", BlueBgL, BlueFgL, BlueBgD, BlueFgD);
            var stopwatch = SheetButton("正计时", GrayBgL, GrayFgL, GrayBgD, GrayFgD);
            if (mode == PomodoroMode.Stopwatch)
            {
                countdown.BackgroundColor = Color.FromArgb(GrayBgL);
                countdown.SetAppThemeColor(Button.TextColorProperty,
                    Color.FromArgb(GrayFgL), Color.FromArgb(GrayFgD));
                stopwatch.BackgroundColor = Color.FromArgb(BlueBgL);
                stopwatch.SetAppThemeColor(Button.TextColorProperty,
                    Color.FromArgb(BlueFgL), Color.FromArgb(BlueFgD));
            }
            countdown.Clicked += async (_, _) => await OpenTimerSheetAsync(goal, step, PomodoroMode.Countdown);
            stopwatch.Clicked += async (_, _) => await OpenTimerSheetAsync(goal, step, PomodoroMode.Stopwatch);
            modes.Add(countdown, 0);
            modes.Add(stopwatch, 1);
            SheetContent.Children.Add(modes);

            var minutes = new Entry
            {
                Text = step.EstimateMin > 0 ? step.EstimateMin.ToString() : "25",
                Placeholder = "分钟",
                Keyboard = Keyboard.Numeric,
                FontSize = 13,
                HeightRequest = 40,
                IsVisible = mode == PomodoroMode.Countdown,
            };
            var minutesRow = SheetFieldRow("分钟", minutes);
            minutesRow.IsVisible = mode == PomodoroMode.Countdown;
            SheetContent.Children.Add(minutesRow);

            var hint = new Label
            {
                Text = mode == PomodoroMode.Countdown
                    ? "开始后通知栏显示倒计时，暂停 / 结束都在那里。结束自动记入时间块。"
                    : "正计时没有终点，结束（通知栏）时按实际时长记入。",
                FontSize = 11,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            ThemeLabel(hint, MutedL, MutedD);
            SheetContent.Children.Add(hint);

            var start = SheetButton("开始", BlueBgL, "#FFFFFF", BlueBgD, BlueFgD);
            start.FontSize = 14;
            start.HeightRequest = 44;
            start.Clicked += async (_, _) =>
            {
                int planned = 0;
                if (mode == PomodoroMode.Countdown)
                {
                    if (!int.TryParse((minutes.Text ?? string.Empty).Trim(), out planned) || planned <= 0)
                    {
                        StatusLabel.Text = "先填分钟数。";
                        return;
                    }
                }

                string piece = Pieces.Canonical(step.PieceCode);
                if (string.IsNullOrEmpty(piece)) piece = "work";

                await HideSheetAsync();

                PomodoroState.Start(
                    piece,
                    string.Empty,
                    planned,
                    mode,
                    goal.Id,
                    step.Id,
                    step.Title);

#if ANDROID
                Platforms.Android.PomodoroServiceHelper.StartService();
#endif
                StatusLabel.Text = "计时已开始，倒计时和暂停 / 结束在通知栏。";
            };
            SheetContent.Children.Add(start);

            var cancel = SheetButton("取消", GrayBgL, GrayFgL, GrayBgD, GrayFgD);
            cancel.Clicked += async (_, _) => await HideSheetAsync();
            SheetContent.Children.Add(cancel);

            await ShowSheetAsync();
        }

        private async Task ShowSheetAsync()
        {
            // 面板最高占屏幕 82%：上面留一截，让人看得出这是浮在页面上的一层。
            // 用屏幕高度算而不是写死像素 —— 小屏（720×1280）写死 420 + 长标题照样顶出屏幕。
            // 扣掉的 56 = 抓手 4 + 行距 8 + 面板上下内边距 28 + 一点余量，
            // 保证「抓手 + 滚动区」加起来不超过这个上限。
            // 超过上限就在面板内部滚：标题也在滚动区里，所以再长的名字都不会被裁在屏幕外。
            double screen = Height > 0 ? Height : 800;
            double cardMax = Math.Max(300, screen * 0.82);
            SheetScroll.MaximumHeightRequest = Math.Max(240, cardMax - 56);
            // 再给面板本身兜一道：万一某些机型上 ScrollView 的 max 没被尊重，
            // 面板也不会顶出屏幕（内容仍可滚，只是外面这层框先卡住）。
            SheetCard.MaximumHeightRequest = cardMax;

            SheetHost.IsVisible = true;
            SheetHost.Opacity = 0;
            SheetCard.TranslationY = 280;

            // 每次打开都从顶部开始：上一次滑到一半的位置留着，新内容会一进来就停在中间
            _ = SheetScroll.ScrollToAsync(0, 0, false);

            await Task.WhenAll(
                SheetHost.FadeTo(1, 120, Easing.CubicOut),
                SheetCard.TranslateTo(0, 0, 190, Easing.CubicOut));
        }

        private async Task HideSheetAsync()
        {
            // 面板里改了一半的字段先落盘：Entry 被隐藏时 Unfocused 不一定触发
            foreach (var save in _sheetSaves)
            {
                try { await save(); } catch { }
            }
            _sheetSaves.Clear();

            try
            {
                await Task.WhenAll(
                    SheetHost.FadeTo(0, 110, Easing.CubicIn),
                    SheetCard.TranslateTo(0, 280, 150, Easing.CubicIn));
            }
            catch { }

            SheetHost.IsVisible = false;
            SheetContent.Children.Clear();
        }

        private void OnSheetBackdropTapped(object? sender, TappedEventArgs e)
        {
            _ = HideSheetAsync();
        }

        /// <summary>面板内部的点击不能穿到遮罩上去（否则点输入框就把面板关了）。</summary>
        private void OnSheetCardTapped(object? sender, TappedEventArgs e)
        {
        }

        private static Label SheetSection(string text)
        {
            var l = new Label
            {
                Text = text,
                FontSize = 10,
                Margin = new Thickness(0, 6, 0, 0),
            };
            l.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb(MutedL), Color.FromArgb(MutedD));
            return l;
        }

        /// <summary>「标签 + 控件」一行：标签固定 52，控件吃满剩余宽度。</summary>
        private static Grid SheetFieldRow(string label, View control)
        {
            var grid = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(52)),
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                },
                ColumnSpacing = 8,
            };

            var l = new Label
            {
                Text = label,
                FontSize = 11,
                VerticalOptions = LayoutOptions.Center,
            };
            l.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb(MutedL), Color.FromArgb(MutedD));

            grid.Add(l, 0);
            grid.Add(control, 1);
            return grid;
        }

        private static Button SheetButton(string text, string bgL, string fgL, string bgD, string fgD)
        {
            var b = new Button
            {
                Text = text,
                FontSize = 13,
                HeightRequest = 40,
                CornerRadius = 10,
            };
            b.SetAppThemeColor(Button.BackgroundColorProperty,
                Color.FromArgb(bgL), Color.FromArgb(bgD));
            b.SetAppThemeColor(Button.TextColorProperty,
                Color.FromArgb(fgL), Color.FromArgb(fgD));
            return b;
        }

        // ============================================================
        // 状态流转
        // ============================================================

        /// <summary>改状态入口：弹选择列表；阻塞/放弃必填原因；完成时可选录成果链接。</summary>
        private async Task ChangeStepStatusAsync(LocalGoal goal, LocalGoalStep step)
        {
            string? pick = await DisplayActionSheet("改状态 · " + Shorten(step.Title, 14), "取消", null,
                "待办", "进行中", "阻塞", "完成", "放弃");
            if (string.IsNullOrEmpty(pick) || pick == "取消") return;

            // R29 双向同步：从「完成」改去别的状态，来源想法的「已落实」要跟着撤
            bool wasDone = step.Status == 2;

            switch (pick)
            {
                case "待办":
                    step.Status = 0;
                    step.Reason = string.Empty;
                    step.CompletedAt = 0;
                    break;

                case "进行中":
                    step.Status = 1;
                    step.CompletedAt = 0;
                    foreach (var other in _items.SelectMany(x => x.Steps)
                                 .Where(s => s.GoalId == goal.Id && s.Id != step.Id && s.Status == 1))
                    {
                        other.Status = 0;
                        TouchStep(other);
                        await _goalSteps.UpdateAsync(other);
                    }
                    goal.CurrentStepId = step.Id;
                    TouchGoal(goal);
                    await _goals.UpdateAsync(goal);
                    _ = _goalSync.SyncAsync();
                    break;

                case "阻塞":
                    string? reason = await DisplayPromptAsync("阻塞原因", "卡在哪？（必填）",
                        "确定", "取消", maxLength: 60,
                        initialValue: step.Status == 4 ? step.Reason : string.Empty);
                    if (string.IsNullOrWhiteSpace(reason))
                    {
                        StatusLabel.Text = "转阻塞必须填原因。";
                        return;
                    }
                    step.Status = 4;
                    step.Reason = reason.Trim();
                    break;

                case "完成":
                    string? link = await DisplayPromptAsync("成果链接",
                        "成果的 URI（可留空，以后在 ⋯ 里补）",
                        "确定", "跳过", maxLength: 500, initialValue: step.ArtifactUri);
                    step.Status = 2;
                    step.CompletedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    if (!string.IsNullOrWhiteSpace(link)) step.ArtifactUri = link.Trim();

                    // 小项是从想法转来的 → 源头那条想法同步标成「已落实」
                    await MarkSourceIdeaDoneAsync(step.SourceIdeaId);

                    if (goal.CurrentStepId == step.Id)
                    {
                        goal.CurrentStepId = string.Empty;
                        TouchGoal(goal);
                        await _goals.UpdateAsync(goal);
                        _ = _goalSync.SyncAsync();
                    }
                    break;

                case "放弃":
                    string? giveUp = await DisplayPromptAsync("放弃原因", "为什么放弃？（必填）",
                        "确定", "取消", maxLength: 60);
                    if (string.IsNullOrWhiteSpace(giveUp))
                    {
                        StatusLabel.Text = "放弃必须填原因。";
                        return;
                    }
                    step.Status = 3;
                    step.Reason = giveUp.Trim();
                    if (goal.CurrentStepId == step.Id)
                    {
                        goal.CurrentStepId = string.Empty;
                        TouchGoal(goal);
                        await _goals.UpdateAsync(goal);
                        _ = _goalSync.SyncAsync();
                    }
                    break;
            }

            // R29 双向同步：离开完成态（重新打开的另一种路）→ 撤来源想法的已落实
            if (wasDone && step.Status != 2)
                await UnmarkSourceIdeaDoneAsync(step.SourceIdeaId);

            TouchStep(step);
            await _goalSteps.UpdateAsync(step);
            _ = _goalStepSync.SyncAsync();
            await ReloadAsync();
        }

        private View BuildGoalActions(LocalGoal goal)
        {
            var row = new HorizontalStackLayout { Spacing = 6 };

            var current = SmallButton(goal.IsCurrent ? "当前目标" : "设为当前", GrayBgL, GrayFgL, GrayBgD, GrayFgD);
            current.IsEnabled = !goal.IsCurrent;
            current.Clicked += async (_, _) => await SetCurrentGoalAsync(goal);
            row.Children.Add(current);

            var pause = SmallButton(goal.Status == 1 ? "恢复" : "暂停", GrayBgL, GrayFgL, GrayBgD, GrayFgD);
            pause.Clicked += async (_, _) =>
            {
                goal.Status = goal.Status == 1 ? 0 : 1;
                if (goal.Status != 0) goal.IsCurrent = false;
                TouchGoal(goal);
                await _goals.UpdateAsync(goal);
                _ = _goalSync.SyncAsync();
                await ReloadAsync();
            };
            row.Children.Add(pause);

            var complete = SmallButton("完成目标", GreenBgL, GreenFgL, GreenBgD, GreenFgD);
            complete.Clicked += async (_, _) =>
            {
                goal.Status = 2;
                goal.IsCurrent = false;
                TouchGoal(goal);
                await _goals.UpdateAsync(goal);

                // 目标是从想法转来的 → 源头同步标成「已落实」
                await MarkSourceIdeaDoneAsync(goal.SourceIdeaId);

                _ = _goalSync.SyncAsync();
                await ReloadAsync();
            };
            row.Children.Add(complete);

            var wrap = new VerticalStackLayout { Spacing = 6 };
            wrap.Children.Add(row);

            var review = SmallButton("AI 复盘 / 下一阶段", BlueBgL, BlueFgL, BlueBgD, BlueFgD);
            review.FontSize = 10;
            review.HeightRequest = 30;
            review.HorizontalOptions = LayoutOptions.Start;
            review.Clicked += async (_, _) => await OpenReviewSheetAsync(goal);
            wrap.Children.Add(review);

            return wrap;
        }

        // ============================================================
        // AI 复盘 / 下一阶段：先展示建议，用户确认后才追加步骤
        // ============================================================

        private async Task OpenReviewSheetAsync(LocalGoal goal)
        {
            if (_reviewBusy) return;
            _reviewBusy = true;

            SheetTitle.Text = "AI 复盘 · " + Shorten(goal.Title, 16);
            SheetContent.Children.Clear();
            _sheetSaves.Clear();
            SheetContent.Children.Add(new ActivityIndicator
            {
                IsRunning = true,
                Color = Color.FromArgb(BlueFgL),
                HorizontalOptions = LayoutOptions.Center,
                Margin = new Thickness(0, 18),
            });
            SheetContent.Children.Add(new Label
            {
                Text = "正在读取步骤状态与最近时间块…",
                FontSize = 12,
                HorizontalTextAlignment = TextAlignment.Center,
            });

            try
            {
                await ShowSheetAsync();
                var result = await _ai.ReviewGoalAsync(goal.Id);
                if (!SheetHost.IsVisible) return;

                if (!result.Ok)
                {
                    ShowReviewError(result.Message);
                    return;
                }

                ShowReviewResult(goal, result);
            }
            catch (Exception ex)
            {
                if (SheetHost.IsVisible) ShowReviewError(ex.Message);
            }
            finally
            {
                _reviewBusy = false;
            }
        }

        private void ShowReviewError(string message)
        {
            SheetTitle.Text = "这次没复盘出来";
            SheetContent.Children.Clear();
            SheetContent.Children.Add(SheetSection(
                string.IsNullOrWhiteSpace(message) ? "可以稍后再试。" : message));
            var close = SheetButton("关闭", GrayBgL, GrayFgL, GrayBgD, GrayFgD);
            close.Clicked += async (_, _) => await HideSheetAsync();
            SheetContent.Children.Add(close);
        }

        private void ShowReviewResult(LocalGoal goal, AiGoalReviewResult result)
        {
            SheetTitle.Text = "AI 复盘 · " + Shorten(goal.Title, 16);
            SheetContent.Children.Clear();
            _sheetSaves.Clear();

            SheetContent.Children.Add(SheetSection("本次复盘"));
            var summary = new Label
            {
                Text = result.Summary,
                FontSize = 12,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            ThemeLabel(summary, TextL, TextD);
            SheetContent.Children.Add(summary);

            if (result.Advice.Count > 0)
            {
                SheetContent.Children.Add(SheetSection("具体建议"));
                foreach (string line in result.Advice)
                {
                    var advice = new Label
                    {
                        Text = "· " + line,
                        FontSize = 12,
                        LineBreakMode = LineBreakMode.WordWrap,
                    };
                    ThemeLabel(advice, TextL, TextD);
                    SheetContent.Children.Add(advice);
                }
            }

            if (result.NextSteps.Count == 0 || string.IsNullOrWhiteSpace(result.NextPhaseTitle))
            {
                SheetContent.Children.Add(SheetSection("本次不建议开启下一阶段"));
                var close = SheetButton("关闭，不改目标", GrayBgL, GrayFgL, GrayBgD, GrayFgD);
                close.Clicked += async (_, _) => await HideSheetAsync();
                SheetContent.Children.Add(close);
                return;
            }

            SheetContent.Children.Add(SheetSection("下一阶段草案"));

            var phaseTitle = new Entry
            {
                Text = result.NextPhaseTitle,
                Placeholder = "下一阶段名称",
                MaxLength = 40,
                FontSize = 12,
                HeightRequest = 38,
            };
            SheetContent.Children.Add(SheetFieldRow("阶段", phaseTitle));

            var stepControls = result.NextSteps
                .Take(4)
                .Select(NewReviewStepControls)
                .ToList();
            if (stepControls.Count == 0)
                stepControls.Add(NewReviewStepControls(new AiGoalStepDraft()));

            var stepsHost = new VerticalStackLayout { Spacing = 8 };
            SheetContent.Children.Add(stepsHost);

            void RenderSteps()
            {
                stepsHost.Children.Clear();
                for (int i = 0; i < stepControls.Count; i++)
                {
                    var control = stepControls[i];
                    int index = i;

                    var remove = SmallButton("删除", RedBgL, RedFgL, RedBgD, RedFgD);
                    remove.IsVisible = stepControls.Count > 1;
                    remove.Clicked += (_, _) =>
                    {
                        if (stepControls.Count <= 1) return;
                        stepControls.Remove(control);
                        RenderSteps();
                    };

                    var head = new Grid
                    {
                        ColumnDefinitions =
                        {
                            new ColumnDefinition(GridLength.Star),
                            new ColumnDefinition(GridLength.Auto),
                        },
                    };
                    var heading = new Label
                    {
                        Text = $"步骤 {index + 1}",
                        FontSize = 10,
                        FontAttributes = FontAttributes.Bold,
                    };
                    ThemeLabel(heading, MutedL, MutedD);
                    head.Add(heading, 0);
                    head.Add(remove, 1);

                    var box = new Border
                    {
                        StrokeThickness = 1,
                        Padding = new Thickness(8, 6),
                        Content = new VerticalStackLayout
                        {
                            Spacing = 6,
                            Children =
                            {
                                head,
                                SheetFieldRow("名称", control.Title),
                                SheetFieldRow("事情片", control.Piece),
                                SheetFieldRow("预计", control.Minutes),
                                SheetFieldRow("验收", control.DefinitionOfDone),
                            },
                        },
                    };
                    box.SetAppThemeColor(Border.StrokeProperty,
                        Color.FromArgb(StrokeL), Color.FromArgb(StrokeD));
                    box.SetAppThemeColor(Border.BackgroundColorProperty,
                        Color.FromArgb(FoldBgL), Color.FromArgb(FoldBgD));
                    stepsHost.Children.Add(box);
                }

                var add = SmallButton("＋ 添加步骤", GreenBgL, GreenFgL, GreenBgD, GreenFgD);
                add.IsEnabled = stepControls.Count < 6;
                add.HorizontalOptions = LayoutOptions.Start;
                add.Clicked += (_, _) =>
                {
                    if (stepControls.Count >= 6) return;
                    stepControls.Add(NewReviewStepControls(new AiGoalStepDraft()));
                    RenderSteps();
                };
                stepsHost.Children.Add(add);
            }
            RenderSteps();

            var validation = new Label
            {
                Text = string.Empty,
                FontSize = 11,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            validation.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb(RedFgL), Color.FromArgb(RedFgD));
            SheetContent.Children.Add(validation);

            var apply = SheetButton("采用下一阶段", BlueBgL, "#FFFFFF", BlueBgD, BlueFgD);
            apply.Clicked += async (_, _) =>
            {
                var phase = ReadReviewPhase(phaseTitle, stepControls, out string error);
                if (phase is null)
                {
                    validation.Text = error;
                    return;
                }

                var applied = await ApplyNextPhaseAsync(goal, phase.Title, phase.Steps);
                if (!applied.Ok)
                {
                    validation.Text = applied.Error;
                    return;
                }

                await HideSheetAsync();
                StatusLabel.Text = $"已追加阶段「{phase.Title}」，共 {phase.Steps.Count} 个步骤。";
            };
            SheetContent.Children.Add(apply);

            var keep = SheetButton("关闭，不改目标", GrayBgL, GrayFgL, GrayBgD, GrayFgD);
            keep.Clicked += async (_, _) => await HideSheetAsync();
            SheetContent.Children.Add(keep);
        }

        private ReviewStepControls NewReviewStepControls(AiGoalStepDraft step)
        {
            string canonical = Pieces.Canonical(step.PieceCode);
            var picker = new Picker
            {
                FontSize = 12,
                HeightRequest = 38,
            };
            int selected = 0;
            for (int i = 0; i < Pieces.All.Count; i++)
            {
                picker.Items.Add(_settings.DisplayName(Pieces.All[i].Code));
                if (string.Equals(Pieces.All[i].Code, canonical, StringComparison.Ordinal))
                    selected = i;
            }
            picker.SelectedIndex = selected;

            return new ReviewStepControls
            {
                Title = new Entry
                {
                    Text = step.Title,
                    Placeholder = "步骤名称",
                    MaxLength = 120,
                    FontSize = 12,
                    HeightRequest = 38,
                },
                Piece = picker,
                Minutes = new Entry
                {
                    Text = step.EstimateMin > 0 ? step.EstimateMin.ToString() : "30",
                    Placeholder = "分钟",
                    Keyboard = Keyboard.Numeric,
                    MaxLength = 4,
                    FontSize = 12,
                    HeightRequest = 38,
                },
                DefinitionOfDone = new Editor
                {
                    Text = step.DefinitionOfDone,
                    Placeholder = "完成后能看到或检查的结果",
                    MaxLength = 500,
                    FontSize = 12,
                    HeightRequest = 62,
                },
            };
        }

        private sealed record ReviewPhaseDraft(string Title, List<AiGoalStepDraft> Steps);

        private ReviewPhaseDraft? ReadReviewPhase(
            Entry phaseTitle,
            IReadOnlyList<ReviewStepControls> controls,
            out string error)
        {
            error = string.Empty;
            string title = (phaseTitle.Text ?? string.Empty).Trim();
            if (title.Length == 0)
            {
                error = "下一阶段名称不能为空。";
                return null;
            }

            var steps = new List<AiGoalStepDraft>();
            foreach (var control in controls)
            {
                string stepTitle = (control.Title.Text ?? string.Empty).Trim();
                string doneWhen = (control.DefinitionOfDone.Text ?? string.Empty).Trim();
                string minuteText = (control.Minutes.Text ?? string.Empty).Trim();
                if (stepTitle.Length == 0 && doneWhen.Length == 0 && minuteText.Length == 0) continue;

                if (stepTitle.Length == 0)
                {
                    error = "步骤名称不能为空。";
                    return null;
                }
                if (doneWhen.Length == 0)
                {
                    error = "每个步骤都要写一条可检查的完成标准。";
                    return null;
                }
                if (!int.TryParse(minuteText, out int minutes) || minutes < 5 || minutes > 1440)
                {
                    error = "步骤预计时间需要填 5~1440 分钟。";
                    return null;
                }

                int pieceIndex = control.Piece.SelectedIndex;
                string piece = pieceIndex >= 0 && pieceIndex < Pieces.All.Count
                    ? Pieces.All[pieceIndex].Code
                    : "work";
                steps.Add(new AiGoalStepDraft
                {
                    Title = stepTitle,
                    PieceCode = piece,
                    EstimateMin = minutes,
                    DefinitionOfDone = doneWhen,
                });
            }

            if (steps.Count == 0)
            {
                error = "至少保留一个步骤。";
                return null;
            }

            return new ReviewPhaseDraft(title, steps);
        }

        private async Task<(bool Ok, string Error)> ApplyNextPhaseAsync(
            LocalGoal goal,
            string phaseTitle,
            IReadOnlyList<AiGoalStepDraft> drafts)
        {
            try
            {
                var existing = (await _goalSteps.GetAllAsync())
                    .Where(s => !s.Deleted && s.GoalId == goal.Id)
                    .ToList();

                int nextPhase = existing.Count == 0
                    ? 1
                    : Math.Max(1, existing.Max(s => s.Phase)) + 1;
                int maxSort = existing.Count == 0 ? 0 : existing.Max(s => s.SortOrder);
                bool hasActive = existing.Any(s => s.Status == 1);
                bool hasLiveCurrent = !string.IsNullOrEmpty(goal.CurrentStepId)
                    && existing.Any(s => s.Id == goal.CurrentStepId
                        && s.Status is 0 or 1 or 4);
                bool assignCurrent = !hasLiveCurrent && !hasActive;

                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                string firstId = string.Empty;
                for (int i = 0; i < drafts.Count; i++)
                {
                    var source = drafts[i];
                    var step = new LocalGoalStep
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        GoalId = goal.Id,
                        Title = source.Title,
                        Status = assignCurrent && i == 0 ? 1 : 0,
                        PieceCode = Pieces.Canonical(source.PieceCode),
                        EstimateMin = source.EstimateMin,
                        DefinitionOfDone = source.DefinitionOfDone,
                        Phase = nextPhase,
                        SourceIdeaId = string.Empty,
                        SortOrder = maxSort + (i + 1) * 10,
                        CreatedAt = now,
                        UpdatedAt = now,
                        Deleted = false,
                        Synced = false,
                        SyncedAt = 0,
                    };
                    if (i == 0) firstId = step.Id;
                    await _goalSteps.InsertAsync(step);
                }

                if (assignCurrent)
                {
                    goal.CurrentStepId = firstId;
                    goal.NextStep = drafts[0].Title;
                }

                var phases = GoalPlanJson.ParsePhases(goal.PhasePlanJson);
                while (phases.Count < nextPhase)
                    phases.Add($"阶段 {phases.Count + 1}");
                phases[nextPhase - 1] = phaseTitle;
                goal.PhasePlanJson = GoalPlanJson.SerializePhases(phases);

                TouchGoal(goal);
                await _goals.UpdateAsync(goal);
                _ = _goalStepSync.SyncAsync();
                _ = _goalSync.SyncAsync();
                await ReloadAsync();
                return (true, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, "写入失败：" + ex.Message);
            }
        }

        // ============================================================
        // 计时结束 → 刷新「实际 X 分」
        // ============================================================

        private void OnPomodoroFinished(int minutes)
        {
            Dispatcher.Dispatch(async () =>
            {
                StatusLabel.Text = $"番茄钟结束，已记入 {minutes} 分钟。";
                await ReloadAsync();
            });
        }

        // ============================================================
        // 小工具
        // ============================================================

        private static Label HeaderLabel(string text)
        {
            var l = new Label
            {
                Text = text,
                FontSize = 10,
            };
            l.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb(MutedL), Color.FromArgb(MutedD));
            return l;
        }

        /// <summary>
        /// 三列宽度：名称吃剩余（*），状态给 1.1 倍权重（"实际 30/预计 25 分"要放得下），
        /// 操作固定 40（只有一个 ⋯）。全部用屏宽分配，不再有 660px 的固定表宽。
        /// </summary>
        private static Grid StepGrid(View title, View status, View actions)
        {
            var grid = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(1.1, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(40)),
                },
                ColumnSpacing = 6,
                Padding = new Thickness(8, 5),
            };
            grid.Add(title, 0);
            grid.Add(status, 1);
            grid.Add(actions, 2);
            return grid;
        }

        private async Task SetCurrentGoalAsync(LocalGoal goal)
        {
            var all = await _goals.GetByRangeAsync(0, long.MaxValue);
            foreach (var item in all)
            {
                bool on = item.Id == goal.Id;
                if (item.IsCurrent == on) continue;
                item.IsCurrent = on;
                TouchGoal(item);
                await _goals.UpdateAsync(item);
            }
            _ = _goalSync.SyncAsync();
            await ReloadAsync();
        }

        private static void TouchGoal(LocalGoal goal)
        {
            goal.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            goal.Synced = false;
        }

        private static void TouchStep(LocalGoalStep step)
        {
            step.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            step.Synced = false;
        }

        /// <summary>
        /// 这条小项 / 目标是从想法转过来的话，把那条想法标成「已落实」。
        ///
        /// 为什么必须写回去：想法库是源头，转过去做完之后源头还挂着"没落实"，
        /// 下次翻想法库会以为自己什么都没做成 —— 事实正好相反。
        ///
        /// 只单向写：取消完成 / 重新打开都不回滚。想法价值已经兑现过一次，
        /// 回滚等于抹掉"我确实做过"这条事实。
        /// </summary>
        private async Task MarkSourceIdeaDoneAsync(string ideaId)
        {
            if (string.IsNullOrEmpty(ideaId)) return;

            try
            {
                var idea = await _ideas.FindAsync(ideaId);
                if (idea is null || idea.Deleted || idea.Done) return;

                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                idea.Done = true;
                idea.DoneAt = now;
                idea.UpdatedAt = now;
                idea.Synced = false;
                await _ideas.UpdateAsync(idea);

                _ = _ideaSync.SyncAsync();
            }
            catch
            {
                // 想法库是旁路：写不进去也不能让"完成小项"这个动作失败
            }
        }

        /// <summary>
        /// R29 双向同步的另一半：小项离开完成态（重新打开 / 改状态）→
        /// 撤掉来源想法的「已落实」。只在它确实标着落实时才动 ——
        /// 手动补标的落实不归小项管，误撤比漏撤更招人烦……但没法区分来源，
        /// 语义上"小项没完成、想法却落实了"就是矛盾，以小项为准。
        /// </summary>
        private async Task UnmarkSourceIdeaDoneAsync(string ideaId)
        {
            if (string.IsNullOrEmpty(ideaId)) return;

            try
            {
                var idea = await _ideas.FindAsync(ideaId);
                if (idea is null || idea.Deleted || !idea.Done) return;

                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                idea.Done = false;
                idea.DoneAt = 0;
                idea.UpdatedAt = now;
                idea.Synced = false;
                await _ideas.UpdateAsync(idea);

                _ = _ideaSync.SyncAsync();
            }
            catch
            {
                // 同上：旁路失败不拖累目标页的动作
            }
        }

        private static void ThemeLabel(Label label, string colorL, string colorD)
        {
            label.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb(colorL), Color.FromArgb(colorD));
        }

        private static Label Pill(string text, string bgL, string fgL, string bgD, string fgD)
        {
            var p = new Label
            {
                Text = text,
                FontSize = 10,
                Padding = new Thickness(6, 2),
                VerticalOptions = LayoutOptions.Center,
            };
            p.SetAppThemeColor(Label.BackgroundColorProperty,
                Color.FromArgb(bgL), Color.FromArgb(bgD));
            p.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb(fgL), Color.FromArgb(fgD));
            return p;
        }

        private static Button SmallButton(string text, string bgL, string fgL, string bgD, string fgD)
        {
            var b = new Button
            {
                Text = text,
                FontSize = 9,
                HeightRequest = 27,
                Padding = new Thickness(7, 0),
                CornerRadius = 6,
            };
            b.SetAppThemeColor(Button.BackgroundColorProperty,
                Color.FromArgb(bgL), Color.FromArgb(bgD));
            b.SetAppThemeColor(Button.TextColorProperty,
                Color.FromArgb(fgL), Color.FromArgb(fgD));
            return b;
        }

        private static string Shorten(string text, int max)
        {
            text = (text ?? string.Empty).Replace("\n", " ").Trim();
            return text.Length <= max ? text : text[..max] + "…";
        }

        /// <summary>
        /// 分钟 → 小时（1.5h / 8h）。
        /// 为什么不用分钟：预计 480 分、实际 300 分这种三位数并排看，得先换算才知道
        /// "做了多少、还差多少"；小时是一眼能比的量级。0 就写 0h，不写"0 分"。
        /// </summary>
        private static string Hours(int minutes)
        {
            if (minutes <= 0) return "0h";
            double h = minutes / 60.0;
            string text = h >= 10
                ? Math.Round(h).ToString("0")
                : Math.Round(h, 1).ToString("0.#");
            return text + "h";
        }
    }
}
