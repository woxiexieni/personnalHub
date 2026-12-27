using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Controls;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 「计划行动」的四象限视图（R11）。
    ///
    /// 定位：这一页不是待办清单，是**一张作战地图**。它只回答一个问题 ——
    /// "我现在到底有几件事是活的，哪件先动"，不回答"我还有多少没做"（没有这种计数）。
    ///
    /// 三条规则决定了它的形状：
    ///
    /// 1. **「重要」不由人选，而是算出来的。** 新条目默认落 Ⅱ；Ⅱ 里 30 天没人碰过 → 自动落 Ⅳ。
    ///    这样 Ⅱ 里剩下的每一条都是最近真的在惦记的，不用每天重排一次四象限。
    ///    手工提供的是**例外通道**：长按拖走 / 拖回来。
    ///
    /// 2. **「紧急」的口径（R34 起，用户 2026-12-17 拍板）：** 设了截止日期的待办，
    ///    到期日一到（Urgency=Today）就自动归到第一象限，不用手拖；逾期的不进一象限，
    ///    走它自己的延期/5 步法流程；临近/远期仍按手动 Urgent/Important 摆。
    ///    这是"渲染时分格"，不改 Idea 的 Urgent/Important 真值 —— 真值还是手动那套。
    ///
    /// 3. **已落实当天留在原位划线，跨 0 点就不再出现在格子里。**
    ///    不删数据，只是不占位置 —— 否则干完几十条之后，格子里全是历史，地图就没用了。
    ///    历史去下面的「已落实」折叠带翻。
    ///
    /// 四个格子是固定高度、各自滚动。整页能滚的话格子会被内容撑开，"四个格子"就不成立了。
    /// 两个折叠带**原地展开**（顶掉四象限的位置），不弹层 —— 弹层每次都要多点一下才关得掉，
    /// 而回看是"看一眼就回去"的动作，多一步就是每次多一步。
    /// </summary>
    public partial class QuadrantPage : ContentPage
    {
        /// <summary>Ⅱ 里躺这么多天没人碰，就自动落 Ⅳ。</summary>
        private const int StaleDays = 30;

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color DeepInk = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#888780");
        private static readonly Color Faint = Color.FromArgb("#B4B2A9");
        private static readonly Color CardStroke = Color.FromArgb("#E3E0D8");
        private static readonly Color CircleIdle = Color.FromArgb("#B4B2A9");
        private static readonly Color LinkBlue = Color.FromArgb("#185FA5");
        private static readonly Color DangerRed = Color.FromArgb("#A32D2D");
        private static readonly Color DoneInk = Color.FromArgb("#5F5E5A");

        private readonly LocalRecordStore<LocalIdea> _ideas;
        private readonly ArtifactImageStore _artifactImages;
        private readonly RecordSyncService<LocalIdea> _ideaSync;
        private readonly LocalRecordStore<LocalGoal> _goals;
        private readonly RecordSyncService<LocalGoal> _goalSync;
        private readonly LocalRecordStore<LocalGoalStep> _goalSteps;
        private readonly RecordSyncService<LocalGoalStep> _goalStepSync;
        private readonly AiAssistService _ai;
        private readonly TodoService _todos;

        /// <summary>今日截止的待办 id，进一象限用。每次 LoadAsync 现算。</summary>
        private HashSet<string> _todayDueIds = new();

        /// <summary>R44：设了截止日的待办 id → 紧急度文案（"还有 3 天"/"已逾期 2 天"），卡片第二行显示。</summary>
        private Dictionary<string, string> _dueLabels = new();

        /// <summary>R46：今天已打卡的重复待办 id。只做展示，不混进 idea.Done（永久落实）。</summary>
        private HashSet<string> _checkedTodayIds = new();

        private sealed class DraftKeyResultControls
        {
            public Entry Statement { get; init; } = null!;
            public Entry TargetText { get; init; } = null!;
            public Entry Evidence { get; init; } = null!;
            public int TargetValue { get; init; }
            public string Unit { get; init; } = string.Empty;
        }

        private sealed class DraftStepControls
        {
            public Entry Title { get; init; } = null!;
            public Picker Piece { get; init; } = null!;
            public Entry Minutes { get; init; } = null!;
            public Editor DefinitionOfDone { get; init; } = null!;
        }

        /// <summary>要进四格的：未落实的 + 今天刚落实的。</summary>
        private List<LocalIdea> _active = new();

        /// <summary>还没形状的（plan_kind = 1），只在折叠带里。</summary>
        private List<LocalIdea> _plans = new();

        /// <summary>全部已落实，只在折叠带里。</summary>
        private List<LocalIdea> _done = new();

        /// <summary>
        /// 每条卡片的操作条，key 是想法 id。
        ///
        /// 注意：**只能在 RenderAll 开头清一次**。之前在 RenderCell 里清，
        /// 每渲染一个格子就把上一格的条目全删了，于是点第一格的卡片永远找不到自己的操作条，
        /// 表现就是"点了没反应"。四个格子共用这一个字典，就必须跨格子保存。
        /// </summary>
        private readonly Dictionary<string, View> _actionBars = new();

        private string? _expandedId;

        /// <summary>
        /// 正在拖的想法 id。DragStarting 记下、Drop 时取用：
        /// Properties 在个别平台/版本上会丢，这里留一条"页面内存"兜底，拖拽不依赖数据包序列化。
        /// </summary>
        private string? _draggingId;
#if ANDROID
        /// <summary>原生拖放监听器留强引用，避免被 GC 后落点回调丢失。</summary>
        private readonly List<Java.Lang.Object> _androidDropListeners = new();
        /// <summary>已挂过原生落点监听的格子平台视图，避免 HandlerChanged 重复挂。</summary>
        private readonly HashSet<Android.Views.View> _dropHookedCells = new();
#endif

        /// <summary>哪条折叠带是展开的。同一时间只开一条，收起时四象限回来。</summary>
        private Band _openBand = Band.None;

        private enum Band { None, Plan, Done }

        private bool _loading;
        private bool _aiBusy;

        /// <summary>
        /// R25：页面改单例常驻后，第一次加载与之后再次进入分开对待。
        /// 首次同步填内容；之后直接重建（不再人为等转场动画），LoadAsync 自带 _loading 重入保护。
        /// </summary>
        private bool _loadedOnce;

        public QuadrantPage(
            LocalRecordStore<LocalIdea> ideas,
            RecordSyncService<LocalIdea> ideaSync,
            LocalRecordStore<LocalGoal> goals,
            RecordSyncService<LocalGoal> goalSync,
            LocalRecordStore<LocalGoalStep> goalSteps,
            RecordSyncService<LocalGoalStep> goalStepSync,
            AiAssistService ai,
            TodoService todos,
            ArtifactImageStore artifactImages)
        {
            InitializeComponent();

            _ideas = ideas;
            _ideaSync = ideaSync;
            _goals = goals;
            _goalSync = goalSync;
            _goalSteps = goalSteps;
            _goalStepSync = goalStepSync;
            _ai = ai;
            _todos = todos;
            _artifactImages = artifactImages;

            // 拖放的目标必须常驻挂一次：每格知道自己代表"急/重"的哪种组合，
            // 卡片拖进来就按它改这两个布尔值。重渲染不会重建格子的手势。
            AttachDrop(Cell1, urgent: true, important: true);
            AttachDrop(Cell2, urgent: false, important: true);
            AttachDrop(Cell3, urgent: true, important: false);
            AttachDrop(Cell4, urgent: false, important: false);

            // 完成详情浮层：点独立遮罩关闭（绝不给包着内容的根 Grid 挂 Tap）
            DoneInfoDim.GestureRecognizers.Add(
                new TapGestureRecognizer { Command = new Command(HideDoneInfo) });
        }

        protected override bool OnBackButtonPressed()
        {
            if (DoneInfoOverlay.IsVisible)
            {
                HideDoneInfo();
                return true;
            }
            if (AiSheetHost.IsVisible)
            {
                HideAiSheet();
                return true;
            }
            return base.OnBackButtonPressed();
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();

            if (!_loadedOnce)
            {
                _loadedOnce = true;
                await LoadAsync();
                return;
            }

            // 不再人为等 250ms —— 那个等待直接表现为"点进来/退出顿一下"。
            // LoadAsync 自带 _loading 重入保护，动画期间查询不会叠卡。
            // R46：取消 IsLoaded 判断。单例页从日历切回来时 IsLoaded 可能是 false，
            // 于是这里直接跳过重读 —— 日历刚勾的落实在四象限里就看不到。
            await LoadAsync();
        }

        // ============================================================
        // 读
        // ============================================================

        private async Task LoadAsync()
        {
            if (_loading) return;
            _loading = true;

            try
            {
                var all = await _ideas.GetAllAsync();

                // 作废的不进地图：废案不该继续占位置，也不该继续产生动作。
                var play = all
                    .Where(x => !x.Deleted && !x.IsVoided && x.Kind == 3)
                    .ToList();

                var canDo = play.Where(x => x.PlanKind == 0).ToList();

                await DowngradeStaleAsync(canDo);

                long todayFrom = Period.Today().From;

                _active = canDo
                    .Where(x => !x.Done || x.DoneAt >= todayFrom)
                    .ToList();

                // R34：今日截止的待办现算一次，渲染时强制归第一象限（不改真值）
                // R44：顺带把其它档的截止文案也取出来，卡片上显示"还有 N 天 / 已逾期 N 天"
                var reminders = await _todos.GetDueRemindersAsync();
                _todayDueIds = reminders.Where(x => x.Urgency == DueUrgency.Today)
                    .Select(x => x.Idea.Id).ToHashSet();
                _dueLabels = reminders
                    .Where(x => x.Urgency != DueUrgency.Today)
                    .GroupBy(x => x.Idea.Id)
                    .ToDictionary(g => g.Key, g => g.First().StatusText);

                // 重复待办的"今日已打卡"是当天状态，不算落实、不进已落实折叠带。
                _checkedTodayIds = await _todos.GetCheckedTodayIdeaIdsAsync();

                _plans = play.Where(x => x.PlanKind == 1 && !x.Done).ToList();
                _done = play.Where(x => x.Done).ToList();

                RenderAll();
            }
            catch (Exception ex)
            {
                ShowStatus("读取失败：" + ex.Message);
            }
            finally
            {
                _loading = false;
            }
        }

        /// <summary>
        /// 30 天没人碰的 Ⅱ 自动落 Ⅳ。
        ///
        /// 这是整页最关键的一条"算"：它让「重要」不需要人维护。
        /// 静默执行 —— 不弹提示、不发通知、不在格子里留痕迹；
        /// 你下次打开只会看到 Ⅱ 变短了，而 Ⅳ 长了一点，这本身就是要传达的信息。
        ///
        /// 不同步改 UpdatedAt：它只是显示归类的变化，不是内容变更。
        /// 服务端在"上传版本更旧"时才拒绝，相等会直接覆盖，所以只置 Synced=false 就够。
        /// </summary>
        private async Task DowngradeStaleAsync(List<LocalIdea> candidates)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long cut = now - StaleDays * 24L * 60 * 60 * 1000;

            var stale = candidates
                .Where(x => x.Important && LastTouch(x) < cut)
                .ToList();

            if (stale.Count == 0) return;

            foreach (var idea in stale)
            {
                idea.Important = false;
                idea.Synced = false;
                await _ideas.UpdateAsync(idea);
            }

            _ = _ideaSync.SyncAsync();
        }

        /// <summary>你最后一次真的动过它的时刻。老数据没有 TouchedAt，退回创建时间。</summary>
        private static long LastTouch(LocalIdea idea)
            => idea.TouchedAt > 0 ? idea.TouchedAt : idea.CreatedAt;

        // ============================================================
        // 渲染
        // ============================================================

        /// <summary>
        /// 渲染用的象限（R34）：今日截止的待办强制落第一象限，其它仍按 Idea 的手动真值。
        /// 注意这里只影响"摆哪一格"，不改数据库 —— 逾期/临近的归属不会被悄悄改写。
        /// </summary>
        private (bool urgent, bool important) RenderQuadrant(LocalIdea idea)
        {
            if (_todayDueIds.Contains(idea.Id)) return (true, true);
            return (idea.Urgent, idea.Important);
        }

        private void RenderAll()
        {
            // 四格共用这一个字典，所以清在这里、而且只清一次
            _actionBars.Clear();

            // 先按渲染象限分组：今日截止的进第 1 格，其余各归各位，一进一出不会重复。
            var grouped = _active
                .Select(x => (Idea: x, Q: RenderQuadrant(x)))
                .GroupBy(t => (t.Q.urgent, t.Q.important))
                .ToDictionary(g => g.Key, g => g.Select(t => t.Idea));

            grouped.TryGetValue((true, true), out var g1);
            grouped.TryGetValue((false, true), out var g2);
            grouped.TryGetValue((true, false), out var g3);
            grouped.TryGetValue((false, false), out var g4);

            RenderCell(Cell1Body, Cell1Scroll, Cell1Empty, Cell1Count,
                g1 ?? Enumerable.Empty<LocalIdea>(), "还没有会过期的事");
            RenderCell(Cell2Body, Cell2Scroll, Cell2Empty, Cell2Count,
                g2 ?? Enumerable.Empty<LocalIdea>(), "当前暂无内容");
            RenderCell(Cell3Body, Cell3Scroll, Cell3Empty, Cell3Count,
                g3 ?? Enumerable.Empty<LocalIdea>(), "当前暂无内容");
            RenderCell(Cell4Body, Cell4Scroll, Cell4Empty, Cell4Count,
                g4 ?? Enumerable.Empty<LocalIdea>(), "当前暂无内容");

            ApplyFold();                    // 展开状态跟着新数据走
            if (_openBand != Band.None) RenderBand();

            PlanBandCount.Text = _plans.Count > 0 ? $"{_plans.Count} 条" : "空";
            DoneBandCount.Text = _done.Count > 0 ? $"{_done.Count} 条" : "空";
        }

        private void RenderCell(
            VerticalStackLayout body, ScrollView scroll, Label empty, Label count,
            IEnumerable<LocalIdea> items, string emptyHint)
        {
            // 新的在上：滚在最上面的永远是你最近真的在想的。
            var list = items
                .OrderByDescending(LastTouch)
                .ThenByDescending(x => x.CreatedAt)
                .ToList();

            body.Children.Clear();

            count.Text = list.Count > 0 ? list.Count.ToString() : string.Empty;

            empty.IsVisible = list.Count == 0;
            empty.Text = emptyHint;

            if (list.Count == 0) return;

            foreach (var idea in list)
                body.Children.Add(BuildCard(idea));
        }

        private View BuildCard(LocalIdea idea)
        {
            bool done = idea.Done;
            bool hasArtifact = ArtifactHelper.HasAny(idea);

            var circle = new Button
            {
                Text = done ? "✓" : string.Empty,
                FontSize = 11,
                WidthRequest = 20,
                HeightRequest = 20,
                Padding = 0,
                CornerRadius = 10,
                BorderWidth = done ? 0 : 1,
                BorderColor = CircleIdle,
                BackgroundColor = done ? LinkBlue : Colors.Transparent,
                TextColor = Colors.White,
                VerticalOptions = LayoutOptions.Start,
            };
            circle.Clicked += async (_, _) => await ToggleDoneAsync(idea);

            var title = new Label
            {
                Text = idea.Text ?? string.Empty,
                FontSize = 12,
                LineHeight = 1.3,
                LineBreakMode = LineBreakMode.WordWrap,
                TextColor = done ? Faint : Ink,
                TextDecorations = done ? TextDecorations.Strikethrough : TextDecorations.None,
            };

            bool todayDue = _todayDueIds.Contains(idea.Id);
            string duePrefix = string.Empty;
            if (todayDue) duePrefix = "🟠 今天截止";
            else if (!done && _dueLabels.TryGetValue(idea.Id, out var dueText)) duePrefix = "⏰ " + dueText;

            string metaText = MetaText(idea, _checkedTodayIds.Contains(idea.Id));
            if (duePrefix.Length > 0)
                metaText = string.IsNullOrEmpty(metaText) ? duePrefix : duePrefix + " · " + metaText;
            var meta = new Label
            {
                Text = metaText,
                FontSize = 10,
                // 有成果时这一行可点（挂「去成果」）；截止相关优先用橙色提醒为什么它在这儿。
                TextColor = duePrefix.Length > 0
                    ? Color.FromArgb("#C8791A")
                    : (hasArtifact ? LinkBlue : Faint),
            };

            if (hasArtifact)
            {
                var openTap = new TapGestureRecognizer();
                openTap.Tapped += async (_, _) => await OpenArtifactAsync(idea);
                meta.GestureRecognizers.Add(openTap);
            }

            var head = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 7,
                BackgroundColor = Colors.Transparent, // 让整块头部可命中，操作条区不参与展开手势
            };
            head.Add(circle, 0);
            head.Add(new VerticalStackLayout { Spacing = 1, Children = { title, meta } }, 1);

            // 展开/收起只挂在头部。之前挂整张卡，点「详细/删除」时 Android 会把子控件的点击
            // 同时送给父卡 Tap，等于刚展开又立刻收起，按钮根本点不到。操作条是 head 的兄弟节点，
            // 它的点击不再经过这个手势。
            var tap = new TapGestureRecognizer();
            // 已落实的卡片点一下弹「完成详情」（落实时间/成果/正文），未落实的照旧展开操作条。
            tap.Tapped += (_, _) =>
            {
                if (idea.Done) _ = ShowDoneInfoAsync(idea);
                else ToggleExpand(idea.Id);
            };
            head.GestureRecognizers.Add(tap);

