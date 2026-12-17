using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;
using PersonalHub.Client.Controls;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 想法库（R6）：看 + 整理 + 「转成目标」+「已落实」。
    ///
    /// 四条设计约束：
    ///  1. **不显示"未处理 N 条"**。想法库不是待办清单，一旦有积压计数，
    ///     人就会开始有"要清空它"的压力，然后放弃记录。
    ///  2. **不做自动生成目标**。只有用户自己点「转成目标」。
    ///     系统判断不了哪条想法值得做，判断错了代价是"多了一堆假目标"，比没有更糟。
    ///  3. **文字点开看全**（TextPeek），不进第二层详情页 —— 想法本身就只有一段话，
    ///     再包一层详情页等于让用户点两次才能看完一段话。
    ///  4. **「已落实」是回看的标记，不是流程状态**。它和「转成目标」互不推导：
    ///     转了目标的可能一直没做成，没转目标的小事也可能直接做完了。
    ///     所以列表里只有"已落实 N 条"这个正数，永远没有"还有 N 条没落实"。
    ///
    /// 「看多少」交给一个范围选择器（见 <see cref="Ranges"/>），而不是一次性全渲染：
    ///   按数量（最近 100 / 300 条）—— 想"再看一点"，这是最直观的口径
    ///   按日期（近 7 / 30 天）      —— 想"翻这阵子"，日期才对得上记忆
    ///   全部                        —— 攒了几年之后偶尔想从头看一遍
    /// 三种口径共用一个"更早的 100 条"按钮：无论选哪种，渲染都按 100 条一批往后放，
    /// 一次性把 2000 张卡片塞进 ScrollView 会卡死，而分页查询会让"还有没有更早的"变成猜不准的问题。
    ///
    /// 本机没有的，从服务端补（<see cref="IdeaHistoryService"/>）。
    /// 以前这页只读本地，而想法没有镜像 —— 卸载重装之后服务端明明有 12 条，界面却是空的。
    /// </summary>
    public partial class IdeaListPage : ContentPage
    {
        /// <summary>一批渲染多少条。</summary>
        private const int PageSize = 100;

        /// <summary>
        /// 范围口径。Count &gt; 0 = 按数量（最近 N 条）；Days &gt; 0 = 按日期（近 N 天）；
        /// 两个都是 0 = 全部。
        /// </summary>
        private sealed record IdeaRange(string Label, int Count, int Days);

        private static readonly IdeaRange[] Ranges =
        {
            new("最近 100 条", 100, 0),
            new("最近 300 条", 300, 0),
            new("近 7 天", 0, 7),
            new("近 30 天", 0, 30),
            new("全部", 0, 0),
        };

        public ICommand IdeaCommand { get; }

        private static readonly Color ChipBg = Color.FromArgb("#F1EFE8");
        private static readonly Color ChipText = Color.FromArgb("#2C2C2A");
        private static readonly Color ChipActiveBg = Color.FromArgb("#185FA5");

        /// <summary>已落实用的绿。与「计划行动」同色：落实本来就是"计划那类想法"的终点。</summary>
        private static readonly Color DoneColor = Color.FromArgb("#3B6D11");

        /// <summary>信念用的琥珀色：跟"已落实"区分开，也别跟类型筛选抢眼。</summary>
        private static readonly Color BeliefColor = Color.FromArgb("#BA7517");

        /// <summary>作废用的红：对应缺陷单里「作废」那行的观感 —— 不是错误红，是"这行不用看了"的红。</summary>
        private static readonly Color VoidedColor = Color.FromArgb("#C4372C");

        private readonly LocalRecordStore<LocalIdea> _ideas;
        private readonly ArtifactImageStore _artifactImages;
        private readonly LocalRecordStore<LocalGoal> _goals;
        private readonly LocalRecordStore<LocalGoalStep> _goalSteps;   // R29：想法标落实时反向完成目标侧的小项
        private readonly LocalRecordStore<LocalIdeaLink> _ideaLinks;
        private readonly RecordSyncService<LocalIdea> _ideaSync;
        private readonly RecordSyncService<LocalGoal> _goalSync;
        private readonly RecordSyncService<LocalGoalStep> _goalStepSync;
        private readonly RecordSyncService<LocalIdeaLink> _linkSync;
        private readonly IdeaHistoryService _history;

        /// <summary>-1 = 全部。</summary>
        private int _filter = -1;

        /// <summary>
        /// 只看已落实的。
        ///
        /// 它和「未处理」是两回事：这里只是"回看我做成了哪些"的视角开关，
        /// 关掉的时候不会告诉你"还有几条没落实" —— 想法库不给人积压感。
        /// </summary>
        private bool _doneOnly;

        /// <summary>只看信念（R8）。跟「已落实」一样是视角开关，不是流程状态。</summary>
        private bool _beliefOnly;

        /// <summary>只看作废的（R8.2）。平时作废的混在列表里（灰字删除线），这个开关专门翻它们。</summary>
        private bool _voidedOnly;

        /// <summary>当前范围。默认按数量取最近 100 条：想"再看一点"比想"某一天"常见得多。</summary>
        private IdeaRange _range = Ranges[0];

        /// <summary>这一轮可见上限。改范围或改筛选时重置成一批。</summary>
        private int _renderLimit = PageSize;

        /// <summary>上一张卡片属于哪一天（自然日起点，毫秒）。null = 还没有，或时间未知那组。</summary>
        private long? _lastDayKey;

        // ============================================================
        // 搜索（R8.1）
        // ============================================================

        /// <summary>搜索框原文，用来回显条件。</summary>
        private string _search = string.Empty;

        /// <summary>解析后的词：必须包含的 / 必须排除的。</summary>
        private List<string> _searchTerms = new();
        private List<string> _searchExcludes = new();

        /// <summary>
        /// 输入防抖：每敲一个字就重建 100 张卡会明显卡手。
        /// 用「代数」而不是 CancellationTokenSource：CTS 在上一次 Task.Delay 还挂着时被
        /// Cancel+Dispose，await 那里会抛 ObjectDisposedException（不是 OperationCanceledException），
        /// async void 接不住 —— 连续输入必崩。代数只做整数比较，没有可释放的东西，没有竞态。
        /// </summary>
        private int _searchGen;

        /// <summary>加载代数：防止两次 LoadAsync 交错渲染出两份卡片。</summary>
        private int _loadSeq;

        /// <summary>
        /// 是否已经加载过一次。首次进入同步加载（离线也立刻有内容）；
        /// 从四象限这类子页返回时错峰 —— 让 Shell 返回动画先走完，再重建列表。
        /// R14.5 只把网络补拉挪到后台，没动这里的 await LoadAsync，退出那一下仍顿。
        /// </summary>
        private bool _loadedOnce;

        /// <summary>上次从服务端补拉的时刻。返回时 30 秒内不再联网，避免每次进出都全量重建两遍。</summary>
        private DateTime _lastPull = DateTime.MinValue;

        /// <summary>本轮渲染出来的卡片，供 ↑↓ 跳转与高亮。</summary>
        private readonly List<View> _renderedCards = new();

        /// <summary>当前停在第几个命中（0 基）。</summary>
        private int _hitIndex;

        // ============================================================
        // 想法关系（R9）
        // ============================================================

        /// <summary>
        /// 端点 → 关系边。建卡时从这里查"这张卡连着谁"。
        /// 边是软引用，端点被删/作废不删边 —— 显示时目标查不到就标灰。
        /// </summary>
        private Dictionary<string, List<LocalIdeaLink>> _linksByIdea = new();

        /// <summary>id → 正文前 30 字。关系行把 id 翻成人话；**含已作废/已删除的行**。</summary>
        private Dictionary<string, string> _textById = new();

        /// <summary>id → 当前渲染出来的卡片，供关联跳转（ScrollToAsync 需要 View）。</summary>
        private readonly Dictionary<string, View> _cardsById = new();

        public IdeaListPage(
            LocalRecordStore<LocalIdea> ideas,
            LocalRecordStore<LocalGoal> goals,
            LocalRecordStore<LocalGoalStep> goalSteps,
            LocalRecordStore<LocalIdeaLink> ideaLinks,
            RecordSyncService<LocalIdea> ideaSync,
            RecordSyncService<LocalGoal> goalSync,
            RecordSyncService<LocalGoalStep> goalStepSync,
            RecordSyncService<LocalIdeaLink> linkSync,
            IdeaHistoryService history,
            ArtifactImageStore artifactImages)
        {
            InitializeComponent();

            IdeaCommand = new Command<IdeaActionSheet.Item>(OnIdeaAction);//绑定switch分支方法
            _ideas = ideas;
            _goals = goals;
            _goalSteps = goalSteps;
            _ideaLinks = ideaLinks;
            _ideaSync = ideaSync;
            _goalSync = goalSync;
            _goalStepSync = goalStepSync;
            _linkSync = linkSync;
            _history = history;
            _artifactImages = artifactImages;

            BuildFilterChips();
            RangeBtn.Text = $"范围：{_range.Label}";
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();

            if (!_loadedOnce)
            {
                // 首次进入：同步加载，离线也立刻有内容 —— 这一下没有转场动画在抢。
                _loadedOnce = true;
                await LoadAsync();
                _ = PullFromServerAsync();
                return;
            }

            // 从子页（四象限/录入等）返回：直接重建，不再人为等 250ms。
            // 那个等待本是为了错开 Shell 返回动画，但表现为"退出顿一下" —— 体感更差。
            // LoadCoreAsync 自带 _loadSeq 代数保护：查询期间若用户又切筛选，旧那批自动放弃，不会叠卡。
            if (!IsLoaded) return;

            await LoadAsync();
            _ = PullFromServerAsync();
        }

        /// <summary>
        /// 从服务端补本机没有的想法。失败什么都不做 —— 这页本来就有本地那份。
        /// 火后不理（OnAppearing 不再 await），所以 UI 更新要自己回主线程。
        /// </summary>
        private async Task PullFromServerAsync()
        {
            // 30 秒内不重复联网：频繁进出想法库时，每次都拉取 + 有变更二次重建，是卡顿主因之一。
            if (DateTime.UtcNow - _lastPull < TimeSpan.FromSeconds(30)) return;
            _lastPull = DateTime.UtcNow;

            var r = await _history.PullAsync();

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                if (r.Added > 0 || r.Updated > 0)
                {
                    await LoadAsync();
                    SyncLabel.Text = $"服务端共 {r.RemoteTotal} 条，补回 {r.Added} 条。";
                    return;
                }

                // 没变化就不留字：这行是"解释这一页从哪来的"，不是状态监视器
                SyncLabel.Text = r.Ok ? string.Empty : "这次没连上服务端 —— 这页只有本机记的。";
            });
        }

        // ============================================================
        // 筛选
        // ============================================================

        private void BuildFilterChips()
        {
            FilterChips.Children.Clear();

            AddFilterChip(-1, "全部");
            foreach (var k in IdeaKinds.All)
            {
                AddFilterChip(k.Kind, k.Label);
            }

            AddDoneChip();
            AddBeliefChip();
            AddVoidedChip();
        }

        /// <summary>
        /// 「作废」开关（R8.2）。跟「已落实」「信念」同款：独立一维视角，不是类型。
        /// 平时作废的行就混在列表里（灰字删除线），这个 chip 是"专门翻废案"时用的。
        /// </summary>
        private void AddVoidedChip()
        {
            var chip = new Button
            {
                Text = "✕ 作废",
                FontSize = 12,
                HeightRequest = 32,
                Padding = new Thickness(13, 0),
                CornerRadius = 16,
                Margin = new Thickness(0, 0, 8, 8),
            };

            StyleVoidedChip(chip);
            chip.Clicked += OnVoidedFilterClicked;
            FilterChips.Children.Add(chip);
        }

        private void StyleVoidedChip(Button chip)
        {
            chip.BackgroundColor = _voidedOnly ? VoidedColor : ChipBg;
            chip.TextColor = _voidedOnly ? Colors.White : ChipText;
            chip.BorderWidth = 0;
        }

        private async void OnVoidedFilterClicked(object? sender, EventArgs e)
        {
            if (sender is not Button chip) return;

            _voidedOnly = !_voidedOnly;
            StyleVoidedChip(chip);

            _renderLimit = PageSize;
            await LoadAsync();
        }

        /// <summary>
        /// 「信念」开关（R8）。和「已落实」同理：它是独立一维，不是第五种类型。
        /// 用处只有一个 —— 玩拼词时能从一堆想法里直接把信念捞出来。
        /// </summary>
        private void AddBeliefChip()
        {
            var chip = new Button
            {
                Text = "◆ 信念",
                FontSize = 12,
                HeightRequest = 32,
                Padding = new Thickness(13, 0),
                CornerRadius = 16,
                Margin = new Thickness(0, 0, 8, 8),
            };

            StyleBeliefChip(chip);
            chip.Clicked += OnBeliefFilterClicked;
            FilterChips.Children.Add(chip);
        }

        private void StyleBeliefChip(Button chip)
        {
            chip.BackgroundColor = _beliefOnly ? BeliefColor : ChipBg;
            chip.TextColor = _beliefOnly ? Colors.White : ChipText;
            chip.BorderWidth = 0;
        }

        private async void OnBeliefFilterClicked(object? sender, EventArgs e)
        {
            if (sender is not Button chip) return;

            _beliefOnly = !_beliefOnly;
            StyleBeliefChip(chip);

            _renderLimit = PageSize;
            await LoadAsync();
        }

        /// <summary>
        /// 「已落实」开关。它是**独立于类型**的一维筛选，不是第五种类型 ——
        /// 塞进类型 chips 里会让"未分类"和"已落实"看起来互斥，而它们根本不是一回事。
        /// </summary>
        private void AddDoneChip()
        {
            var chip = new Button
            {
                Text = "✓ 已落实",
                FontSize = 12,
                HeightRequest = 32,
                Padding = new Thickness(13, 0),
                CornerRadius = 16,
                Margin = new Thickness(0, 0, 4, 4),
            };

            StyleDoneChip(chip);
            chip.Clicked += OnDoneFilterClicked;
            FilterChips.Children.Add(chip);
        }

        private void StyleDoneChip(Button chip)
        {
            chip.BackgroundColor = _doneOnly ? DoneColor : ChipBg;
            chip.TextColor = _doneOnly ? Colors.White : ChipText;
            chip.BorderWidth = 0;
        }

        private async void OnDoneFilterClicked(object? sender, EventArgs e)
        {
            if (sender is not Button chip) return;

            _doneOnly = !_doneOnly;
            StyleDoneChip(chip);

            _renderLimit = PageSize;   // 换了视角就回到第一批
            await LoadAsync();
        }

        private void AddFilterChip(int kind, string label)
        {
            var chip = new Button
            {
                // 「计划行动」点进去是另一页（四象限），加个箭头让人知道会有跳转，
                // 而不是以为点了没反应。其它类型原地筛选，不加。
                Text = kind == 3 ? label + " ›" : label,
                FontSize = 12,
                HeightRequest = 32,
                Padding = new Thickness(13, 0),
                CornerRadius = 16,
                Margin = new Thickness(0, 0, 4, 4),
                CommandParameter = kind,
            };

            StyleFilterChip(chip, kind);
            chip.Clicked += OnFilterClicked;
            FilterChips.Children.Add(chip);
        }

        private void StyleFilterChip(Button chip, int kind)
        {
            bool active = kind == _filter;
            chip.BackgroundColor = active ? ChipActiveBg : ChipBg;
            chip.TextColor = active ? Colors.White : ChipText;
            chip.BorderWidth = 0;
        }

        private async void OnFilterClicked(object? sender, EventArgs e)
        {
            if (sender is not Button b || b.CommandParameter is not int kind) return;

            // 「计划行动」不是一个列表，是一张地图（R11）。
            // 点它直接进四象限，不在这里过滤：那个类型的两半（能干的 / 计划）
            // 在那一页里各自有位置，而列表形态会把"要动手的"和"还没形状的"重新混回去。
            if (kind == 3)
            {
                await Shell.Current.GoToAsync(RecordCatalog.QuadrantRoute);
                return;
            }

            _filter = kind;

            foreach (var child in FilterChips.Children)
            {
                if (child is Button c && c.CommandParameter is int k) StyleFilterChip(c, k);
            }

            _renderLimit = PageSize;
            await LoadAsync();
        }

        // ============================================================
        // 范围（看多少）
        // ============================================================

        /// <summary>
        /// 一个按钮 + 一个 ActionSheet，而不是把五个档位做成 chips 铺在顶上。
        ///
        /// 理由：范围不是筛选条件。筛选（类型、已落实）是"我想看哪一类"，
        /// 会反复切；范围是"这页显示到哪儿"，选一次能管很久。
        /// 把它做成第二排 chips 会让顶上两排挤在一起，而且每排都在抢同一个视觉权重。
        /// </summary>
        private async void OnRangeClicked(object? sender, EventArgs e)
        {
            var labels = Ranges.Select(r => r.Label).ToArray();
            string pick = await DisplayActionSheet("显示多少", "取消", null, labels);

            if (string.IsNullOrEmpty(pick) || pick == "取消") return;

            var range = Ranges.FirstOrDefault(r => r.Label == pick);
            if (range is null) return;

            _range = range;
            _renderLimit = PageSize;
            RangeBtn.Text = $"范围：{_range.Label}";

            await LoadAsync();
        }

        /// <summary>
        /// 只解析范围，不改数组顺序 —— 排序永远是"新的在上"。
        ///
        /// 为什么不给"最早的在上"：想法库的用法是"最近在想什么"，
        /// 倒着读一年前的想法不是任何人会做的事；多一个开关只多一个要想的状态。
        /// </summary>
        private List<LocalIdea> ApplyRange(List<LocalIdea> all)
        {
            var ordered = all.OrderByDescending(x => x.CreatedAt).ToList();

            if (_range.Count > 0) return ordered.Take(_range.Count).ToList();

            if (_range.Days > 0)
            {
                var (from, _) = Period.LastDays(_range.Days);
                return ordered.Where(x => x.CreatedAt >= from).ToList();
            }

            return ordered;
        }

        // ============================================================
        // 列表
        // ============================================================

        /// <summary>
        /// 读库 + 重建列表。整段兜一层：这页的调用点大多是 `async void`（搜索/筛选/换范围），
        /// 一旦这里抛出去，安卓上直接闪退 —— 让它变成页脚一行字，比让 App 消失好。
        /// </summary>
        private async Task LoadAsync()
        {
            try
            {
                await LoadCoreAsync();
            }
            catch (Exception ex)
            {
                ReportError("读取", ex);
            }
        }

        private async Task LoadCoreAsync()
        {
            int seq = ++_loadSeq;
            var snap = await QueryAsync();

            // 查库期间又有新的搜索/加载进来了：这次是旧口径，放弃渲染。
            // 否则两次加载交错，会把两批卡片叠在同一列里。
            if (seq != _loadSeq) return;

            // R9：关系边 + id→文本。边表很小（人手建的关系不会多），全量载入换字典，
            // 建卡时不用每张卡查一次库。
            var links = await _ideaLinks.GetByRangeAsync(0, long.MaxValue);

            // 上一次查询期间有边被改：等下一轮，别拿旧口径渲染。
            if (seq != _loadSeq) return;

            _linksByIdea = new Dictionary<string, List<LocalIdeaLink>>();
            foreach (var l in links)
            {
                if (l.Deleted) continue;

                if (!_linksByIdea.TryGetValue(l.FromId, out var a))
                {
                    a = new List<LocalIdeaLink>();
                    _linksByIdea[l.FromId] = a;
                }
                a.Add(l);

                if (!_linksByIdea.TryGetValue(l.ToId, out var b))
                {
                    b = new List<LocalIdeaLink>();
                    _linksByIdea[l.ToId] = b;
                }
                b.Add(l);
            }

            // id → 正文（含作废/删除的行：目标不在了也要能显示"已不在库"，而不是 id）
            // GroupBy 而不是直接 ToDictionary：同一个 id 出现两次时 ToDictionary 会抛 ArgumentException
            // （参数重复），那是整页崩掉，而不是某一行显示得难看。
            _textById = snap.All
                .GroupBy(x => x.Id, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => Shorten(g.First().Text, 30),
                    StringComparer.Ordinal);

            var render = snap.Filtered.Take(_renderLimit).ToList();

            _lastDayKey = null;          // 整页重建，日期分节从头算
            _renderedCards.Clear();
            _cardsById.Clear();
            IdeaRows.Children.Clear();
            RenderWithDayHeaders(render);

            // 还有没显示的才给按钮。全部显示完就不留一个永远点不动的"更早"
            MoreBtn.IsVisible = snap.Filtered.Count > render.Count;

            bool searching = _searchTerms.Count > 0 || _searchExcludes.Count > 0;

            // 搜索时范围让位给「全库搜」，按钮上直说 —— 否则"明明有却搜不到"会被当成 bug
            RangeBtn.Text = searching ? "搜索中 · 全库" : $"范围：{_range.Label}";

            bool canJump = searching && render.Count > 0;

            // 词改窄了之后原来的下标可能越界，回到第一条
            if (_hitIndex >= render.Count) _hitIndex = 0;

            PrevHitBtn.IsVisible = canJump;
            NextHitBtn.IsVisible = canJump;
            HitLabel.Text = searching
                ? (render.Count == 0 ? "0/0" : $"{_hitIndex + 1}/{render.Count}")
                : string.Empty;

            EmptyLabel.IsVisible = render.Count == 0;
            EmptyLabel.Text = snap.All.Count == 0
                ? "库里还是空的。回上一页写一句就有一条 —— 不需要组织语言。"
                : searching && snap.HitsBeforeChips == 0
                    ? "没搜到。试试少一个词，或者去掉 - 开头的排除词。"
                    : searching && snap.HitsBeforeChips > 0
                        ? $"搜到 {snap.HitsBeforeChips} 条，但被上面的类型/信念筛选排掉了。点一下「全部」就能看到。"
                        : snap.Scope.Count == 0
                            ? $"{_range.Label}里没有想法。换个范围就能看到更早的。"
                            : _voidedOnly
                                ? "这个范围里还没有作废的想法。在想法行的「⋯」菜单里可以作废。"
                                : _beliefOnly
                                ? "这个范围里还没有信念。在想法行的「⋯」菜单里「升为信念」，把值得反复刻的那句挑出来。"
                                : _doneOnly
                                    ? "这个范围里还没有标成「已落实」的想法。它不是待办，标不标都行。"
                                    : "这个筛选下还没有想法。";

            CountLabel.Text = snap.All.Count == 0
                ? string.Empty
                : BuildCountText(snap, render);

            ApplyHitHighlight();

            await RefreshStatusAsync();
        }

        private sealed record Snapshot(List<LocalIdea> All, List<LocalIdea> Scope, List<LocalIdea> Filtered, int HitsBeforeChips);

        /// <summary>
        /// 读库 + 套范围 + 套筛选。范围先切、筛选后套（原因见 LoadAsync 里的注释）。
        /// 抽出来是因为「更早」也要重算一遍，两边必须用同一个口径。
        ///
        /// 搜索是唯一一个**越过范围**的口径：范围是"翻着看"用的，搜东西时它只会让你
        /// 搜不到半年前那条明明存在的想法。所以有搜索词时直接拿全库。
        /// </summary>
        private async Task<Snapshot> QueryAsync()
        {
            var all = await _ideas.GetByRangeAsync(0, long.MaxValue);

            bool searching = _searchTerms.Count > 0 || _searchExcludes.Count > 0;

            var scope = searching
                ? all.OrderByDescending(x => x.CreatedAt).ToList()
                : ApplyRange(all);

            var hits = searching ? scope.Where(Matches).ToList() : scope;
            int hitsBeforeChips = hits.Count;

            var filtered = _filter < 0
                ? hits
                : hits.Where(x => x.Kind == _filter).ToList();

            if (_doneOnly) filtered = filtered.Where(x => x.Done).ToList();
            if (_beliefOnly) filtered = filtered.Where(x => x.IsBelief).ToList();
            if (_voidedOnly) filtered = filtered.Where(x => x.IsVoided).ToList();

            return new Snapshot(all, scope, filtered, hitsBeforeChips);
        }

        /// <summary>
        /// 再放一批出来。**追加而不是重建**：重建会把 ScrollView 顶回最上面，
        /// 用户点了底部的"更早"却被弹回最新一条，等于每次都要重新滑一遍。
        /// </summary>
        private async void OnShowMoreClicked(object? sender, EventArgs e)
        {
            try
            {
                await ShowMoreAsync();
            }
            catch (Exception ex)
            {
                ReportError("加载更多", ex);
            }
        }

        private async Task ShowMoreAsync()
        {
            int already = _renderLimit;
            _renderLimit += PageSize;

            var snap = await QueryAsync();
            var extra = snap.Filtered.Skip(already).Take(PageSize).ToList();

            RenderWithDayHeaders(extra);

            MoreBtn.IsVisible = snap.Filtered.Count > already + extra.Count;
            CountLabel.Text = BuildCountText(snap, snap.Filtered.Take(already + extra.Count).ToList());

            // 追加之后命中总数变了，↑↓ 的 "N" 跟着变
            ApplyHitHighlight();
            if (_searchTerms.Count > 0 || _searchExcludes.Count > 0)
                HitLabel.Text = $"{_hitIndex + 1}/{_renderedCards.Count}";
        }

        /// <summary>
        /// 按天分段渲染。卡片上的时间只留"14:32"，日期交给分节标题 ——
        /// 一行长列表里每张卡都重复写一次"10月19日"，扫起来反而看不出跳过了一天。
        /// </summary>
        private void RenderWithDayHeaders(List<LocalIdea> render)
        {
            foreach (var idea in render)
            {
                // 时间戳是垃圾值就归到「时间未知」那组 —— 别让它把整页渲染带走（见 PlausibleMs）
                long? day = PlausibleMs(idea.CreatedAt)
                    ? Period.DayStartOf(idea.CreatedAt).ToUnixTimeMilliseconds()
                    : null;

                if (day != _lastDayKey)
                {
                    IdeaRows.Children.Add(BuildDayHeader(day));
                    _lastDayKey = day;
                }

                var card = BuildCard(idea);
                _renderedCards.Add(card);
                _cardsById[idea.Id] = card;
                IdeaRows.Children.Add(card);
            }
        }

        private static View BuildDayHeader(long? dayStart)
        {
            string text;

            if (dayStart is null)
            {
                text = "时间未知";
            }
            else
            {
                var d = DateTimeOffset.FromUnixTimeMilliseconds(dayStart.Value).ToOffset(Period.Cst).Date;
                var today = DateTimeOffset.UtcNow.ToOffset(Period.Cst).Date;

                text = d == today ? "今天"
                     : d == today.AddDays(-1) ? "昨天"
                     : d.Year == today.Year ? d.ToString("M月d日")
                     : d.ToString("yyyy年M月d日");
            }

            return new Label
            {
                Text = text,
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#8A8A8E"),
                Margin = new Thickness(2, 10, 0, 0),
            };
        }


        private string BuildCountText(Snapshot snap, List<LocalIdea> render)
        {
            // 搜索时先说"我在哪儿搜、命中了多少"，否则下面那几个数会被当成莫名其妙
            bool searching = _searchTerms.Count > 0 || _searchExcludes.Count > 0;

            if (searching)
            {
                string s = $"全库 {snap.All.Count} 条 · 搜索「{_search.Trim()}」· 命中 {snap.HitsBeforeChips} 条";
                if (snap.Filtered.Count != snap.HitsBeforeChips) s += $" · 叠加筛选后 {snap.Filtered.Count} 条";
                if (render.Count < snap.Filtered.Count) s += $" · 显示 {render.Count} 条";
                return s;
            }

            int unclassified = snap.Scope.Count(x => x.Kind == IdeaKinds.Unclassified);
            int converted = snap.Scope.Count(x => !string.IsNullOrEmpty(x.GoalId));
            int done = snap.Scope.Count(x => x.Done);
            int beliefs = snap.Scope.Count(x => x.IsBelief);
            int voided = snap.Scope.Count(x => x.IsVoided);

            // 头一段永远先说"这一页是什么口径"：范围一换，条数变化才有解释，
            // 否则用户看到 12 条 → 3 条，会以为数据丢了。
            string head = snap.Filtered.Count == snap.Scope.Count
                ? $"{_range.Label} · {snap.Filtered.Count} 条"
                : $"{_range.Label} · 当前筛选 {snap.Filtered.Count} / {snap.Scope.Count} 条";

            if (snap.Scope.Count != snap.All.Count) head += $" · 库里共 {snap.All.Count} 条";
            if (unclassified > 0) head += $" · 未分类 {unclassified} 条";
            if (converted > 0) head += $" · 已转成目标 {converted} 条";
            if (done > 0) head += $" · 已落实 {done} 条";
            if (beliefs > 0) head += $" · 信念 {beliefs} 条";
            if (voided > 0) head += $" · 已作废 {voided} 条";
            if (render.Count < snap.Filtered.Count) head += $" · 显示 {render.Count} 条";

            return head;
        }

        private Border BuildCard(LocalIdea idea)
        {
            var info = new VerticalStackLayout { Spacing = 4 };

            // 点一下就地展开（短）或弹阅读卡（长）。想法没有详情页，所以这里是唯一读全文的地方。
            info.Children.Add(BuildBody(idea));

            // 卡片上只写几点几分：日期由上面的分节标题给，不重复
            string meta = $"{IdeaKinds.LabelOf(idea.Kind)} · {FormatClock(idea.CreatedAt)}";
            if (!string.IsNullOrEmpty(idea.GoalId)) meta += " · 已转成目标";

            // 已落实单独占一行：混进上面那行灰字里，一眼扫过去根本看不见，
            // 而"这条我到底做没做成"恰恰是回头翻想法库时唯一想确认的事。
            // R29：只给「计划行动」显示 —— 事实/评价/脑补没有"落实"可言；
            // 历史上非计划标过的数据不动（筛选还能翻出来），只是不再显示。
            if (idea.Done && idea.Kind == IdeaKinds.Plan)
            {
                info.Children.Add(new Label
                {
                    Text = "✓ 已落实" + (idea.DoneAt > 0 ? " · " + FormatDay(idea.DoneAt) : string.Empty),
                    FontSize = 11,
                    TextColor = DoneColor,
                    FontAttributes = FontAttributes.Bold,
                });
            }

            // 信念单独占一行：它和「已落实」一样，是回头翻时才想确认的状态
            if (idea.IsBelief)
            {
                info.Children.Add(new Label
                {
                    Text = idea.PracticeCount > 0
                        ? $"◆ 信念 · 拼对 {idea.PracticeCount} 次" + (idea.LastPracticedAt > 0 ? " · 上次 " + FormatDay(idea.LastPracticedAt) : string.Empty)
                        : "◆ 信念 · 还没拼过",
                    FontSize = 11,
                    TextColor = BeliefColor,
                    FontAttributes = FontAttributes.Bold,
                });
            }

            // 作废单独占一行：红色，学缺陷单那行「作废」——扫过去先看到它，正文就不用读了
            if (idea.IsVoided)
            {
                info.Children.Add(new Label
                {
                    Text = "✕ 已作废" + (idea.VoidedAt > 0 ? " · " + FormatDay(idea.VoidedAt) : string.Empty),
                    FontSize = 11,
                    TextColor = VoidedColor,
                    FontAttributes = FontAttributes.Bold,
                });
            }

            info.Children.Add(new Label
            {
                Text = meta,
                FontSize = 11,
                TextColor = IdeaKinds.ColorOf(idea.Kind),
            });

            // R9：关系行。有边才出现 —— 没有关联的卡不带这块，扫起来跟以前一样。
            BuildLinkRow(idea, info);

            // R29：卡片上不再摆一排按钮（照目标小项的模子）—— 所有动作收进「⋯」
            // 底部面板。拼一遍/转成目标/成果/恢复都是低频动作，摆在外面只会
            // 让每张卡都顶着几个点不到的按钮，扫起来全是噪音。
            var actions = new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Start };

            var more = new Button
            {
                Text = "⋯",
                FontSize = 14,
                WidthRequest = 32,
                HeightRequest = 26,
                Padding = 0,
                CornerRadius = 8,
                BackgroundColor = Colors.Transparent,
                TextColor = Color.FromArgb("#8A8A8E"),
                CommandParameter = idea.Id,
            };
            more.Clicked += OnMoreClicked;
            actions.Children.Add(more);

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

            var card = new Border
            {
                Stroke = Color.FromArgb("#E3E0D8"),
                StrokeThickness = 1,
                Padding = new Thickness(14, 10),
                Content = grid,
            };

            // 长按卡片 → 轻动作菜单（复制等）。挂在整卡根上，正文/状态行任何地方按住都行。
            // PointerGestureRecognizer 是鼠标/触控/笔统一事件，桌面按住不松、手机长按都触发。
            // id 走闭包不走 CommandParameter —— Border 没有 CommandParameter 属性（CS0117），
            // 而且手势事件的 sender 归属（识别器还是 View）版本间有差异，闭包是唯一不赌版本的写法。
            string ideaId = idea.Id;
            var longPress = new PointerGestureRecognizer();
            longPress.PointerPressed += (_, _) => OnCardPointerPressed(ideaId);
            longPress.PointerReleased += OnCardPointerReleased;
            longPress.PointerExited += OnCardPointerReleased;   // 按着拖出卡片 = 这轮作废
            card.GestureRecognizers.Add(longPress);

            return card;
        }

        /// <summary>
        /// 正文：有搜索词时把命中的片段高亮。
        ///
        /// 注意 TextPeek 的默认取文是 <c>() => label.Text</c>，而用了 FormattedText 之后
        /// label.Text 是空的 —— 必须显式把原文传进去，否则"点一下看全文"会点了没反应。
        /// </summary>
        private Label BuildBody(LocalIdea idea)
        {
            string text = idea.Text ?? string.Empty;

            // 作废的行：灰字 + 删除线，不再做命中高亮 ——
            // 废案不值得扫读，高亮的琥珀底反而会把它衬得太显眼。
            if (idea.IsVoided)
            {
                var dead = PlainBody(text);
                dead.TextColor = Color.FromArgb("#9A9A96");
                dead.TextDecorations = TextDecorations.Strikethrough;//中位线
                return TextPeek.Attach(dead, () => idea.Text);
            }

            var ranges = MatchRanges(text);

            // 没命中：纯文本 + 原生截断（这条路一直是好的）
            if (ranges.Count == 0)
                return TextPeek.Attach(PlainBody(text), () => idea.Text);

            // ============================================================
            // 有命中：只画命中附近的一小段，而且这条 Label 不给 MaxLines / LineBreakMode
            //
            // 之前是整段正文套 FormattedText，同时开 MaxLines=4 + TailTruncation。
            // Android 上这三样凑在一起，原生测量阶段会抛
            //   Java.Lang.IndexOutOfBoundsException: measureLimit (25) is out of ...
            // （xamarin/Xamarin.Forms#15000，MAUI 到现在没修）。
            // 这个异常是从 Java 的 onMeasure/onLayout 里抛回来的，托管层的 try/catch 收不到，
            // 默认处理是终止进程 —— 症状正好是"搜索一出结果 App 就没了，连崩溃框都弹不出来"。
            //
            // 所以命中态改成：自己裁一段 ≤90 字的片段（命中靠前、头尾补「…」），
            // Label 不设 MaxLines 让它自由换行 —— 高度天然就是 3~5 行，和原来观感一致，
            // 但不再走原生的省略号截断逻辑，也就不会踩那个越界。
            // 全文点一下卡片（TextPeek）照样能看。
            // ============================================================
            var (snippet, skip) = BuildSnippet(text, ranges);

            var label = new Label
            {
                FontSize = 14,
                LineBreakMode = LineBreakMode.WordWrap,
            };

            var formatted = new FormattedString();
            int pos = 0;

            foreach (var (start, length) in ranges)
            {
                // 片段坐标 = 原文坐标 - 片段起点（被切掉的部分直接跳过）
                int s = start - skip;
                int e = s + length;

                if (e <= 0) continue;                  // 整段落在窗口左边（已补的「…」里）
                if (s >= snippet.Length) break;        // 后面都在窗口右边了

                s = Math.Max(0, s);
                e = Math.Min(snippet.Length, e);
                if (s < pos) s = pos;                  // 防御：区间只在前面重叠过一点
                if (e <= s) continue;

                if (s > pos)
                    formatted.Spans.Add(new Span { Text = snippet.Substring(pos, s - pos) });

                // 高亮 Span 必须显式给颜色：深色主题下不写 TextColor 会变成浅字压浅底
                formatted.Spans.Add(new Span
                {
                    Text = snippet.Substring(s, e - s),
                    TextColor = Color.FromArgb("#412402"),
                    BackgroundColor = Color.FromArgb("#FAC775"),
                });

                pos = e;
            }

            if (pos < snippet.Length)
                formatted.Spans.Add(new Span { Text = snippet.Substring(pos) });

            label.FormattedText = formatted;
            return TextPeek.Attach(label, () => idea.Text);
        }

        /// <summary>
        /// 正文的"素版"：不带任何 Span，交给原生截断。
        /// MaxLines=4 + TailTruncation 在纯 Text 下是安全的（出问题的是 FormattedText 那条路）。
        /// </summary>
        private static Label PlainBody(string text) => new()
        {
            Text = text,
            FontSize = 14,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 4,
        };

        /// <summary>
        /// 从正文里切出命中窗口：总长 ≤ 90 字，第一个命中前面留 24 字上下文。
        /// 返回的 Skip 是片段起点在原文里的下标（带前导「…」时再减 1），
        /// 用来把命中区间换算到片段坐标。
        /// </summary>
        private static (string Text, int Skip) BuildSnippet(
            string text, List<(int Start, int Length)> ranges)
        {
            const int Budget = 90;
            const int Head = 24;

            if (text.Length <= Budget) return (text, 0);

            int hit = ranges[0].Start;
            int start = Math.Max(0, hit - Head);
            int end = Math.Min(text.Length, start + Budget);

            // 命中很靠后时，窗口右端会先撞到末尾 → 往前补满预算，别只给半屏字
            if (end - start < Budget) start = Math.Max(0, end - Budget);

            string body = text[start..end];
            if (start > 0) body = "…" + body;
            if (end < text.Length) body += "…";

            return (body, start > 0 ? start - 1 : 0);
        }

        // ============================================================
        // 想法关系（R9）
        // ============================================================

        /// <summary>
        /// 卡片底部的关系行：「↔ N 条关联」，点开就地展开，再点收起。
        /// 折叠用 TapGestureRecognizer 切 IsVisible —— MAUI 没有现成 Expander。
        /// </summary>
        private void BuildLinkRow(LocalIdea idea, VerticalStackLayout info)
        {
            if (!_linksByIdea.TryGetValue(idea.Id, out var links) || links.Count == 0) return;

            var linkList = new VerticalStackLayout { Spacing = 4, IsVisible = false };

            foreach (var link in links.OrderByDescending(l => l.CreatedAt))
            {
                bool outgoing = link.FromId == idea.Id;
                string otherId = outgoing ? link.ToId : link.FromId;

                string tag = link.Kind == 1 ? "⚡ 矛盾"
                           : outgoing ? "→ 衍生"
                           : "← 来自";

                // 目标查不到（被删/在另一台设备还没同步过来）就明说，不显示裸 id
                string text = _textById.TryGetValue(otherId, out var t) ? t : "（已不在库）";

                var title = new Label
                {
                    // 单一颜色的文字不用 FormattedText 硬套 Span：
                    // 和 MaxLines / TailTruncation 同时用会踩前面说的原生测量越界
                    // （这段文字来自别的想法，可能带换行）。Text + TextColor 效果一样，风险为零。
                    Text = $"{tag} · {text}",
                    TextColor = Color.FromArgb("#185FA5"),
                    FontSize = 11,
                    LineBreakMode = LineBreakMode.TailTruncation,
                    MaxLines = 1,
                    // 跳转参数：不是 CommandParameter（那是识别器的），从 TappedEventArgs.Parameter 取
                    GestureRecognizers =
                    {
                        new TapGestureRecognizer { CommandParameter = otherId },
                    },
                };

                ((TapGestureRecognizer)title.GestureRecognizers[0]).Tapped += OnLinkJumpClicked;

                var unlink = new Button
                {
                    Text = "✕",
                    FontSize = 11,
                    WidthRequest = 26,
                    HeightRequest = 24,
                    Padding = 0,
                    CornerRadius = 6,
                    BackgroundColor = Colors.Transparent,
                    TextColor = Color.FromArgb("#8A8A8E"),
                    CommandParameter = link.Id,
                };
                unlink.Clicked += OnUnlinkClicked;

                var row = new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Auto),
                    },
                    ColumnSpacing = 6,
                };
                row.Add(title, 0);
                row.Add(unlink, 1);

                linkList.Children.Add(row);
            }

            var header = new Label
            {
                Text = $"↔ {links.Count} 条关联 ▸",
                TextColor = Color.FromArgb("#185FA5"),
                FontSize = 11,
                GestureRecognizers =
                {
                    // 展开行记录在 tag 里，点一下切换 IsVisible（▸/▾ 只换符号，不换结构）
                    new TapGestureRecognizer(),
                },
            };
            ((TapGestureRecognizer)header.GestureRecognizers[0]).Tapped += (s, e) =>
            {
                linkList.IsVisible = !linkList.IsVisible;
                header.Text = linkList.IsVisible
                    ? $"↔ {links.Count} 条关联 ▾"
                    : $"↔ {links.Count} 条关联 ▸";
            };

            info.Children.Add(header);
            info.Children.Add(linkList);
        }

        /// <summary>点关联行跳到对面那张卡。不在当前列表里就明说为什么。</summary>
        private async void OnLinkJumpClicked(object? sender, EventArgs e)
        {
            if (e is not TappedEventArgs t || t.Parameter is not string id) return;

            if (_cardsById.TryGetValue(id, out var card))
            {
                await PageScroll.ScrollToAsync(card, ScrollToPosition.Center, true);
            }
            else
            {
                StatusLabel.Text = "那条不在当前列表里 —— 换个范围或清掉搜索框就能看到。";
            }
        }

        /// <summary>关联行上的「✕」：软删这条边（服务端留墓碑，历史对得上）。</summary>
        private async void OnUnlinkClicked(object? sender, EventArgs e)
        {
            if (sender is not Button b || b.CommandParameter is not string linkId) return;

            var link = await _ideaLinks.FindAsync(linkId);
            if (link is null || link.Deleted) return;

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            link.Deleted = true;
            link.UpdatedAt = now;
            link.Synced = false;
            await _ideaLinks.UpdateAsync(link);

            await LoadAsync();
            StatusLabel.Text = "已取消这条关联。";
            _ = _linkSync.SyncAsync();
        }

        /// <summary>
        /// 「⋯」→「关联到…」：先选关系类型，再推选择器挑对面那条。
        /// 边上服务端（R9），换机不丢；重复边（同向同类型）不重建，直接提示。
        /// </summary>
        private async Task LinkToAsync(LocalIdea idea)
        {
            string pick = await DisplayActionSheet("什么关系？", "取消", null,
                "衍生 · 由它想到", "矛盾 · 跟它打架");

            int kind = pick switch
            {
                "衍生 · 由它想到" => 0,
                "矛盾 · 跟它打架" => 1,
                _ => -1,
            };

            if (kind < 0) return;

            var picker = new IdeaLinkPickerPage(_ideas, excludeId: idea.Id, kind: kind);
            string? targetId = await picker.PickAsync(Navigation);
            if (string.IsNullOrEmpty(targetId)) return;

            var links = await _ideaLinks.GetByRangeAsync(0, long.MaxValue);

            bool dup = links.Any(l => !l.Deleted && l.Kind == kind
                && ((l.FromId == idea.Id && l.ToId == targetId)
                    || (kind == 1 && l.FromId == targetId && l.ToId == idea.Id)));

            if (dup)
            {
                StatusLabel.Text = "这条关联已经在了。";
                return;
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var link = new LocalIdeaLink
            {
                Id = Guid.NewGuid().ToString("N"),
                FromId = idea.Id,
                ToId = targetId,
                Kind = kind,
                CreatedAt = now,
                UpdatedAt = now,
                Deleted = false,
                Synced = false,
                SyncedAt = 0,
            };

            await _ideaLinks.InsertAsync(link);

            await LoadAsync();
            StatusLabel.Text = kind == 0
                ? "已标成「衍生」。两张卡上都能看到这条线。"
                : "已标成「矛盾」。它俩摆在一起，半年后回看自己就能裁决。";

            _ = _linkSync.SyncAsync();
        }

        // ============================================================
        // 落实成果（R9）
        // ============================================================

        /// <summary>
        /// 「📄 成果」：跳到成果所在的笔记/文件。obsidian:// URI 在装了 Obsidian 的设备上
        /// 直达那篇笔记；打不开（没装 app / 路径失效）就把链接复制到剪贴板，不报错吓人。
        /// R29 起从动作面板进（原卡片按钮已收掉）。
        /// </summary>
        private async Task OpenArtifactAsync(LocalIdea idea)
        {
            if (!ArtifactHelper.HasAny(idea)) return;

            if (idea.ArtifactKind == ArtifactHelper.Image)
            {
                var img = await _artifactImages.GetAsync(idea.Id);
                if (img is null || img.Jpeg.Length == 0)
                {
                    StatusLabel.Text = "图片还没同步到这台设备。";
                    return;
                }
                await Controls.ArtifactViewPage.ShowAsync(img.Jpeg, ArtifactHelper.DisplayText(idea));
                return;
            }

            string uri = ArtifactHelper.DisplayText(idea);
            bool opened = false;
            try { opened = await Launcher.TryOpenAsync(uri); }
            catch { /* URI 格式坏：按没打开处理，走复制兜底 */ }

            if (!opened)
            {
                await Clipboard.SetTextAsync(uri);
                StatusLabel.Text = "没能直接打开，链接已复制 —— 粘到浏览器或 Obsidian 里。";
            }
        }

        // ============================================================
        // 长按卡片 → 轻动作菜单（右键菜单的触屏等价物）
        // ============================================================

        /// <summary>长按代数：每次按下 +1，弹菜单前再 +1（消费掉），松手再 +1。只比较不释放，没有 CTS 那种竞态。</summary>
        private int _pressGen;

        /// <summary>
        /// 按下：记下是哪张卡，起一个 600ms 的延迟。醒来时代数对得上（没松手、没拖出）才弹菜单。
        /// 用代数计数器而不是 CTS —— Cancel+Dispose 一个还挂着 await 的 CTS 会炸出
        /// ObjectDisposedException（想法库搜索崩溃那次的老坑），这里结构上就不存在竞态。
        /// </summary>
        private void OnCardPointerPressed(string id)
        {
            int gen = ++_pressGen;

            _ = Task.Run(async () =>
            {
                await Task.Delay(600);
                if (gen != _pressGen) return;   // 中途松手/拖出/换了下一轮按压

                // 弹菜单前先消费掉这轮代数：菜单开着的时候人才松手，晚到的 released 不该再算一轮
                _pressGen++;
                await MainThread.InvokeOnMainThreadAsync(() => ShowCardContextMenuAsync(id));
            });
        }

        /// <summary>松手 / 按着拖出卡片：这轮长按作废（短按走原有的点击逻辑，不受影响）。</summary>
        private void OnCardPointerReleased(object? sender, PointerEventArgs e) => _pressGen++;

        /// <summary>长按弹出的菜单。给读的动作，不给写的动作 —— 写的动作都在按钮和「⋯」里。</summary>
        private async Task ShowCardContextMenuAsync(string id)
        {
            var idea = await _ideas.FindAsync(id);
            if (idea is null) return;

            string pick = await DisplayActionSheet(
                Shorten(idea.Text, 24), "取消", null, "复制全文");

            if (pick == "复制全文")
            {
                await Clipboard.SetTextAsync(idea.Text ?? string.Empty);
                StatusLabel.Text = "全文已复制到剪贴板。";
            }
        }

        /// <summary>
        /// 「⋯」→「成果链接…」：贴一个 obsidian:// 链接或文件路径；清空输入 = 移除。
        /// Obsidian 里拿链接：笔记右上角 ⋯ →「复制 Obsidian URL」。
        /// </summary>
        private async Task EditArtifactAsync(LocalIdea idea)
        {
            // 成果是"落实"的附属信息：没落实就不会出现入口，这里再挡一道防其它路径绕过
            if (!idea.Done)
            {
                StatusLabel.Text = "先标「已落实」再留成果。";
                return;
            }

            var draft = await Controls.ArtifactPage.ShowAsync(idea, _artifactImages);
            if (draft is null) return;   // 取消不动

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            idea.ArtifactKind = draft.Kind;
            idea.ArtifactText = draft.Text;
            // 文字类双写老字段，兼容旧版本客户端 / 管理端；图片语音类不写假链接
            idea.ArtifactUri = draft.Kind == ArtifactHelper.Text ? draft.Text : string.Empty;
            idea.UpdatedAt = now;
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
            StatusLabel.Text = draft.Cleared
                ? "已移除成果。"
                : "成果已保存，联网后随想法一起同步。";

            _ = _ideaSync.SyncAsync();
        }

        /// <summary>一条想法是否满足全部包含词、且不含任何排除词。</summary>
        private bool Matches(LocalIdea idea)
        {
            string text = idea.Text ?? string.Empty;

            foreach (var t in _searchExcludes)
                if (text.Contains(t, StringComparison.OrdinalIgnoreCase)) return false;

            foreach (var t in _searchTerms)
                if (!text.Contains(t, StringComparison.OrdinalIgnoreCase)) return false;

            return true;
        }

        /// <summary>找出所有命中片段（只算"必须包含"的词），合并重叠，按位置排序。</summary>
        private List<(int Start, int Length)> MatchRanges(string text)
        {
            var found = new List<(int Start, int Length)>();

            if (_searchTerms.Count == 0 || text.Length == 0) return found;

            foreach (var term in _searchTerms)
            {
                if (term.Length == 0) continue;

                int from = 0;

                while (from <= text.Length - term.Length)
                {
                    int at = text.IndexOf(term, from, StringComparison.OrdinalIgnoreCase);
                    if (at < 0) break;

                    found.Add((at, term.Length));
                    from = at + term.Length;
                }
            }

            if (found.Count == 0) return found;

            found.Sort((a, b) => a.Start.CompareTo(b.Start));

            var merged = new List<(int Start, int Length)>();

            foreach (var r in found)
            {
                if (merged.Count == 0)
                {
                    merged.Add(r);
                    continue;
                }

                var last = merged[^1];
                int lastEnd = last.Start + last.Length;

                if (r.Start <= lastEnd)
                {
                    int end = Math.Max(lastEnd, r.Start + r.Length);
                    merged[^1] = (last.Start, end - last.Start);
                }
                else
                {
                    merged.Add(r);
                }
            }

            return merged;
        }

        /// <summary>把当前停的那张卡描粗一点。搜索时才有意义。</summary>
        private void ApplyHitHighlight()
        {
            bool searching = _searchTerms.Count > 0 || _searchExcludes.Count > 0;

            for (int i = 0; i < _renderedCards.Count; i++)
            {
                if (_renderedCards[i] is not Border card) continue;

                bool current = searching && i == _hitIndex;

                card.Stroke = Color.FromArgb(current ? "#185FA5" : "#E3E0D8");
                card.StrokeThickness = current ? 2 : 1;
            }
        }

        private async Task MoveHitAsync(int delta)
        {
            if (_renderedCards.Count == 0) return;

            int count = _renderedCards.Count;
            _hitIndex = (_hitIndex + delta + count) % count;

            ApplyHitHighlight();
            HitLabel.Text = $"{_hitIndex + 1}/{count}";

            await PageScroll.ScrollToAsync(_renderedCards[_hitIndex], ScrollToPosition.Center, true);
        }

        /// <summary>
        /// 毫秒时间戳是不是一个真的日期。
        ///
        /// 为什么要有这一句：`DateTimeOffset.FromUnixTimeMilliseconds` 超出 0001~9999 年就抛
        /// ArgumentOutOfRangeException。库里的 CreatedAt 绝大多数时候都是好的，但**同步回来的
        /// 一行**可能是 0、可能被截断成垃圾值 —— 而这种行平时看不见（默认只显示最近 100 条），
        /// 只有"搜全库"的时候才会被读出来渲染 —— 症状就是"一搜索就闪退"。
        /// 宁可把它排到「时间未知」那组，也不要让一行脏时间把整个 App 带走。
        /// </summary>
        private static bool PlausibleMs(long ms) => ms > 0 && ms <= 253402300799999;   // 9999-12-31 23:59:59.999

        /// <summary>「10月21日」这种短日期，给"落实时间"用 —— 它只需要到天。</summary>
        private static string FormatDay(long ms)
        {
            if (!PlausibleMs(ms)) return string.Empty;
            return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToOffset(Period.Cst).ToString("M月d日");
        }

        /// <summary>「14:32」。日期在分节标题上，这里只给时刻；没有时间戳就留空。</summary>
        private static string FormatClock(long ms)
        {
            if (!PlausibleMs(ms)) return "时间未知";
            return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToOffset(Period.Cst).ToString("HH:mm");
        }

        // ============================================================
        // 信念（R8 起；标记上服务端，见 RecordExtentions ↔ Idea 映射）
        // ============================================================

        /// <summary>
        /// 「⋯」菜单 →「升为信念」：只标记，不进场。
        ///
        /// 菜单动作的语义是"把这句挑出来"，跟「标记已落实」一样是轻动作；
        /// 想玩拼词时点卡片上的「拼一遍」即可，不在菜单里偷偷带一个人跳页。
        /// 次数只在拼对时才加，所以标记本身不会虚高。
        /// </summary>
        private async Task MakeBeliefAsync(LocalIdea idea)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            idea.IsBelief = true;
            idea.UpdatedAt = now;
            idea.Synced = false;
            await _ideas.UpdateAsync(idea);
            await LoadAsync();

            StatusLabel.Text = "已标成信念。卡片上的「拼一遍」随时进场。";
            _ = _ideaSync.SyncAsync();          // is_belief 上服务端，换机不丢
        }

        /// <summary>「拼一遍」：进拼词游戏。R29 起从动作面板进（原卡片按钮已收掉）。</summary>
        private async Task PlayBeliefAsync(LocalIdea idea)
        {
            await Shell.Current.GoToAsync(
                $"{RecordCatalog.BeliefGameRoute}?id={Uri.EscapeDataString(idea.Id)}");
        }

        // ============================================================
        // 搜索（R8.1）
        // ============================================================

        /// <summary>
        /// 输入即筛，150ms 防抖 —— 每敲一个字就重建 100 张卡会明显卡手。
        /// 防抖用代数取消上一次：后一次输入把前一次的等待干掉，只有最后一次真正落库。
        ///
        /// 整段包在 try 里：`async void` 抛出的异常没有任何人接，安卓上就是**直接闪退**，
        /// 用户只看到"一搜索就没了"。至少让它变成页脚一行字，能报出来是哪一步。
        /// </summary>
        private async void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
        {
            try
            {
                await SearchDebouncedAsync(e.NewTextValue);
            }
            catch (Exception ex)
            {
                ReportError("搜索", ex);
            }
        }

        private async Task SearchDebouncedAsync(string? newText)
        {
            int gen = ++_searchGen;

            await Task.Delay(150);

            // 150ms 内又敲了一个字：这次输入作废，让最新那次去干活
            if (gen != _searchGen) return;

            // 打完字马上离开页面：控件树已经拆了，别再碰
            if (Window is null) return;

            _search = newText ?? string.Empty;
            (_searchTerms, _searchExcludes) = ParseSearch(_search);

            _renderLimit = PageSize;
            _hitIndex = 0;

            await LoadAsync();
        }

        /// <summary>
        /// async void 的统一兜底：把异常变成页脚一行字，而不是让进程消失。
        /// 安卓上 async void 没人接异常 = 闪退，这里踩过一次（清筛选），别再踩第二次。
        /// </summary>
        private void ReportError(string what, Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[{what}] {ex}");
            StatusLabel.Text = $"{what}出错：{ex.GetType().Name} · {ex.Message}";
        }

        /// <summary>回车 = 看下一个命中，跟 VS 的 F3 一个意思。</summary>
        private async void OnSearchCompleted(object? sender, EventArgs e)
        {
            try { await MoveHitAsync(1); }
            catch (Exception ex) { ReportError("跳转", ex); }
        }

        private async void OnPrevHitClicked(object? sender, EventArgs e)
        {
            try { await MoveHitAsync(-1); }
            catch (Exception ex) { ReportError("跳转", ex); }
        }

        private async void OnNextHitClicked(object? sender, EventArgs e)
        {
            try { await MoveHitAsync(1); }
            catch (Exception ex) { ReportError("跳转", ex); }
        }

        /// <summary>
        /// 解析搜索语法（v1，只有三条）：
        ///   `沟通 开会`   → 必须同时包含两个词
        ///   `沟通 -杠精`  → 含"沟通"，且不含"杠精"
        ///   `"先做重要"`  → 整串短语（中间带空格也不会被切开）
        /// 中文不分词，直接子串匹配就够 —— 想法都是一两句话，词就是字。
        /// </summary>
        private static (List<string> Terms, List<string> Excludes) ParseSearch(string raw)
        {
            var terms = new List<string>();
            var excludes = new List<string>();

            if (string.IsNullOrWhiteSpace(raw)) return (terms, excludes);

            var buffer = new StringBuilder();
            bool quoted = false;

            void Flush()
            {
                if (buffer.Length == 0) return;

                string token = buffer.ToString().Trim();
                buffer.Clear();

                // 光一个减号没有意义，别让它变成一个永远搜不到的词
                if (token.Length == 0 || token == "-") return;

                if (token.Length > 1 && token[0] == '-') excludes.Add(token[1..].Trim());
                else terms.Add(token);
            }

            foreach (char ch in raw)
            {
                if (ch == '"' || ch == '“' || ch == '”')
                {
                    quoted = !quoted;
                    continue;
                }

                if (!quoted && char.IsWhiteSpace(ch))
                {
                    Flush();
                    continue;
                }

                buffer.Append(ch);
            }

            Flush();

            terms.RemoveAll(t => t.Length == 0);
            excludes.RemoveAll(t => t.Length == 0);

            return (terms, excludes);
        }

        // ============================================================
        // 转成目标
        // ============================================================

        /// <summary>「转成目标」（R29 起从动作面板进，不再挂卡片按钮）。</summary>
        private async Task ConvertToGoalAsync(LocalIdea idea)
        {
            // 「预填」而不是「自动生成」：想法是原材料，原文往往带着情绪和背景，
            // 直接当目标名会变成"我好像每次做完计划就松一口气，然后就不做了"这种没法判断做没做完的句子。
            // 先把它放进编辑框，让人自己把它改小成一句能验证的话。
            string? title = await TextEditorPage.ShowAsync("转成目标",
                initial: TextShape.Condense(idea.Text, 30),
                placeholder: "改成一句能判断「做没做完」的话",
                compact: false,
                maxLength: 60);

            if (title is null) return;
            if (title.Length == 0)
            {
                StatusLabel.Text = "目标名不能是空的。";
                return;
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            // 还没有"当前目标"的话，新目标顺手设成当前，省掉一次点击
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

            // 想法上只做标记，不改正文、不改类型：转化不等于想法消失。
            // 原文留着，才能回头看"我当时是怎么想的"。
            idea.GoalId = goal.Id;
            idea.UpdatedAt = now;
            idea.Synced = false;
            await _ideas.UpdateAsync(idea);

            await LoadAsync();
            StatusLabel.Text = $"已建目标「{title}」—— 去目标页给它配时间片，想法才算真的开始。";

            _ = _goalSync.SyncAsync();
            _ = _ideaSync.SyncAsync();
        }

        // ============================================================
        // 更多动作（R29：「⋯」→ 底部动作面板）
        // ============================================================

        /// <summary>
        /// 「⋯」：弹底部动作面板（照目标小项面板 + SettingsSheet 的模子），不弹系统菜单。
        ///
        /// 动作按类型收敛（R29 用户拍板）：
        ///   已落实 / 成果链接 / 查看成果 —— 只属于「计划行动」。事实、评价、脑补
        ///   没有"落实"可言；历史上标过的数据还在库里（筛选能翻出来），只是不再给入口和显示。
        ///   「↑ 信念」—— 计划行动类不出现：要做的事不是拿来信的。
        /// 作废的行只留恢复：废案不该再产生新动作（转目标/关联/成果全收掉）。
        /// </summary>
        private async void OnMoreClicked(object? sender, EventArgs e)
        {
            if (sender is not Button b || b.CommandParameter is not string id) return;

            var idea = await _ideas.FindAsync(id);
            if (idea is null) return;

            bool isPlan = idea.Kind == IdeaKinds.Plan;
            var actions = new List<Controls.IdeaActionSheet.Item>();

            if (idea.IsVoided)
            {
                actions.Add(new Controls.IdeaActionSheet.Item("恢复",
                    IdeaActionKind.Restore,
                    idea,
                    bg: "#F1EFE8", fg: "#5F5E5A"));
            }
            else
            {
                if (idea.IsBelief)
                {
                    actions.Add(new Controls.IdeaActionSheet.Item(
                        idea.PracticeCount > 0 ? $"拼一遍（已拼对 {idea.PracticeCount} 次）" : "拼一遍",
                        IdeaActionKind.Practice,
                        idea,
                        bg: "#FAEEDA", fg: "#854F0B"));
                }

                if (isPlan)
                {
                    // 「转成目标」只属于「计划行动 → 计划」：能干的那些直接做掉就行；
                    // 历史数据证明，从非计划转出去的目标三次全部零投入。
                    if (idea.PlanKind == 1 && string.IsNullOrEmpty(idea.GoalId))
                    {
                        actions.Add(new Controls.IdeaActionSheet.Item("转成目标",
                         IdeaActionKind.ToGoal,
                        idea,
                            bg: "#EEEDFE", fg: "#534AB7"));
                    }

                    actions.Add(new Controls.IdeaActionSheet.Item(
                        idea.Done ? "取消已落实" : "标记已落实",
                        IdeaActionKind.ToggleDone,
                        idea));

                    // 成果只在落实之后才算数：未完成的小项不给留成果入口（跟卡片 MetaText 同口径）
                    if (idea.Done)
                    {
                        actions.Add(new Controls.IdeaActionSheet.Item(
                            ArtifactHelper.HasAny(idea) ? "改成果" : "留成果",
                            IdeaActionKind.EditArtifact,
                            idea));

                        if (ArtifactHelper.HasAny(idea))
                        {
                            actions.Add(new Controls.IdeaActionSheet.Item("📄 查看成果",
                                IdeaActionKind.ViewArtifact,
                                idea,
                                bg: "#E8F1EA", fg: "#2F6B3C"));
                        }
                    }
                }
                else if (!idea.IsBelief)
                {
                    actions.Add(new Controls.IdeaActionSheet.Item("↑ 信念",
                        IdeaActionKind.MakeBelief, 
                        idea,
                        bg: "#FAEEDA", fg: "#854F0B"));
                }

                actions.Add(new Controls.IdeaActionSheet.Item("关联到…",
                    IdeaActionKind.LinkTo,
                    idea
                    
                    ));
                actions.Add(new Controls.IdeaActionSheet.Item("改类型",
                    IdeaActionKind.ChangeKind, idea));
            }

            actions.Add(new Controls.IdeaActionSheet.Item("删除",
                IdeaActionKind.Delete, 
                idea, 
                fg: "#A32D2D"));

            string subtitle = IdeaKinds.LabelOf(idea.Kind);
            if (!string.IsNullOrEmpty(idea.GoalId)) subtitle += " · 已转成目标";
            if (isPlan && idea.Done) subtitle += " · 已落实";
            if (idea.IsBelief) subtitle += " · 信念";
            if (idea.IsVoided) subtitle += " · 已作废";

            await Controls.IdeaActionSheet.ShowAsync(Shorten(idea.Text, 40), subtitle, actions,IdeaCommand);
        }


          public void  OnIdeaAction(IdeaActionSheet.Item item)
           {
            switch (item.Kind)
            {   
                case IdeaActionKind.Restore:
                      ToggleVoidAsync(item.idea);//恢复
                    break;
                case IdeaActionKind.Practice:
                     PlayBeliefAsync(item.idea);//练习信念
                    break;
                case IdeaActionKind.ToGoal:
                     ConvertToGoalAsync(item.idea);//转目标
                    break;
                case IdeaActionKind.ToggleDone:
                     ToggleDoneAsync(item.idea);//已经落实
                    break;
                case IdeaActionKind.EditArtifact:
                     EditArtifactAsync(item.idea);//留成果
                    break;
                case IdeaActionKind.ViewArtifact://
                     OpenArtifactAsync(item.idea);//查看成果
                    break;
                case IdeaActionKind.MakeBelief:
                     MakeBeliefAsync(item.idea);//转信念
                    break;
                case IdeaActionKind.LinkTo:
                     LinkToAsync(item.idea);//关联到
                    break;
                case IdeaActionKind.ChangeKind:
                     ChangeKindAsync(item.idea);//改类型
                    break;
                case IdeaActionKind.Delete:
                     DeleteAsync(item.idea);//删除
                    break;
                default:
                    break;
            }
        }
        // ============================================================
        // 已落实
        // ============================================================

        /// <summary>
        /// 打勾 / 取消「已落实」。
        ///
        /// 只改这一个标记，不动正文、不动类型、不动 GoalId ——
        /// 例外（R29 双向同步）：标落实时已转成目标的，目标侧一并收掉（见下）。
        /// "这条想法我做了"和"这条想法变成了目标"是两件独立的事，谁也不推导谁。
        ///
        /// 时间的口径：本地先记一个 now，服务端 <see cref="IdeaStore"/> 在 done=1 且
        /// done_at=0 时会再补一次，两端算出同一个值（差几十毫秒不影响按天显示）。
        /// </summary>
        private async Task ToggleDoneAsync(LocalIdea idea)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            idea.Done = !idea.Done;
            idea.DoneAt = idea.Done ? now : 0;
            idea.UpdatedAt = now;
            idea.Synced = false;

            await _ideas.UpdateAsync(idea);

            // R29 双向同步：标落实时若已转成目标，目标侧一起收掉 ——
            // 想法显示做完了、目标页那摊小项还全开着，两边对不上最让人怀疑数据丢了。
            // 取消落实不反向动目标：已完成的历史记录不该被一次误点抹掉。
            if (idea.Done && !string.IsNullOrEmpty(idea.GoalId))
            {
                try
                {
                    await CompleteGoalSideAsync(idea.GoalId, now);
                }
                catch
                {
                    // 目标侧是旁路：写不进去不能让"标落实"失败，下次在目标页手动收即可
                }
            }

            await LoadAsync();

            StatusLabel.Text = idea.Done
                ? (string.IsNullOrEmpty(idea.GoalId)
                    ? "标成已落实了。回头翻库的时候一眼就能看见。"
                    : "标成已落实了。目标页那边也一并标成完成。")
                : "已取消落实标记。";

            _ = _ideaSync.SyncAsync();
        }

        /// <summary>
        /// R29 双向同步：想法标落实 → 目标置完成 + 还开着的待办/进行中小项一并标完成。
        /// 已放弃(3)/已阻塞(4)的小项不动 —— 它们有各自的结局和原因，替人翻案就是越权。
        /// </summary>
        private async Task CompleteGoalSideAsync(string goalId, long now)
        {
            var goal = await _goals.FindAsync(goalId);
            if (goal is null || goal.Deleted || goal.Status == 2) return;

            goal.Status = 2;          // 与目标页「完成目标」同一个值
            goal.IsCurrent = false;
            goal.UpdatedAt = now;
            goal.Synced = false;
            await _goals.UpdateAsync(goal);
            _ = _goalSync.SyncAsync();

            var steps = await _goalSteps.GetByRangeAsync(0, long.MaxValue);
            foreach (var s in steps.Where(s => s.GoalId == goalId && (s.Status == 0 || s.Status == 1)))
            {
                s.Status = 2;
                s.CompletedAt = now;
                s.UpdatedAt = now;
                s.Synced = false;
                await _goalSteps.UpdateAsync(s);
            }
            _ = _goalStepSync.SyncAsync();
        }

        // ============================================================
        // 作废（R8.2）
        // ============================================================

        /// <summary>
        /// 作废 / 恢复。只改这一个标记，不动正文、不动 Done、不动 GoalId ——
        /// 作废是"这条想法我不打算认了"，不是"这条想法不存在"。
        ///
        /// 状态上服务端（R8.2 起）：置 Synced=false 让下次同步把 is_voided 带上去，
        /// 换机恢复不再丢这个标记。
        /// </summary>
        private async Task ToggleVoidAsync(LocalIdea idea)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            idea.IsVoided = !idea.IsVoided;
            idea.VoidedAt = idea.IsVoided ? now : 0;
            idea.UpdatedAt = now;
            idea.Synced = false;

            await _ideas.UpdateAsync(idea);
            await LoadAsync();

            StatusLabel.Text = idea.IsVoided
                ? "已作废。它还在库里（灰字删除线），随时能从「✕ 作废」里翻出来恢复。"
                : "已恢复成正常想法。";

            _ = _ideaSync.SyncAsync();
        }

        // R29：「恢复」按钮随卡片按钮堆一起收进动作面板（ToggleVoidAsync 直接回调）。

        private async Task ChangeKindAsync(LocalIdea idea)
        {
            var options = IdeaKinds.All.Select(k => k.Label).ToArray();
            string pick = await DisplayActionSheet("改类型", "取消", null, options);
            if (string.IsNullOrEmpty(pick) || pick == "取消") return;

            var match = IdeaKinds.All.FirstOrDefault(k => k.Label == pick);
            if (match.Label is null) return;

            bool wasPlan = idea.Kind == IdeaKinds.Plan;

            idea.Kind = match.Kind;

            // 从别的类型改成「计划行动」的，一律先落「计划 · 还没形状」，不直接进四象限。
            //
            // 四象限的默认落点是 Ⅱ（重要不紧急），而能站上那个位置的前提是它已经写成
            // 「把 X 改成 Y」了。改类型这一步没有那句话 —— 一条半成品直接落到地图正中间，
            // 会把真能干的往下挤，也会让人以为"改个类型 = 我准备做了"。
            // 想动手时在「计划」带里点一下「能动手」，那才算真的承认它能干。
            //
            // 录入页选「计划行动」默认「能干的」不冲突：那时候你正在写它，写的就是你要干的事。
            if (match.Kind == IdeaKinds.Plan && !wasPlan) idea.PlanKind = 1;

            idea.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            idea.Synced = false;

            await _ideas.UpdateAsync(idea);
            await LoadAsync();

            StatusLabel.Text = match.Kind == IdeaKinds.Plan && !wasPlan
                ? "已改成「计划行动」，先放在「计划 · 还没形状」里。能动手了去四象限点「能动手」。"
                : $"已改成「{match.Label}」。";

            _ = _ideaSync.SyncAsync();
        }

        private async Task DeleteAsync(LocalIdea idea)
        {
            bool ok = await DisplayAlert("删掉这条想法？",
                Shorten(idea.Text, 80) + "\n\n删除是软删：服务端还留着墓碑，历史不会突然对不上。",
                "删掉", "取消");
            if (!ok) return;

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            if (idea.Synced)
            {
                // 已经上传过 → 走墓碑，让服务端也删
                idea.Deleted = true;
                idea.UpdatedAt = now;
                idea.Synced = false;
                await _ideas.UpdateAsync(idea);
            }
            else
            {
                // 从没上传过 → 物理删，不必在服务端留一条没人知道的墓碑
                await _ideas.DeleteAsync(idea.Id);
            }

            await LoadAsync();
            StatusLabel.Text = "已删掉。";
            _ = _ideaSync.SyncAsync();
        }

        private static string Shorten(string? text, int max)
        {
            string s = (text ?? string.Empty).Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        // ============================================================
        // 顶部小字
        // ============================================================

        private async Task RefreshStatusAsync()
        {
            try
            {
                int pending = await _ideas.CountUnsyncedAsync();
                if (pending > 0)
                {
                    StatusLabel.Text = $"{pending} 条还没同步，联网后会自动补传。";
                }
            }
            catch
            {
                // 读不到就当作"没有额外信息"
            }
        }
    }
}