<<<<<<< HEAD
            // 拖拽源：Tap 和 Drag 挂在**同一个 head** 上。MAUI 会把它们放进同一个 GestureDetector，
            // 短按=Tapped 展开、长按=DragStarting 起拖，两者不抢触摸 —— 这就是 751f7c7 之前的做法。
            // 751f7c7 改成 Android 原生长按后反而失效（子 View 的 Tap 把长按吃了），这里恢复回来。
            // 按钮（详细/成果/删除）放在 bar（head 的兄弟节点），点击不经过 head 手势，仍可点。
            var drag = new DragGestureRecognizer();
            drag.DragStarting += (_, e) =>
            {
                _draggingId = idea.Id;
                try { e.Data.Properties["ideaId"] = idea.Id; }
                catch { /* 个别平台不支持 Properties，还有 _draggingId 兜底 */ }
                try { e.Data.Text = idea.Id; }
                catch { /* 个别平台不支持 Text */ }
            };
            head.GestureRecognizers.Add(drag);

=======
>>>>>>> 363800745bca326cc9dfeb889c3d2810c85d0f34
            var bar = BuildActionBar(idea);
            _actionBars[idea.Id] = bar;

            // 重画之后保持原来那条的展开状态：否则点完「已落实」再回来，操作条自己收起来了，
            // 想接着留成果还得重新点一次卡。
            if (idea.Id == _expandedId) bar.IsVisible = true;

            var stack = new VerticalStackLayout
            {
                Spacing = 0,
                Children = { head, bar },
            };

            var card = new Border
            {
                Stroke = CardStroke,
                StrokeThickness = 1,
                BackgroundColor = Colors.White,
                Padding = new Thickness(8),
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                Content = stack,
            };

#if ANDROID
            // 整卡长按 = 拖拽，点一下 = 展开（用户明确不要 ⠿ 手柄）。
            // 长按和点击在 Android 上本来就是两条互斥路径：按住超过长按阈值触发原生 LongClick
            // → StartAndroidDrag；起拖后系统给原视图发 ACTION_CANCEL，这次按下不会再补一个点击展开。
            // 短按抬起才走 head 的 Tap → 展开操作条。
            // 关键：card 和 head 都要挂 —— head 是 clickable 子 View，长按到头部时触摸被它吃掉，
            // 只挂 card 会收不到；两处都挂并统一用整卡视图做拖影，头部/空白处长按都能拖。
            HookAndroidLongDrag(card, card, idea.Id);
            HookAndroidLongDrag(head, card, idea.Id);
#else
            // Windows（鼠标）：仍用 MAUI 原生拖放，长按/拖动由系统区分
            var drag = new DragGestureRecognizer();
            drag.DragStarting += (_, e) =>
            {
                _draggingId = idea.Id;
                try { e.Data.Properties["ideaId"] = idea.Id; }
                catch { /* 个别平台不支持 Properties，还有 _draggingId 兜底 */ }
                try { e.Data.Text = idea.Id; }
                catch { /* 个别平台不支持 Text */ }
            };
            card.GestureRecognizers.Add(drag);
#endif

            return card;
        }

        /// <summary>卡片第二行：已落实显示"已落实 · 日期"，有成果再挂一句。</summary>
        private static string MetaText(LocalIdea idea, bool checkedToday = false)
        {
            long at = idea.Done && idea.DoneAt > 0 ? idea.DoneAt : idea.CreatedAt;
            string day = Period.DayStartOf(at).ToString("MM-dd");

            // R45：拖进Ⅰ = 今天做。卡片上明说出来，免得"为什么它今天在日历里"变成猜谜。
            string pick = idea.Urgent && idea.Important && idea.TodayPick == TodoDays.Today()
                ? "⚡ 今天做 · "
                : string.Empty;

            // R46：重复待办当天打过卡要看得见，但圆圈仍是空的 —— 打卡 ≠ 永久落实。
            string checkedText = !idea.Done && checkedToday ? "✅ 今日已打卡 · " : string.Empty;

            // 成果只在落实之后才算成果（和想法库一个口径）：
            // 没落实就贴了链接的，不该在格子里冒充"已完成"。
            if (idea.Done)
                return pick + (!ArtifactHelper.HasAny(idea)
                    ? "已落实 · " + day
                    : "已落实 · " + day + " · 有成果");

            return pick + checkedText + day;
        }

        /// <summary>
        /// 扁平文字按钮（操作条专用）。
        ///
        /// 为什么操作条一律用 Button 而不是 Label + TapGestureRecognizer：
        /// 后者在 Android 上是 MAUI 合成手势，字号 10、热区只有几个字，和 head 的展开 Tap、
        /// 卡片的拖放手势挤在同一棵视图树里时，触摸容易被别的手势截走 → 表现为"转小项点不了"。
        /// Button 在 Android 上是原生 Clickable View，点击可靠、热区够大，跟页面里其它按钮一致。
        /// </summary>
        private static Button BarButton(string text, Color foreground, Func<Task> onClick)
        {
            var btn = new Button
            {
                Text = text,
                FontSize = 11,
                TextColor = foreground,
                BackgroundColor = Colors.Transparent,
                BorderWidth = 0,
                Padding = new Thickness(4, 2),
                HeightRequest = 32,
                VerticalOptions = LayoutOptions.Center,
            };
            btn.Clicked += async (_, _) => await onClick();
            return btn;
        }

        /// <summary>
        /// 展开后才出现的一行：详细 / 留成果 / 转小项 / 删除。
        ///
        /// 为什么藏起来、而「已落实」放在外面：
        /// 已落实一天点 1~3 次，留成果一条想法一生一次，删除一周 0~1 次。
        /// 按频率分配显性程度 —— 高频用零成本的动作，低频藏一层，误触代价也就不存在了。
        /// </summary>
        private View BuildActionBar(LocalIdea idea)
        {
            var bar = new HorizontalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.End,
                IsVisible = false,
                Margin = new Thickness(0, 4, 0, 0),
            };

            // R44：「详细」→ 进待办页（TodoEntryPage，带 id 即编辑）去设截止日期 / 奖励 / 重复 / 时间。
            // 象限只摆"多急多重"，细节全在那一页；这里给入口，省得回想法库翻出这条再改。
            if (!idea.Done)
                bar.Children.Add(BarButton("详细", LinkBlue, () => OpenTodoDetailAsync(idea)));

            // 没落实就不给留成果 —— 之前未完成小项也冒出这个入口，是本轮要修的 bug
            if (idea.Done)
            {
                if (ArtifactHelper.HasAny(idea))
                {
                    bar.Children.Add(BarButton("看", LinkBlue, () => OpenArtifactAsync(idea)));
                    bar.Children.Add(BarButton("改", Muted, () => EditArtifactAsync(idea)));
                }
                else
                {
                    bar.Children.Add(BarButton("留成果", LinkBlue, () => EditArtifactAsync(idea)));
                }
            }

            // 「转小项」：能干的想法挂到某个目标下当小项（R18）。
            // 只给"能干的、还没转出去的"：计划类有它自己的「转成目标」，落实过的不算。
            if (idea.Kind == 3 && idea.PlanKind == 0 && !idea.Done && string.IsNullOrEmpty(idea.GoalId))
                bar.Children.Add(BarButton("转小项", LinkBlue, () => ConvertToStepAsync(idea)));

            bar.Children.Add(BarButton("删除", DangerRed, () => DeleteAsync(idea)));

            return bar;
        }

        /// <summary>一屏只展开一条：第二条点开时第一条自动收起。</summary>
        private void ToggleExpand(string id)
        {
            _expandedId = _expandedId == id ? null : id;

            foreach (var (key, bar) in _actionBars)
                bar.IsVisible = key == _expandedId;
        }

        /// <summary>
        /// R44：「详细」→ 打开待办录入页的编辑态（?id=）。在那里改截止日期/奖励/重复/时间，
        /// 保存后落到同一张 todo_rules —— 象限页、日历、截止提醒读的都是这一份，回来即同步。
        /// </summary>
        private async Task OpenTodoDetailAsync(LocalIdea idea)
        {
            _expandedId = null;
            foreach (var (_, bar) in _actionBars) bar.IsVisible = false;
            await Shell.Current.GoToAsync(
                $"{RecordCatalog.TodoEntryRoute}?id={Uri.EscapeDataString(idea.Id)}");
        }

        // ============================================================
        // 拖放
        // ============================================================

        private void AttachDrop(View cell, bool urgent, bool important)
        {
<<<<<<< HEAD
            // 落点用 MAUI DropGestureRecognizer（751f7c7 之前的做法），与卡片 head 上的
            // DragGestureRecognizer 走同一套手势通道。只挂外层格子，不给内层 ScrollView 挂 ——
            // 给 ScrollView 挂 drop 手势会抢走触摸，导致象限内上下滑动失效。
=======
#if ANDROID
            // Android：原生拖放，与卡片上的原生 LongClick 起拖配套。
            // 不能再叠 MAUI DropGestureRecognizer —— 它的 SetOnDragListener 会互相覆盖。
            // 格子最外层 Grid 和内层 ScrollView 都挂一份，落在卡片任意处都能接住。
            HookAndroidDrop(cell, cell, urgent, important);
            if (cell is Grid grid && grid.Children.Count >= 2 && grid.Children[1] is Grid inner
                && inner.Children.OfType<ScrollView>().FirstOrDefault() is ScrollView scroll)
            {
                HookAndroidDrop(scroll, scroll, urgent, important);
            }
#else
>>>>>>> 363800745bca326cc9dfeb889c3d2810c85d0f34
            var drop = new DropGestureRecognizer { AllowDrop = true };

            drop.DragOver += (_, e) =>
            {
                // 有东西在头顶时给一格淡描边，不然不知道松手会落在哪
                if (cell is Grid g) g.Opacity = 0.72;
                e.AcceptedOperation = DataPackageOperation.Copy;
            };

            drop.DragLeave += (_, _) =>
            {
                if (cell is Grid g) g.Opacity = 1;
            };

            drop.Drop += async (_, e) =>
            {
                if (cell is Grid g) g.Opacity = 1;
                await OnDroppedAsync(e, urgent, important);
            };

            cell.GestureRecognizers.Add(drop);
<<<<<<< HEAD
=======

            // 格子内容在 ScrollView 里，drop 挂在最外层 Grid 有时收不到落在内层卡片的事件；
            // 内容区再挂一份，同一格任一处松手都能落。两个 drop 共用同一组回调。
            if (cell is Grid grid && grid.Children.Count >= 2 && grid.Children[1] is Grid inner
                && inner.Children.OfType<ScrollView>().FirstOrDefault() is ScrollView scroll)
            {
                var innerDrop = new DropGestureRecognizer { AllowDrop = true };
                innerDrop.DragOver += (_, e) =>
                {
                    scroll.Opacity = 0.72;
                    e.AcceptedOperation = DataPackageOperation.Copy;
                };
                innerDrop.DragLeave += (_, _) => scroll.Opacity = 1;
                innerDrop.Drop += async (_, e) =>
                {
                    scroll.Opacity = 1;
                    await OnDroppedAsync(e, urgent, important);
                };
                scroll.GestureRecognizers.Add(innerDrop);
            }
#endif
>>>>>>> 363800745bca326cc9dfeb889c3d2810c85d0f34
        }

        private async Task OnDroppedAsync(DropEventArgs e, bool urgent, bool important)
        {
            string? id = ReadDraggedId(e);
            _draggingId = null;
            if (string.IsNullOrEmpty(id)) return;
            await ApplyDropAsync(id, urgent, important);
        }

        /// <summary>拖放落地后的真值修改：写 Urgent/Important、重载、提示、同步。</summary>
        private async Task ApplyDropAsync(string id, bool urgent, bool important)
        {
            var idea = _active.FirstOrDefault(x => x.Id == id);
            if (idea is null) return;

            // R34：今日截止的被强制固定在一象限，拖走也会被渲染拉回 ——
            // 与其让人困惑"拖了没反应"，不如直接说明。逾期/临近的照常可拖。
            if (_todayDueIds.Contains(idea.Id) && !(urgent && important))
            {
                ShowStatus("这条今天截止，固定在一象限；明天自动解除。");
                return;
            }

            if (idea.Urgent == urgent && idea.Important == important) return;

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            idea.Urgent = urgent;
            idea.Important = important;
            // R45：拖进Ⅰ = 明确"今天做"；拖出即撤销。不是截止日，明天自然过期，不算逾期。
            idea.TodayPick = urgent && important ? TodoDays.Today() : string.Empty;
            idea.TouchedAt = now;
            idea.UpdatedAt = now;
            idea.Synced = false;

            await _ideas.UpdateAsync(idea);
            await LoadAsync();

            ShowStatus($"已放到「{QuadrantName(urgent, important)}」。");
            _ = _ideaSync.SyncAsync();
        }

#if ANDROID
        /// <summary>
        /// 给命中视图挂原生长按起拖。hitView 是接收长按的视图（card 或 head），
        /// shadowSource 是做拖影的视图（统一用整卡 card）。e.Handled=true 抑制长按误触发展开。
        /// </summary>
        private void HookAndroidLongDrag(View hitView, View shadowSource, string ideaId)
        {
            bool hooked = false;
            hitView.HandlerChanged += (_, _) =>
            {
                if (hooked) return;
                if (hitView.Handler?.PlatformView is not Android.Views.View pv) return;
                hooked = true;
                pv.LongClickable = true;
                pv.LongClick += (_, e) =>
                {
                    e.Handled = true;
                    var shadow = shadowSource.Handler?.PlatformView as Android.Views.View ?? pv;
                    StartAndroidDrag(shadow, ideaId);
                };
            };
        }

        /// <summary>给格子/内层滚动区挂原生落点监听，去重用 _dropHookedCells。</summary>
        private void HookAndroidDrop(View host, View feedback, bool urgent, bool important)
        {
            host.HandlerChanged += (_, _) =>
            {
                if (host.Handler?.PlatformView is not Android.Views.View pv) return;
                if (!_dropHookedCells.Add(pv)) return;
                var listener = new QuadrantDropListener(this, feedback, urgent, important);
                _androidDropListeners.Add(listener);
                pv.SetOnDragListener(listener);
            };
        }

        /// <summary>Android 原生起拖：把 idea id 放进 ClipData，整卡视图做拖影。</summary>
        private void StartAndroidDrag(Android.Views.View source, string ideaId)
        {
            _draggingId = ideaId;
            try
            {
                var clip = Android.Content.ClipData.NewPlainText("ideaId", ideaId);
                var shadow = new Android.Views.View.DragShadowBuilder(source);
                if (OperatingSystem.IsAndroidVersionAtLeast(24))
                    source.StartDragAndDrop(clip, shadow, (Java.Lang.Object?)null, 0);
                else
                    source.StartDrag(clip, shadow, (Java.Lang.Object?)null, 0);
            }
            catch
            {
                // 起拖失败不影响点击/勾选
            }
        }

        /// <summary>四格的原生落点监听：进入变淡、离开恢复、松手落格。</summary>
        private sealed class QuadrantDropListener : Java.Lang.Object, Android.Views.View.IOnDragListener
        {
            private readonly QuadrantPage _page;
            private readonly View _feedback;
            private readonly bool _urgent;
            private readonly bool _important;

            public QuadrantDropListener(QuadrantPage page, View feedback, bool urgent, bool important)
            {
                _page = page;
                _feedback = feedback;
                _urgent = urgent;
                _important = important;
            }

            public bool OnDrag(Android.Views.View? v, Android.Views.DragEvent? e)
            {
                if (e is null) return true;
                try
                {
                    switch (e.Action)
                    {
                        case Android.Views.DragAction.Entered:
                        case Android.Views.DragAction.Location:
                            _feedback.Opacity = 0.72;
                            break;
                        case Android.Views.DragAction.Exited:
                        case Android.Views.DragAction.Ended:
                            _feedback.Opacity = 1;
                            break;
                        case Android.Views.DragAction.Drop:
                            _feedback.Opacity = 1;
                            string? id = null;
                            try { id = e.ClipData?.GetItemAt(0)?.Text; } catch { }
                            if (string.IsNullOrEmpty(id)) id = _page._draggingId;
                            _page._draggingId = null;
                            if (!string.IsNullOrEmpty(id))
                            {
                                string realId = id!;
                                _page.Dispatcher.Dispatch(async () =>
                                    await _page.ApplyDropAsync(realId, _urgent, _important));
                            }
                            break;
                    }
                }
                catch
                {
                    // 拖放回调里绝不抛，免得把系统的 drag 流程弄挂
                }
                return true;
            }
        }
#endif

        /// <summary>
        /// 从拖放数据里取想法 id。
        ///
        /// 优先用页面内存里记下的 _draggingId（最稳，不受平台数据包影响），
        /// 其次 Properties。都取不到就静默不动，不影响点击和勾选。
        /// </summary>
        private string? ReadDraggedId(DropEventArgs e)
        {
            if (!string.IsNullOrEmpty(_draggingId)) return _draggingId;

            try
            {
                if (e.Data?.Properties is not null &&
                    e.Data.Properties.TryGetValue("ideaId", out object? v) &&
                    v is string s && s.Length > 0)
                {
                    return s;
                }
            }
            catch
            {
                // 平台不支持就算了
            }

            return null;
        }
        private static string QuadrantName(bool urgent, bool important) =>
            (urgent, important) switch
            {
                (true, true) => "Ⅰ 重要且紧急",
                (false, true) => "Ⅱ 重要不紧急",
                (true, false) => "Ⅲ 不重要且紧急",
                (false, false) => "Ⅳ 不重要不紧急",
            };

        private static string Shorten(string text, int max)
        {
            text = (text ?? string.Empty).Replace("\n", " ").Trim();
            return text.Length <= max ? text : text[..max] + "…";
        }


        // ============================================================
        // 已落实 / 成果 / 删除
        // ============================================================

        private async Task ToggleDoneAsync(LocalIdea idea)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            idea.Done = !idea.Done;
            idea.DoneAt = idea.Done ? now : 0;
            idea.UpdatedAt = now;
            idea.TouchedAt = now;
            idea.Synced = false;

            await _ideas.UpdateAsync(idea);
            await LoadAsync();

            // 落实后不再弹任何框问"要不要留成果"：那会把 1 秒的动作变成 10 秒。
            // 只在状态行里提一句，想要的人自己点卡片。
            if (!idea.Done)
                ShowStatus("已取消落实标记。");
            else if (!string.IsNullOrEmpty(idea.ArtifactUri))
                ShowStatus("已落实。卡片上的「有成果」可以直达成果。");
            else
                ShowStatus("已落实。今天留在格子里划线，明天就不占位置了 —— 有成果的话点卡片留一条链接。");

            _ = _ideaSync.SyncAsync();
        }

        /// <summary>
        /// 打开成果：obsidian:// 在装了 Obsidian 的机器上直达那篇笔记；
        /// 打不开（没装 app / 路径失效）就把链接复制到剪贴板，不弹错误框。
        /// 和想法库同一套兜底 —— 跳转失败是常态，不是错误。
        /// </summary>
        private async Task OpenArtifactAsync(LocalIdea idea)
        {
            if (!ArtifactHelper.HasAny(idea)) return;

            if (idea.ArtifactKind == ArtifactHelper.Image)
            {
                var img = await _artifactImages.GetAsync(idea.Id);
                if (img is null || img.Jpeg.Length == 0)
                {
                    ShowStatus("图片还没同步到这台设备。");
                    return;
                }
                await Controls.ArtifactViewPage.ShowAsync(img.Jpeg, ArtifactHelper.DisplayText(idea));
                return;
            }

            string uri = ArtifactHelper.DisplayText(idea);
            bool opened = false;
            try { opened = await Launcher.TryOpenAsync(uri); }
            catch { /* 走复制兜底 */ }

            if (!opened)
            {
                await Clipboard.SetTextAsync(uri);
                ShowStatus("没能直接打开，链接已复制。");
            }
        }

        private async Task EditArtifactAsync(LocalIdea idea)
        {
            if (!idea.Done)
            {
                ShowStatus("先标「已落实」再留成果。");
                return;
            }

            var draft = await Controls.ArtifactPage.ShowAsync(idea, _artifactImages);
            if (draft is null) return;

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            idea.ArtifactKind = draft.Kind;
            idea.ArtifactText = draft.Text;
            idea.ArtifactUri = draft.Kind == ArtifactHelper.Text ? draft.Text : string.Empty;
            idea.UpdatedAt = now;
            idea.TouchedAt = now;
            idea.Synced = false;

            if (draft.Kind == ArtifactHelper.Image && draft.ImageBytes.Length > 0)
            {
                await _artifactImages.SaveAsync(new ArtifactImage
                {
                    IdeaId = idea.Id,
                    Jpeg = draft.ImageBytes,
                    Width = draft.Width,
                    Height = draft.Height,
                    UpdatedAt = now,
                });
            }
            else if (draft.Cleared || draft.Kind != ArtifactHelper.Image)
            {
                await _artifactImages.DeleteAsync(idea.Id);
            }

            await _ideas.UpdateAsync(idea);
            await LoadAsync();
            ShowStatus(draft.Cleared ? "已移除成果。" : "成果已保存，联网后随想法同步。");
            _ = _ideaSync.SyncAsync();
        }

        // ============================================================
        // 已落实卡片的完成详情浮层
        // ============================================================

        /// <summary>
        /// 点已落实卡片弹出：落实时间、正文、成果（文字/链接全文或图片）、象限、历时。
        /// 底部给「改成果 / 取消落实 / 删除」入口，跟卡片操作条同一套动作，不另造逻辑。
        /// </summary>
        private async Task ShowDoneInfoAsync(LocalIdea idea)
        {
            DoneInfoTitle.Text = "✓ 已落实 · 完成详情";
            DoneInfoBody.Children.Clear();

            // 落实时间（精确到分），没有 DoneAt 的老数据退回不显示具体时刻
            string doneText = idea.DoneAt > 0
                ? Period.ToLocalTime(idea.DoneAt).ToString("yyyy-MM-dd HH:mm")
                : "（时间未记录）";
            DoneInfoBody.Children.Add(DoneInfoRow("落实于", doneText));

            // 从记下到落实过了多久（同一天就不啰嗦）
            if (idea.DoneAt > idea.CreatedAt && idea.CreatedAt > 0)
            {
                int days = (int)Math.Round((idea.DoneAt - idea.CreatedAt) / 86400000d);
                if (days >= 1)
                    DoneInfoBody.Children.Add(DoneInfoRow("历时", $"记下后 {days} 天落实"));
            }

            DoneInfoBody.Children.Add(DoneInfoRow("象限", QuadrantName(idea.Urgent, idea.Important)));
            DoneInfoBody.Children.Add(DoneInfoRow("内容", idea.Text ?? string.Empty));

            // 成果：图片显示缩略图（点一下看大图），文字/链接显示全文（可点「打开」）
            if (ArtifactHelper.HasAny(idea))
            {
                if (idea.ArtifactKind == ArtifactHelper.Image)
                {
                    var img = await _artifactImages.GetAsync(idea.Id);
                    if (img is not null && img.Jpeg.Length > 0)
                    {
                        var thumb = new Image
                        {
                            Source = ImageSource.FromStream(() => new MemoryStream(img.Jpeg)),
                            HeightRequest = 180,
                            Aspect = Aspect.AspectFit,
                            HorizontalOptions = LayoutOptions.Start,
                        };
                        var tap = new TapGestureRecognizer();
                        tap.Tapped += async (_, _) =>
                            await Controls.ArtifactViewPage.ShowAsync(img.Jpeg, ArtifactHelper.DisplayText(idea));
                        thumb.GestureRecognizers.Add(tap);
                        DoneInfoBody.Children.Add(new VerticalStackLayout
                        {
                            Spacing = 4,
                            Children =
                            {
                                DoneInfoLabel("成果 · 图片（点一下看大图）", "#888780"),
                                thumb,
                            },
                        });
                    }
                    string caption = ArtifactHelper.DisplayText(idea);
                    if (!string.IsNullOrWhiteSpace(caption))
                        DoneInfoBody.Children.Add(DoneInfoRow("说明", caption));
                }
                else
                {
                    string uri = ArtifactHelper.DisplayText(idea);
                    DoneInfoBody.Children.Add(DoneInfoRow("成果", uri));
                    var openBtn = new Button
                    {
                        Text = "打开成果",
                        FontSize = 12,
                        HeightRequest = 32,
                        Padding = new Thickness(12, 0),
                        HorizontalOptions = LayoutOptions.Start,
                        BackgroundColor = Color.FromArgb("#E8F1EA"),
                        TextColor = Color.FromArgb("#2F6B3C"),
                        CornerRadius = 10,
                    };
                    openBtn.Clicked += async (_, _) => await OpenArtifactAsync(idea);
                    DoneInfoBody.Children.Add(openBtn);
                }
            }
            else
            {
                DoneInfoBody.Children.Add(DoneInfoLabel("成果：还没留", "#888780"));
            }

            // 底部动作按钮（与操作条同一套）；改成果/取消落实后浮层关掉并重画
            DoneInfoActions.Children.Clear();
            void AddAction(string text, Color fg, Color bg, Func<Task> run)
            {
                var btn = new Button
                {
                    Text = text, FontSize = 12, HeightRequest = 34,
                    Padding = new Thickness(10, 0),
                    BackgroundColor = bg, TextColor = fg, CornerRadius = 10,
                };
                btn.Clicked += async (_, _) =>
                {
                    HideDoneInfo();
                    await run();
                };
                DoneInfoActions.Children.Add(btn);
                Grid.SetColumn(btn, DoneInfoActions.Children.Count - 1);
            }
            DoneInfoActions.ColumnDefinitions.Clear();
            for (int i = 0; i < 4; i++)
                DoneInfoActions.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

            AddAction(ArtifactHelper.HasAny(idea) ? "改成果" : "留成果",
                LinkBlue, Color.FromArgb("#E6F1FB"), () => EditArtifactAsync(idea));
            AddAction("取消落实", Muted, Color.FromArgb("#F1EFE8"), () => ToggleDoneAsync(idea));
            AddAction("删除", DangerRed, Color.FromArgb("#FCEBEB"), () => DeleteAsync(idea));
            AddAction("关闭", Color.FromArgb("#5F5E5A"), Color.FromArgb("#F1EFE8"),
                () => { HideDoneInfo(); return Task.CompletedTask; });

            DoneInfoOverlay.IsVisible = true;
        }

        private static Label DoneInfoLabel(string text, string hex) => new()
        {
            Text = text, FontSize = 11, TextColor = Color.FromArgb(hex),
        };

        private static View DoneInfoRow(string key, string value)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(52),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 8,
            };
            var k = DoneInfoLabel(key, "#888780");
            var v = new Label
            {
                Text = value, FontSize = 13, TextColor = Ink,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            grid.Children.Add(k);
            Grid.SetColumn(v, 1);
            grid.Children.Add(v);
            return grid;
        }

        private void HideDoneInfo() => DoneInfoOverlay.IsVisible = false;

        private void OnCloseDoneInfoClicked(object? sender, EventArgs e) => HideDoneInfo();

        private async Task DeleteAsync(LocalIdea idea)
        {
            // 不弹确认框：确认框每次都要点，误删却只有百分之一。
            // 删除后给一条可撤销提示，代价落在真的手滑那一次。
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            bool wasSynced = idea.Synced;

            if (wasSynced)
            {
                idea.Deleted = true;
                idea.UpdatedAt = now;
                idea.Synced = false;
                await _ideas.UpdateAsync(idea);
            }
            else
            {
                await _ideas.DeleteAsync(idea.Id);
            }

            await LoadAsync();
            ShowUndo(idea, wasSynced);
        }

        /// <summary>
        /// 撤销条：直接在状态行上做，不另造控件。
        ///
        /// 状态行本来就是这页唯一的"刚才发生了什么"的位置，撤销放这儿不用额外学。
        /// 8 秒后自动恢复成普通状态；期间点一下「撤销」就把它放回来。
        /// </summary>
        private void ShowUndo(LocalIdea idea, bool wasSynced)
        {
            StatusLabel.IsVisible = true;
            StatusLabel.Text = "已删掉。「撤销」";

            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) =>
            {
                idea.Deleted = false;
                idea.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                idea.Synced = false;

                if (wasSynced) await _ideas.UpdateAsync(idea);
                else await _ideas.InsertAsync(idea);

                await LoadAsync();
                ShowStatus("已放回来。");
                _ = _ideaSync.SyncAsync();
            };

            StatusLabel.GestureRecognizers.Clear();
            StatusLabel.GestureRecognizers.Add(tap);

            _ = Task.Delay(8000).ContinueWith(_ =>
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (StatusLabel.Text?.StartsWith("已删掉") == true)
                        StatusLabel.IsVisible = false;
                }));
        }

        private void ShowStatus(string text)
        {
            StatusLabel.GestureRecognizers.Clear();
            StatusLabel.IsVisible = true;
            StatusLabel.Text = text;
        }

        // ============================================================
        // 折叠带（计划 / 已落实）—— 原地展开，不弹层
        // ============================================================

        private void OnPlanBandTapped(object? sender, TappedEventArgs e)
            => SetBand(_openBand == Band.Plan ? Band.None : Band.Plan);

        private void OnDoneBandTapped(object? sender, TappedEventArgs e)
            => SetBand(_openBand == Band.Done ? Band.None : Band.Done);

        private void SetBand(Band band)
        {
            _openBand = band;

            if (band != Band.None)
            {
                // 展开即重画：数据可能在这期间变过（勾了、转了目标、删了）
                RenderBand();
            }

            ApplyFold();
        }

        /// <summary>
        /// 折叠 = 四象限让位给列表，两者共用同一块高度。
        /// 用 IsVisible 切换而不是挪动布局，这样格子高度不变、列表也能拿到整屏。
        /// </summary>
        private void ApplyFold()
        {
            bool quad = _openBand == Band.None;

            QuadGrid.IsVisible = quad;
            PlanScroll.IsVisible = _openBand == Band.Plan;
            DoneScroll.IsVisible = _openBand == Band.Done;

            PlanChevron.Text = _openBand == Band.Plan ? "⌄" : "›";
            DoneChevron.Text = _openBand == Band.Done ? "⌄" : "›";

            // 展开的那条给一点底色：不然两条长得一样，看不出现在在看哪条
            PlanBand.BackgroundColor = _openBand == Band.Plan ? Color.FromArgb("#F1EFE8") : Colors.Transparent;
            DoneBand.BackgroundColor = _openBand == Band.Done ? Color.FromArgb("#F1EFE8") : Colors.Transparent;

            HeaderLabel.Text = quad
                ? "点一下卡片展开「详细 / 转小项 / 留成果 / 删除」；长按卡片拖到别的格子 = 改它有多着急、多重要。"
                : "再点一次底部这条标题，回到四象限。";
        }

        private void RenderBand()
        {
            if (_openBand == Band.Plan)
                Fill(PlanBody, _plans, isPlanBand: true, emptyHint: "没有还没形状的计划。");
            else if (_openBand == Band.Done)
                Fill(DoneBody, _done, isPlanBand: false, emptyHint: "还没有落实过的想法。");
        }

        private void Fill(VerticalStackLayout body, List<LocalIdea> items, bool isPlanBand, string emptyHint)
        {
            body.Children.Clear();

            var list = items
                .OrderByDescending(x => isPlanBand ? x.CreatedAt : (x.DoneAt > 0 ? x.DoneAt : x.CreatedAt))
                .ToList();

            if (list.Count == 0)
            {
                body.Children.Add(new Label
                {
                    Text = emptyHint,
                    FontSize = 13,
                    TextColor = Muted,
                    Margin = new Thickness(2, 6, 0, 0),
                });
                return;
            }

            foreach (var idea in list)
                body.Children.Add(BuildListCard(idea, isPlanBand));
        }

        /// <summary>
        /// 折叠带里的卡片：跟想法库同款（细描边 + 左正文右按钮）。
        ///
        /// 为什么抄那个样式、不自己设计：同一批数据在两页长成两个样子，
        /// 会让人以为是两种东西。这页只是换了个摆放位置，不是换了个物种。
        /// </summary>
        private View BuildListCard(LocalIdea idea, bool isPlanBand)
        {
            var info = new VerticalStackLayout { Spacing = 4 };

            var body = new Label
            {
                Text = idea.Text ?? string.Empty,
                FontSize = 14,
                LineBreakMode = LineBreakMode.WordWrap,
                TextColor = isPlanBand ? DeepInk : DoneInk,
            };

            if (!isPlanBand)
            {
                body.TextDecorations = TextDecorations.Strikethrough;
                // 「已落实」折叠带里的卡片点正文也弹完成详情，跟四象限格子里的已落实卡一致
                var infoTap = new TapGestureRecognizer();
                infoTap.Tapped += (_, _) => _ = ShowDoneInfoAsync(idea);
                body.GestureRecognizers.Add(infoTap);
            }

            info.Children.Add(body);

            string day = Period.DayStartOf(isPlanBand
                    ? idea.CreatedAt
                    : (idea.DoneAt > 0 ? idea.DoneAt : idea.CreatedAt))
                .ToString("MM-dd");

            string meta = isPlanBand
                ? day + (string.IsNullOrEmpty(idea.GoalId) ? string.Empty : " · 已转目标")
                : "已落实 · " + day;

            info.Children.Add(new Label
            {
                Text = meta,
                FontSize = 11,
                TextColor = isPlanBand ? IdeaKinds.ColorOf(idea.Kind) : Faint,
            });

            var actions = new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Start };

            if (isPlanBand)
            {
                if (string.IsNullOrEmpty(idea.GoalId))
                {
                    var smart = SmallButton("AI 拆目标", "#E7F0F9", "#185FA5");
                    smart.Clicked += async (_, _) => await DecomposeGoalWithAiAsync(idea);
                    actions.Children.Add(smart);

                    var convert = SmallButton("手动转目标", "#EEEDFE", "#534AB7");
                    convert.Clicked += async (_, _) => await ConvertToGoalAsync(idea);
                    actions.Children.Add(convert);

                    // 第二个出口：已经想清楚能动手了 → 进四象限。
                    // 只给出口不给入口 —— 反方向（能干的 → 计划）没有入口，那是把答应自己的事降级。
                    var canDo = new Label
                    {
                        Text = "能动手 ›",
                        FontSize = 11,
                        TextColor = Muted,
                        HorizontalOptions = LayoutOptions.End,
                    };
                    var canDoTap = new TapGestureRecognizer();
                    canDoTap.Tapped += async (_, _) => await PromoteToCanDoAsync(idea);
                    canDo.GestureRecognizers.Add(canDoTap);
                    actions.Children.Add(canDo);
                }
            }
            else if (idea.Done && ArtifactHelper.HasAny(idea))
            {
                // 落实过又留了成果 —— 这里就是那个"导航到成果"的入口
                var open = SmallButton("📄 成果", "#E8F1EA", "#2F6B3C");
                open.Clicked += async (_, _) => await OpenArtifactAsync(idea);
                actions.Children.Add(open);
            }
            else if (idea.Done)
            {
                var add = new Label
                {
                    Text = "留成果 ›",
                    FontSize = 11,
                    TextColor = LinkBlue,
                    HorizontalOptions = LayoutOptions.End,
                };
                var addTap = new TapGestureRecognizer();
                addTap.Tapped += async (_, _) => await EditArtifactAsync(idea);
                add.GestureRecognizers.Add(addTap);
                actions.Children.Add(add);
            }

            var grid = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 10,
            };
            grid.Add(info, 0);
            grid.Add(actions, 1);

            return new Border
            {
                Stroke = CardStroke,
                StrokeThickness = 1,
                Padding = new Thickness(14, 10),
                Content = grid,
            };
        }

        private static Button SmallButton(string text, string background, string foreground) => new()
        {
            Text = text,
            FontSize = 11,
            HeightRequest = 30,
            Padding = new Thickness(10, 0),
            CornerRadius = 8,
            BackgroundColor = Color.FromArgb(background),
            TextColor = Color.FromArgb(foreground),
        };

        // ============================================================
        // AI 目标拆解：生成的是草案，预览确认后才写入本地库
        // ============================================================

        private async Task DecomposeGoalWithAiAsync(LocalIdea idea, string note = "")
        {
            if (_aiBusy) return;
            _aiBusy = true;

            ShowAiLoading("AI 拆目标", "正在整理目标与当前阶段…");
            try
            {
                var result = await _ai.DecomposeGoalAsync(idea.Id, note);
                if (!AiSheetHost.IsVisible) return;

                if (!result.Ok || result.Draft is null)
                {
                    ShowAiError(result.Message);
                    return;
                }

                if (result.NeedsClarification)
                {
                    ShowAiClarification(idea, result.Question, note);
                    return;
                }

                ShowAiDraft(idea, result.Draft);
            }
            finally
            {
                _aiBusy = false;
            }
        }

        private void ShowAiClarification(LocalIdea idea, string question, string priorNote)
        {
            BeginAiSheet("还差一句");
            AiSheetBody.Children.Add(AiSectionLabel(question));

            var answer = SheetEditor("补充关键信息", string.Empty, 70);
            AiSheetBody.Children.Add(answer);

            var go = SmallButton("继续拆解", "#185FA5", "#FFFFFF");
            go.FontSize = 13;
            go.HeightRequest = 40;
            go.Clicked += async (_, _) =>
            {
                string extra = (answer.Text ?? string.Empty).Trim();
                string combined = string.IsNullOrWhiteSpace(priorNote)
                    ? extra
                    : (string.IsNullOrWhiteSpace(extra) ? priorNote : priorNote + "\n" + extra);
                await DecomposeGoalWithAiAsync(idea, combined);
            };
            AiSheetBody.Children.Add(go);
        }

        private void ShowAiDraft(LocalIdea idea, AiGoalDraft draft)
        {
            BeginAiSheet("AI 目标草案");

            var objective = SheetEntry("一个能验收的目标", draft.Objective, 60);
            AiSheetBody.Children.Add(AiSectionLabel("目标"));
            AiSheetBody.Children.Add(AiFormRow("结果", objective));

            var route = new List<string>();
            if (!string.IsNullOrWhiteSpace(draft.PhaseTitle))
                route.Add(draft.PhaseTitle.Trim());
            foreach (string p in draft.Phases)
            {
                if (!string.IsNullOrWhiteSpace(p) && !route.Contains(p.Trim()))
                    route.Add(p.Trim());
            }
            if (route.Count == 0) route.Add("当前阶段");

            var routeEditor = SheetEditor("每行一个阶段", string.Join("\n", route), 78);
            AiSheetBody.Children.Add(AiSectionLabel("阶段路线"));
            AiSheetBody.Children.Add(routeEditor);

            AiSheetBody.Children.Add(AiSectionLabel("关键结果"));
            var krControls = new List<DraftKeyResultControls>();

            DraftKeyResultControls NewKrControls(AiGoalKeyResultDraft kr) => new()
            {
                Statement = SheetEntry("可验证的结果", kr.Statement, 80),
                TargetText = SheetEntry("目标值，如 4 条", kr.TargetText, 60),
                Evidence = SheetEntry("怎么验收：链接 / 文件 / 记录", kr.Evidence, 100),
                TargetValue = kr.TargetValue,
                Unit = kr.Unit,
            };
            foreach (var kr in draft.KeyResults.Take(3))
                krControls.Add(NewKrControls(kr));
            if (krControls.Count == 0)
                krControls.Add(NewKrControls(new AiGoalKeyResultDraft()));

            var krHost = new VerticalStackLayout { Spacing = 8 };
            AiSheetBody.Children.Add(krHost);

            void RenderKeyResults()
            {
                krHost.Children.Clear();
                for (int i = 0; i < krControls.Count; i++)
                {
                    var control = krControls[i];
                    int index = i;
                    var remove = SmallButton("删除", "#F9E7E7", "#A32D2D");
                    remove.IsVisible = krControls.Count > 1;
                    remove.Clicked += (_, _) =>
                    {
                        if (krControls.Count <= 1) return;
                        krControls.Remove(control);
                        RenderKeyResults();
                    };

                    var head = new Grid
                    {
                        ColumnDefinitions =
                        {
                            new ColumnDefinition(GridLength.Star),
                            new ColumnDefinition(GridLength.Auto),
                        },
                    };
                    head.Add(AiFieldLabel($"KR {index + 1}"), 0);
                    head.Add(remove, 1);

                    var box = new Border
                    {
                        Stroke = CardStroke,
                        StrokeThickness = 1,
                        BackgroundColor = Color.FromArgb("#FAF9F5"),
                        Padding = new Thickness(8, 6),
                        Content = new VerticalStackLayout
                        {
                            Spacing = 5,
                            Children =
                            {
                                head,
                                AiFormRow("结果", control.Statement),
                                AiFormRow("目标值", control.TargetText),
                                AiFormRow("验收", control.Evidence),
                            },
                        },
                    };
                    krHost.Children.Add(box);
                }

                var add = SmallButton("＋ 添加关键结果", "#E7F0F9", "#185FA5");
                add.IsEnabled = krControls.Count < 3;
                add.HorizontalOptions = LayoutOptions.Start;
                add.Clicked += (_, _) =>
                {
                    if (krControls.Count >= 3) return;
                    krControls.Add(NewKrControls(new AiGoalKeyResultDraft()));
                    RenderKeyResults();
                };
                krHost.Children.Add(add);
            }
            RenderKeyResults();

            if (draft.Assumptions.Count > 0)
            {
                AiSheetBody.Children.Add(AiSectionLabel("AI 假设"));
                AiSheetBody.Children.Add(new Label
                {
                    Text = string.Join("\n", draft.Assumptions.Select(x => "· " + x)),
                    FontSize = 11,
                    TextColor = Muted,
                    LineBreakMode = LineBreakMode.WordWrap,
                });
            }

            AiSheetBody.Children.Add(AiSectionLabel("当前阶段 · 具体步骤"));
            var stepControls = new List<DraftStepControls>();
            foreach (var step in draft.Steps.Take(5))
            {
                stepControls.Add(NewDraftStepControls(step));
            }
            if (stepControls.Count == 0) stepControls.Add(NewDraftStepControls(new AiGoalStepDraft()));

            var stepsHost = new VerticalStackLayout { Spacing = 8 };
            AiSheetBody.Children.Add(stepsHost);

            void RenderSteps()
            {
                stepsHost.Children.Clear();
                for (int i = 0; i < stepControls.Count; i++)
                {
                    var control = stepControls[i];
                    int index = i;

                    var remove = SmallButton("删除", "#F9E7E7", "#A32D2D");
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
                    head.Add(AiFieldLabel($"步骤 {index + 1}"), 0);
                    head.Add(remove, 1);

                    var box = new Border
                    {
                        Stroke = CardStroke,
                        StrokeThickness = 1,
                        BackgroundColor = Color.FromArgb("#FAF9F5"),
                        Padding = new Thickness(8, 6),
                        Content = new VerticalStackLayout
                        {
                            Spacing = 5,
                            Children =
                            {
                                head,
                                AiFormRow("名称", control.Title),
                                AiFormRow("事情片", control.Piece),
                                AiFormRow("预计", control.Minutes),
                                AiFormRow("验收", control.DefinitionOfDone),
                            },
                        },
                    };
                    stepsHost.Children.Add(box);
                }

                var add = SmallButton("＋ 添加步骤", "#EAF3DE", "#3B6D11");
                add.IsEnabled = stepControls.Count < 5;
                add.HorizontalOptions = LayoutOptions.Start;
                add.Clicked += (_, _) =>
                {
                    if (stepControls.Count >= 5) return;
                    stepControls.Add(NewDraftStepControls(new AiGoalStepDraft()));
                    RenderSteps();
                };
                stepsHost.Children.Add(add);
            }
            RenderSteps();

            var validation = new Label
            {
                Text = string.Empty,
                FontSize = 11,
                TextColor = DangerRed,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            AiSheetBody.Children.Add(validation);

            var commit = SmallButton("创建目标并写入", "#185FA5", "#FFFFFF");
            commit.FontSize = 13;
            commit.HeightRequest = 42;
            commit.Clicked += async (_, _) =>
            {
                var edited = ReadEditedDraft(
                    objective, routeEditor, krControls, stepControls, out string error);
                if (edited is null)
                {
                    validation.Text = error;
                    return;
                }

                var saved = await SaveAiDraftAsGoalAsync(idea, edited);
                if (!saved.Ok)
                {
                    validation.Text = saved.Error;
                    return;
                }

                HideAiSheet();
                ShowStatus($"已创建目标「{Shorten(edited.Objective, 18)}」，首个步骤已准备开始。");
            };
            AiSheetBody.Children.Add(commit);

            var cancel = SmallButton("取消", "#F1EFE8", "#5F5E5A");
            cancel.HeightRequest = 36;
            cancel.Clicked += (_, _) => HideAiSheet();
            AiSheetBody.Children.Add(cancel);
        }

        private DraftStepControls NewDraftStepControls(AiGoalStepDraft step) => new()
        {
            Title = SheetEntry("步骤名称", step.Title, 120),
            Piece = BuildAiPiecePicker(step.PieceCode),
            Minutes = SheetEntry("分钟", step.EstimateMin > 0 ? step.EstimateMin.ToString() : "30", 4, numeric: true),
            DefinitionOfDone = SheetEditor("完成后能看到或检查的结果", step.DefinitionOfDone, 62),
        };

        private static AiGoalDraft? ReadEditedDraft(
            Entry objective,
            Editor routeEditor,
            IReadOnlyList<DraftKeyResultControls> krControls,
            IReadOnlyList<DraftStepControls> stepControls,
            out string error)
        {
            error = string.Empty;
            string title = (objective.Text ?? string.Empty).Trim();
            if (title.Length == 0)
            {
                error = "目标不能为空。";
                return null;
            }
            if (title.Length > 60)
            {
                error = "目标名称不能超过 60 字。";
                return null;
            }

            var phases = (routeEditor.Text ?? string.Empty)
                .Replace("\r", string.Empty)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (phases.Count == 0)
            {
                error = "至少保留一个阶段。";
                return null;
            }
            if (phases.Count > 6)
            {
                error = "阶段路线最多保留 6 行。";
                return null;
            }

            var keyResults = new List<AiGoalKeyResultDraft>();
            foreach (var control in krControls)
            {
                string statement = (control.Statement.Text ?? string.Empty).Trim();
                string targetText = (control.TargetText.Text ?? string.Empty).Trim();
                string evidence = (control.Evidence.Text ?? string.Empty).Trim();
                if (statement.Length == 0 && targetText.Length == 0 && evidence.Length == 0) continue;
                if (statement.Length == 0)
                {
                    error = "关键结果的结果描述不能为空。";
                    return null;
                }
                if (evidence.Length == 0)
                {
                    error = "每条关键结果都要有一个可检查的验收证据。";
                    return null;
                }
                keyResults.Add(new AiGoalKeyResultDraft
                {
                    Statement = statement,
                    TargetText = targetText,
                    TargetValue = control.TargetValue,
                    Unit = control.Unit,
                    Evidence = evidence,
                });
            }
            if (keyResults.Count == 0)
            {
                error = "至少保留一条关键结果。";
                return null;
            }

            var steps = new List<AiGoalStepDraft>();
            foreach (var control in stepControls)
            {
                string stepTitle = (control.Title.Text ?? string.Empty).Trim();
                string dod = (control.DefinitionOfDone.Text ?? string.Empty).Trim();
                string minuteText = (control.Minutes.Text ?? string.Empty).Trim();
                if (stepTitle.Length == 0 && dod.Length == 0 && minuteText.Length == 0) continue;
                if (stepTitle.Length == 0)
                {
                    error = "步骤名称不能为空。";
                    return null;
                }
                if (dod.Length == 0)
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
                    DefinitionOfDone = dod,
                });
            }
            if (steps.Count == 0)
            {
                error = "至少保留一个可执行步骤。";
                return null;
            }

            return new AiGoalDraft
            {
                Objective = title,
                PhaseTitle = phases[0],
                Phases = phases,
                KeyResults = keyResults,
                Steps = steps,
            };
        }

        private async Task<(bool Ok, string Error)> SaveAiDraftAsGoalAsync(
            LocalIdea idea, AiGoalDraft draft)
        {
            try
            {
                var all = (await _goals.GetByRangeAsync(0, long.MaxValue))
                    .Where(g => !g.Deleted)
                    .ToList();

                if (all.Any(g => string.Equals(g.SourceIdeaId, idea.Id, StringComparison.Ordinal)))
                {
                    return (false, "这条计划已经有目标了。");
                }

                if (all.Count(g => g.Status == 0) >= 3)
                {
                    return (false, "已有 3 个进行中的目标，先在目标总览暂停一个再创建。");
                }

                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                bool hasCurrent = all.Any(g => g.IsCurrent);
                var stepIds = draft.Steps.Select(_ => Guid.NewGuid().ToString("N")).ToList();

                var goal = new LocalGoal
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Title = draft.Objective,
                    Status = 0,
                    NextStep = draft.Steps[0].Title,
                    SourceIdeaId = idea.Id,
                    CurrentStepId = stepIds[0],
                    KeyResultsJson = GoalPlanJson.SerializeKeyResults(draft.KeyResults),
                    PhasePlanJson = GoalPlanJson.SerializePhases(draft.Phases),
                    IsCurrent = !hasCurrent,
                    StartedAt = now,
                    CreatedAt = now,
                    UpdatedAt = now,
                    Deleted = false,
                    Synced = false,
                    SyncedAt = 0,
                };
                await _goals.InsertAsync(goal);

                for (int i = 0; i < draft.Steps.Count; i++)
                {
                    var source = draft.Steps[i];
                    var step = new LocalGoalStep
                    {
                        Id = stepIds[i],
                        GoalId = goal.Id,
                        Title = source.Title,
                        Status = i == 0 ? 1 : 0,
                        PieceCode = Pieces.Canonical(source.PieceCode),
                        EstimateMin = source.EstimateMin,
                        DefinitionOfDone = source.DefinitionOfDone,
                        Phase = 1,
                        SourceIdeaId = string.Empty,
                        SortOrder = (i + 1) * 10,
                        CreatedAt = now,
                        UpdatedAt = now,
                        Deleted = false,
                        Synced = false,
                        SyncedAt = 0,
                    };
                    await _goalSteps.InsertAsync(step);
                }

                idea.GoalId = goal.Id;
                idea.UpdatedAt = now;
                idea.TouchedAt = now;
                idea.Synced = false;
                await _ideas.UpdateAsync(idea);

                _ = _goalSync.SyncAsync();
                _ = _goalStepSync.SyncAsync();
                _ = _ideaSync.SyncAsync();
                await LoadAsync();
                return (true, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, "写入失败：" + ex.Message);
            }
        }

        private void ShowAiLoading(string title, string text)
        {
            BeginAiSheet(title);
            AiSheetBody.Children.Add(new ActivityIndicator
            {
                IsRunning = true,
                Color = LinkBlue,
                HorizontalOptions = LayoutOptions.Center,
                Margin = new Thickness(0, 18),
            });
            AiSheetBody.Children.Add(new Label
            {
                Text = text,
                FontSize = 12,
                TextColor = Muted,
                HorizontalTextAlignment = TextAlignment.Center,
            });
        }

        private void ShowAiError(string message)
        {
            BeginAiSheet("这次没拆出来");
            AiSheetBody.Children.Add(AiSectionLabel(
                string.IsNullOrWhiteSpace(message) ? "可以重试，或用手动转目标。" : message));
            var close = SmallButton("关闭", "#F1EFE8", "#5F5E5A");
            close.HeightRequest = 38;
            close.Clicked += (_, _) => HideAiSheet();
            AiSheetBody.Children.Add(close);
        }

        private void BeginAiSheet(string title)
        {
            double screen = Height > 0 ? Height : 800;
            double cardMax = Math.Max(320, screen * 0.84);
            AiSheetCard.MaximumHeightRequest = cardMax;
            AiSheetScroll.MaximumHeightRequest = Math.Max(240, cardMax - 56);
            AiSheetTitle.Text = title;
            AiSheetBody.Children.Clear();
            AiSheetHost.IsVisible = true;
            _ = AiSheetScroll.ScrollToAsync(0, 0, false);
        }

        private void HideAiSheet()
        {
            AiSheetHost.IsVisible = false;
            AiSheetBody.Children.Clear();
        }

        private void OnAiSheetBackdropTapped(object? sender, TappedEventArgs e) => HideAiSheet();

        private void OnAiSheetCardTapped(object? sender, TappedEventArgs e)
        {
        }

        private Picker BuildAiPiecePicker(string code)
        {
            string canonical = Pieces.Canonical(code);
            var picker = new Picker
            {
                FontSize = 12,
                HeightRequest = 38,
                TextColor = Ink,
                BackgroundColor = Colors.White,
            };
            int selected = 0;
            for (int i = 0; i < Pieces.All.Count; i++)
            {
                picker.Items.Add(Pieces.All[i].DefaultName);
                if (string.Equals(Pieces.All[i].Code, canonical, StringComparison.Ordinal))
                    selected = i;
            }
            picker.SelectedIndex = selected;
            return picker;
        }

        private static Entry SheetEntry(string placeholder, string text, int maxLength, bool numeric = false) => new()
        {
            Text = text ?? string.Empty,
            Placeholder = placeholder,
            MaxLength = maxLength,
            Keyboard = numeric ? Keyboard.Numeric : Keyboard.Default,
            FontSize = 12,
            HeightRequest = 38,
            TextColor = Ink,
            PlaceholderColor = Faint,
            BackgroundColor = Colors.White,
        };

        private static Editor SheetEditor(string placeholder, string text, double height) => new()
        {
            Text = text ?? string.Empty,
            Placeholder = placeholder,
            FontSize = 12,
            HeightRequest = height,
            TextColor = Ink,
            PlaceholderColor = Faint,
            BackgroundColor = Colors.White,
        };

        private static Grid AiFormRow(string label, View control)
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
            grid.Add(new Label
            {
                Text = label,
                FontSize = 11,
                TextColor = Muted,
                VerticalOptions = LayoutOptions.Center,
            }, 0);
            grid.Add(control, 1);
            return grid;
        }

        private static Label AiSectionLabel(string text) => new()
        {
            Text = text,
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
            TextColor = Ink,
            LineBreakMode = LineBreakMode.WordWrap,
        };

        private static Label AiFieldLabel(string text) => new()
        {
            Text = text,
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            TextColor = Muted,
        };

        /// <summary>
        /// 计划 → 能干的。**只允许这一个方向**：想清楚了能进四象限；
        /// 反方向（能干的 → 计划）在界面上没有入口 —— 那是把答应自己的事降级，等于逃避。
        /// </summary>
        private async Task PromoteToCanDoAsync(LocalIdea idea)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            idea.PlanKind = 0;
            idea.TouchedAt = now;
            idea.UpdatedAt = now;
            idea.Synced = false;

            await _ideas.UpdateAsync(idea);
            await LoadAsync();

            // 刚升级的那条落在 Ⅱ，不额外标记 —— 它自己会浮到格子上面（按最后被碰过的时间排）。
            ShowStatus("已放进四象限（Ⅱ 重要不紧急）。");
            _ = _ideaSync.SyncAsync();
        }

        /// <summary>
        /// 转成目标。和想法库同一套做法：**预填**原文让人改成一句能判断做没做完的话，
        /// 不自动生成目标名 —— 想法原文往往带着情绪，直接当目标名永远不会有"做完"的一天。
        /// </summary>
        private async Task ConvertToGoalAsync(LocalIdea idea)
        {
            string? title = await TextEditorPage.ShowAsync("转成目标",
                initial: TextShape.Condense(idea.Text, 30),
                placeholder: "改成一句能判断「做没做完」的话",
                compact: false,
                maxLength: 60);

            if (title is null) return;
            if (title.Length == 0) return;

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var goals = await _goals.GetByRangeAsync(0, long.MaxValue);
            bool hasCurrent = goals.Any(g => g.IsCurrent);

            var goal = new LocalGoal
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = title,
                Status = 0,
                NextStep = string.Empty,
                SourceIdeaId = idea.Id,
                CurrentStepId = string.Empty,
                IsCurrent = !hasCurrent,
                StartedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
                Deleted = false,
                Synced = false,
                SyncedAt = 0,
            };

            await _goals.InsertAsync(goal);

            idea.GoalId = goal.Id;
            idea.UpdatedAt = now;
            idea.TouchedAt = now;
            idea.Synced = false;
            await _ideas.UpdateAsync(idea);

            await LoadAsync();

            ShowStatus($"已建目标「{title}」—— 去目标页给它配时间片，想法才算真的开始。");

            _ = _goalSync.SyncAsync();
            _ = _ideaSync.SyncAsync();
        }

        /// <summary>
        /// 能干的想法 → 某个目标下的小项（R18）。选目标 → 建小项 → 想法打上"已转"标。
        /// 用 idea.GoalId 做去重标：转过一次的不再出「转小项」，跟「转成目标」共用口径。
        /// </summary>
        private async Task ConvertToStepAsync(LocalIdea idea)
        {
            var goals = (await _goals.GetByRangeAsync(0, long.MaxValue))
                .Where(g => !g.Deleted && g.Status != 2 && g.Status != 3)
                .OrderByDescending(g => g.IsCurrent)
                .ThenByDescending(g => g.StartedAt)
                .ToList();

            if (goals.Count == 0)
            {
                ShowStatus("还没有可挂的目标 —— 先「转成目标」建一个，或去目标页从计划转。");
                return;
            }

            var options = goals.Select((g, i) => $"{i + 1}. {Shorten(g.Title, 18)}").ToArray();
            string? pick = await DisplayActionSheet("挂到哪个目标？", "取消", null, options);
            if (string.IsNullOrEmpty(pick) || pick == "取消") return;

            var goal = goals.ElementAtOrDefault(Array.IndexOf(options, pick));
            if (goal is null) return;

            // 想法原文常常是一整段（带背景和情绪），整段直接当小项名，表格里会挤成一片。
            // 但**不压缩、不限字数**：小项详情面板能滚，长名字不会再把内容顶出屏幕；
            // 之前那个"取第一句"的预填遇到 "1. xxx" 会在编号的点上切断，预填出来就一个「1」
            // （用户真遇到了）。原文整段丢进输入框，想改就改，不改也是完整的。
            string? title = await TextEditorPage.ShowAsync("转成小项",
                initial: (idea.Text ?? string.Empty).Trim(),
                placeholder: "一句话说清这条要做完什么",
                compact: true,
                maxLength: 0);

            if (title is null) return;
            title = title.Trim();
            if (title.Length == 0) return;

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var existing = await _goalSteps.GetAllAsync();
            var mine = existing.Where(s => !s.Deleted && s.GoalId == goal.Id).ToList();

            var step = new LocalGoalStep
            {
                Id = Guid.NewGuid().ToString("N"),
                GoalId = goal.Id,
                Title = title,
                Status = 0,
                PieceCode = "work",
                EstimateMin = 0,
                SourceIdeaId = idea.Id,
                SortOrder = mine.Count == 0 ? 10 : mine.Max(s => s.SortOrder) + 10,
                CreatedAt = now,
                UpdatedAt = now,
                Deleted = false,
                Synced = false,
                SyncedAt = 0,
            };
            await _goalSteps.InsertAsync(step);

            idea.GoalId = goal.Id;
            idea.UpdatedAt = now;
            idea.TouchedAt = now;
            idea.Synced = false;
            await _ideas.UpdateAsync(idea);

            await LoadAsync();
            ShowStatus($"已挂到「{Shorten(goal.Title, 14)}」当小项 —— 去目标总览排它。");

            _ = _goalStepSync.SyncAsync();
            _ = _ideaSync.SyncAsync();
        }

        private async void OnRefreshClicked(object? sender, EventArgs e)
        {
            await LoadAsync();
            ShowStatus("已刷新。");
        }
    }
}
