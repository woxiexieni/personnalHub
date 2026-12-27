using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 时间线确认页（R13 初版，R17 拖拽合并，R35 卡片重做：信息区 + 记入/忽略 + 标签/时长/目标/备注）。
    ///
    /// 设计立场（拍板时定的）：**确认节奏宁缺毋滥** —— 不实时打扰，
    /// 用户想看的时候进来，把今天的时间线一条条过一遍：
    ///   「记入」= 按当前标签写正式时间块（StartedAt/EndedAt 是真值）；
    ///   「忽略」= 不想要这段。
    /// R31 起改成**必须手动确认**：关页不再自动入库，没处理的段原样留着，
    /// 下次进来还在。想批量入库就显式点「剩下的按候选全部入库」按钮。
    ///
    /// R35 改造（用户 2026-12-17 拍板，照手绘稿）：
    ///   1. **拖拽合并**：A 拖到 B 上 = A 并入 B，B 的标签说了算。被拖走的卡从列表消失，
    ///      目标卡信息实时更新（时间跨度取并集、时长按各段相加、列出并进来的片段）。
    ///   2. **合并卡**：不再整卡可拖（集合内不能再合并）；卡片里列出成员片段，
    ///      按住片段左右滑出范围 = 从集合里移出（重新变回独立卡）。
    ///   3. **卡片布局**：左「时间片信息」+ 右竖排「记入 / 忽略」；底部四个按钮
    ///      标签 / 时长 / 目标 / 备注（互斥，同时只展开一个面板，改完自动收起）。
    ///      时长用滑块（分钟）直接改，拖动停下来即生效。
    ///   4. **点信息区看详情**：浮层列出完整信息 + 合并进来的各片段。
    ///
    /// 合并状态仍是**纯前端**（_absorbed 字典），确认/忽略那一刻才结清；
    /// 标签/时长/目标/备注的改动直接落 pending_segments（标签/时长/备注落库，目标选择沿用前端态）。
    /// </summary>
    public partial class TimelineConfirmPage : ContentPage
    {
        private readonly LocalRecordStore<LocalPendingSegment> _pending;
        private readonly LocalRecordStore<LocalBlock> _blocks;
        private readonly LocalRecordStore<LocalGoal> _goals;
        private readonly LocalRecordStore<LocalGoalStep> _goalSteps;
        private readonly PieceSettings _settings;

        // ---- 合并状态（纯前端）：目标卡 Id → 被它吸掉的段 ----
        private readonly Dictionary<string, List<LocalPendingSegment>> _absorbed = new();

        // ---- 归目标的手动选择：段 Id → (GoalId, StepId) ----
        // 键不存在 = 走自动映射；("", "") = 明确不归；(goalId, stepId) = 手动指定。
        private readonly Dictionary<string, (string GoalId, string StepId)> _goalPicks = new();

        // ---- 当页缓存的目标/小项（LoadAsync 一次，卡片共享） ----
        private List<LocalGoal> _activeGoals = new();
        private Dictionary<string, List<LocalGoalStep>> _stepsByGoal = new();

        /// <summary>本次 LoadAsync 读到的待确认段（时长上限要拿"下一段从几点开始"来卡）。</summary>
        private List<LocalPendingSegment> _pendingCache = new();

        public TimelineConfirmPage(
            LocalRecordStore<LocalPendingSegment> pending,
            LocalRecordStore<LocalBlock> blocks,
            LocalRecordStore<LocalGoal> goals,
            LocalRecordStore<LocalGoalStep> goalSteps,
            PieceSettings settings)
        {
            InitializeComponent();
            _pending = pending;
            _blocks = blocks;
            _goals = goals;
            _goalSteps = goalSteps;
            _settings = settings;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await LoadAsync();
        }

        protected override bool OnBackButtonPressed()
        {
            // 详情浮层开着时，返回键先关浮层，不退出页面
            if (DetailOverlay.IsVisible)
            {
                DetailOverlay.IsVisible = false;
                return true;
            }
            return base.OnBackButtonPressed();
        }

        // R31：关页不再自动入库。没处理的段保持 Status=0 留在库里，
        // 下次进来照常显示 —— 入库只由用户显式点「记入」或「全部入库」触发。

        // ============================================================
        // 加载
        // ============================================================

        private async Task LoadAsync()
        {
            // 显示范围：待确认（0）+ 今天处理过的灰卡（1 已确认 / 3 自动入库）。
            // 忽略（2）和隔天处理的不再显示 —— 纯显示层过滤，块库数据不动。
            long todayStart = new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();

            var segs = (await _pending.GetAllAsync())
                .Where(s => s.Status == 0
                            || ((s.Status == 1 || s.Status == 3) && s.ConfirmedAt >= todayStart))
                .OrderBy(s => s.StartedAt)
                .ToList();
            _pendingCache = segs.Where(s => s.Status == 0).ToList();

            // 合并状态跟着库刷新：成员换回新读出来的对象；对象没了/已被处理就顺手清掉
            var pendingIds = segs.Where(s => s.Status == 0).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var key in _absorbed.Keys.ToList())
            {
                if (!pendingIds.Contains(key))
                {
                    _absorbed.Remove(key);
                    continue;
                }
                var memberIds = _absorbed[key].Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
                var fresh = segs
                    .Where(s => s.Status == 0 && s.Id != key && memberIds.Contains(s.Id))
                    .OrderBy(s => s.StartedAt)
                    .ToList();
                if (fresh.Count == 0) _absorbed.Remove(key);
                else _absorbed[key] = fresh;
            }

            // 被拖去合并的段不再单独占一张卡（用户 2026-12-17：合并后被拖的应该消失）
            var absorbedIds = new HashSet<string>(
                _absorbed.Values.SelectMany(x => x).Select(x => x.Id),
                StringComparer.Ordinal);
            var visible = segs
                .Where(s => s.Status != 0 || !absorbedIds.Contains(s.Id))
                .ToList();

            // 目标/小项缓存（灰卡和归目标面板共用）
            _activeGoals = (await _goals.GetAllAsync())
                .Where(g => !g.Deleted && g.Status != 2 && g.Status != 3)
                .ToList();
            _stepsByGoal = (await _goalSteps.GetAllAsync())
                .Where(s => !s.Deleted)
                .GroupBy(s => s.GoalId, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(s => s.SortOrder).ThenBy(s => s.CreatedAt).ToList(),
                    StringComparer.Ordinal);

            Rows.Children.Clear();

            int pendingCount = visible.Count(s => s.Status == 0);
            int doneCount = visible.Count - pendingCount;
            int unknown = visible.Count(s => s.Status == 0 && string.IsNullOrEmpty(s.PieceCode));

            HeadLabel.Text = pendingCount == 0
                ? (doneCount > 0 ? "今天的时间线都处理完了。" : "没有待确认的时间片。")
                : $"{pendingCount} 段待确认"
                    + (unknown > 0 ? $" · 其中 {unknown} 段没猜出标签，点「标签」自己挑" : "")
                    + (doneCount > 0 ? $" · 另有 {doneCount} 段已处理（灰卡，隔天自动收走）" : "");

            EmptyLabel.IsVisible = pendingCount == 0;
            ApplyAllBtn.IsVisible = visible.Any(s => s.Status == 0 && !string.IsNullOrEmpty(s.PieceCode));

            foreach (var seg in visible)
            {
                Rows.Children.Add(seg.Status == 0 ? BuildPendingCard(seg) : BuildDoneCard(seg));
            }
        }

        // ============================================================
        // 待确认卡（R35 布局：信息 + 记入/忽略 + 标签/时长/目标/备注）
        // ============================================================

        private View BuildPendingCard(LocalPendingSegment seg)
        {
            _absorbed.TryGetValue(seg.Id, out var absorbed);
            absorbed = (absorbed ?? new List<LocalPendingSegment>())
                .OrderBy(a => a.StartedAt)
                .ToList();
            int absorbedMin = absorbed.Sum(a => Math.Max(0, a.Minutes));
            int totalMin = Math.Max(1, seg.Minutes) + absorbedMin;
            bool merged = absorbed.Count > 0;

            long fromTs = seg.StartedAt;
            long toTs = seg.EndedAt;
            foreach (var a in absorbed)
            {
                if (a.StartedAt < fromTs) fromTs = a.StartedAt;
                if (a.EndedAt > toTs) toTs = a.EndedAt;
            }

            string timeText =
                $"{Period.ToLocalTime(fromTs):MM-dd HH:mm} – {Period.ToLocalTime(toTs):HH:mm}"
                + $" · {FormatMin(totalMin)}"
                + (merged ? $" · 合并 {absorbed.Count + 1} 段" : string.Empty);

            string pieceText = seg.PieceCode.Length > 0
                ? _settings.DisplayName(seg.PieceCode)
                : "没猜出来（点下面「标签」挑）";
            string appText = seg.SourceApp.Length > 0
                ? " · 证据：" + seg.SourceApp[(seg.SourceApp.LastIndexOf('.') + 1)..]
                : string.Empty;

            // ---- 左：时间片信息（点它看详情） ----
            var info = new VerticalStackLayout { Spacing = 3 };
            info.Children.Add(new Label { Text = timeText, FontSize = 15, FontAttributes = FontAttributes.Bold });
            info.Children.Add(ThemedLabel($"标签：{pieceText}{appText}", 12, "#78766E", "#A8A69E"));
            info.Children.Add(ThemedLabel(GoalToggleText(seg), 12, "#78766E", "#A8A69E"));
            if (!string.IsNullOrWhiteSpace(seg.Note))
                info.Children.Add(ThemedLabel($"备注：{seg.Note}", 12, "#78766E", "#A8A69E",
                    LineBreakMode.TailTruncation));

            if (merged)
            {
                info.Children.Add(ThemedLabel(
                    $"已并入 {absorbed.Count} 段 · 按住片段左右滑出可移出", 11, "#9A9890", "#6E6C66"));
                foreach (var a in absorbed)
                    info.Children.Add(BuildMemberRow(a, seg.Id));
            }

            var infoTap = new TapGestureRecognizer();
            infoTap.Tapped += (_, _) => ShowDetail(seg, absorbed, totalMin, fromTs, toTs);
            info.GestureRecognizers.Add(infoTap);

            // ---- 面板宿主 + 四个按钮互斥的状态 ----
            string activeKey = string.Empty;
            var tabLabels = new Dictionary<string, Label>(StringComparer.Ordinal);
            var panelHost = new VerticalStackLayout { Spacing = 6, IsVisible = false, Padding = new Thickness(12, 0, 12, 10) };

            void PaintTabs()
            {
                foreach (var kv in tabLabels)
                    SetTabColor(kv.Value, kv.Key == activeKey);
            }

            void ClosePanels()
            {
                activeKey = string.Empty;
                panelHost.Children.Clear();
                panelHost.IsVisible = false;
                PaintTabs();
            }

            View BuildGoalPanelView()
            {
                return BuildGoalPicker(seg,
                    rebuild: () =>
                    {
                        // 选中某个目标后留在面板里继续列它的小项
                        panelHost.Children.Clear();
                        panelHost.Children.Add(BuildGoalPanelView());
                    },
                    reload: async () => await LoadAsync());
            }

            void TogglePanel(string key)
            {
                // 四个按钮互斥：点开一个自动收起另一个；再点同一个 = 收起
                if (activeKey == key)
                {
                    ClosePanels();
                    return;
                }
                activeKey = key;
                panelHost.Children.Clear();
                View panel = key switch
                {
                    "标签" => BuildPiecePicker(seg),
                    "时长" => BuildDurationPanel(seg, absorbed, absorbedMin, totalMin),
                    "目标" => BuildGoalPanelView(),
                    "备注" => BuildNotePanel(seg),
                    _ => new Label(),
                };
                panelHost.Children.Add(panel);
                panelHost.IsVisible = true;
                PaintTabs();
            }

            // ---- 右列：记入 / 忽略（竖排） ----
            var btnApply = MakePill("记入", "#185FA5", "#FFFFFF", "#185FA5", "#FFFFFF");
            btnApply.WidthRequest = 56;
            btnApply.HeightRequest = 34;
            btnApply.Padding = new Thickness(0);
            btnApply.Clicked += async (_, _) =>
            {
                if (string.IsNullOrEmpty(seg.PieceCode))
                {
                    // 没标签时别去 TogglePanel("标签")：那会让「记入」看起来像「标签」被点，
                    // 而且 TogglePanel 是切换逻辑，面板本就开着时还会把它关掉。
                    // 直接弹选择表，选完立刻记入，一步到位。
                    string[] choices = Pieces.All
                        .Select(p => $"{p.Emoji} {_settings.DisplayName(p.Code)}")
                        .ToArray();
                    string pick = await DisplayActionSheet(
                        "这段还没标签，选一个就直接记入", "取消", null, choices);
                    if (string.IsNullOrEmpty(pick)) return;
                    var chosen = Pieces.All.FirstOrDefault(
                        p => $"{p.Emoji} {_settings.DisplayName(p.Code)}" == pick);
                    if (chosen is null) return;
                    await ApplySegmentAsync(seg, chosen.Code, confirmed: true);
                    return;
                }
                await ApplySegmentAsync(seg, seg.PieceCode, confirmed: true);
            };

            var btnIgnore = MakePill("忽略", "#F1EFE8", "#78766E", "#2C2C2A", "#A8A69E");
            btnIgnore.WidthRequest = 56;
            btnIgnore.HeightRequest = 34;
            btnIgnore.Padding = new Thickness(0);
            btnIgnore.Clicked += async (_, _) => await IgnoreAsync(seg, absorbed);

            var rightCol = new VerticalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
            };
            rightCol.Children.Add(btnApply);
            rightCol.Children.Add(btnIgnore);

            var mainGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 10,
                Padding = new Thickness(12, 10, 10, 10),
            };
            mainGrid.Children.Add(info);
            Grid.SetColumn(rightCol, 1);
            mainGrid.Children.Add(rightCol);

            // ---- 底部四个按钮：标签 / 时长 / 目标 / 备注 ----
            var tabs = new Grid { Padding = new Thickness(2, 0, 2, 0) };
            for (int i = 0; i < 4; i++)
                tabs.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            string[] keys = { "标签", "时长", "目标", "备注" };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                var lbl = new Label
                {
                    Text = key,
                    FontSize = 12,
                    HorizontalTextAlignment = TextAlignment.Center,
                    VerticalTextAlignment = TextAlignment.Center,
                    Padding = new Thickness(0, 8),
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => TogglePanel(key);
                lbl.GestureRecognizers.Add(tap);
                Grid.SetColumn(lbl, i);
                tabs.Children.Add(lbl);
                tabLabels[key] = lbl;
            }
            PaintTabs();

            var divider = new BoxView { HeightRequest = 1 };
            divider.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb("#EFEDE5"), Color.FromArgb("#34342F"));

            var rootStack = new VerticalStackLayout { Spacing = 0 };

            // 拖拽手柄（用户 2026-12-17 报"长按合并用不了"的修复）：
            // DragGestureRecognizer 必须挂在**没有其它手势**的独立 View 上。之前挂在整卡 Border 上，
            // 但信息区 info 有 Tap(看详情)、tab 有 Tap、成员行有 Pan —— Android 触摸先被这些子手势截获，
            // 父 Border 的长按 drag 永远收不到。手柄只挂 drag，一按就触发，稳。
            // 合并卡不能再拖（集合内不能再合并），所以不显示手柄，但仍可做放置目标。
            if (!merged)
            {
                var handle = new Label
                {
                    Text = "⠿  长按拖动 · 合并到另一段",
                    FontSize = 10,
                    HorizontalTextAlignment = TextAlignment.Center,
                    Padding = new Thickness(0, 5, 0, 3),
                };
                handle.SetAppThemeColor(Label.TextColorProperty,
                    Color.FromArgb("#9A9890"), Color.FromArgb("#6E6C66"));
                var drag = new DragGestureRecognizer();
                drag.DragStarting += (_, e) =>
                {
                    try { e.Data.Properties["segId"] = seg.Id; }
                    catch { /* 个别平台不支持 Properties，拖不起来也不影响其它操作 */ }
                };
                handle.GestureRecognizers.Add(drag);
                rootStack.Children.Add(handle);
            }

            rootStack.Children.Add(mainGrid);
            rootStack.Children.Add(divider);
            rootStack.Children.Add(tabs);
            rootStack.Children.Add(panelHost);

            var card = new Border
            {
                StrokeThickness = 1,
                Padding = new Thickness(0),
                Content = rootStack,
            };
            card.SetAppThemeColor(Border.StrokeProperty,
                Color.FromArgb("#E3E0D8"), Color.FromArgb("#3A3A36"));

            // 放置目标仍挂整卡（含合并卡）：拖到卡片任意位置都能并入。
            AttachMergeDrop(card, seg);
            return card;
        }

        /// <summary>
        /// 合并卡里的成员片段行：按住左右滑出（位移超过阈值）= 从集合里移出，
        /// 回到独立卡。用 Pan 跟手拖动并给位移，松手时没滑出就弹回原位。
        /// </summary>
        private View BuildMemberRow(LocalPendingSegment a, string parentId)
        {
            string piece = a.PieceCode.Length > 0 ? _settings.DisplayName(a.PieceCode) : "未分类";
            var text = ThemedLabel(
                $"≡  {Period.ToLocalTime(a.StartedAt):HH:mm}–{Period.ToLocalTime(a.EndedAt):HH:mm} · {FormatMin(Math.Max(1, a.Minutes))} · {piece}",
                12, "#44443F", "#C9C7BF");

            var row = new Border
            {
                StrokeThickness = 1,
                Padding = new Thickness(8, 6),
                Content = text,
            };
            row.SetAppThemeColor(Border.StrokeProperty, Color.FromArgb("#E3E0D8"), Color.FromArgb("#3A3A36"));
            row.StrokeShape = new RoundRectangle { CornerRadius = 8 };

            double totalX = 0, totalY = 0;
            var pan = new PanGestureRecognizer();
            pan.PanUpdated += async (_, e) =>
            {
                switch (e.StatusType)
                {
                    case GestureStatus.Started:
                        totalX = totalY = 0;
                        row.Opacity = 0.55;
                        break;
                    case GestureStatus.Running:
                        totalX = e.TotalX;
                        totalY = e.TotalY;
                        row.TranslationX = e.TotalX;
                        row.TranslationY = e.TotalY;
                        break;
                    case GestureStatus.Completed:
                    case GestureStatus.Canceled:
                        bool movedOut = Math.Abs(totalX) > 64 || Math.Abs(totalY) > 44;
                        row.TranslationX = 0;
                        row.TranslationY = 0;
                        row.Opacity = 1;
                        if (e.StatusType == GestureStatus.Completed && movedOut)
                            await RemoveMemberAsync(parentId, a.Id);
                        break;
                }
            };
            row.GestureRecognizers.Add(pan);
            return row;
        }

        /// <summary>把成员从合并集合里移出：原段还在库里，下次 LoadAsync 自动变回独立卡。</summary>
        private async Task RemoveMemberAsync(string parentId, string memberId)
        {
            if (!_absorbed.TryGetValue(parentId, out var list)) return;
            int idx = list.FindIndex(a => a.Id == memberId);
            if (idx < 0) return;
            list.RemoveAt(idx);
            if (list.Count == 0) _absorbed.Remove(parentId);
            await LoadAsync();
        }

        // ============================================================
        // 拖拽合并（照 QuadrantPage 的 DragGestureRecognizer/DropGestureRecognizer 模子）
        // ============================================================

        /// <summary>
        /// 放置目标：拖到谁上就并入谁。拖拽源已移到各卡专属的手柄上（见 BuildPendingCard），
        /// 这里只负责接 Drop —— 避免和卡片里 info/tab/成员行上的 Tap/Pan 手势抢触摸。
        /// </summary>
        private void AttachMergeDrop(Border card, LocalPendingSegment seg)
        {
            var drop = new DropGestureRecognizer { AllowDrop = true };
            drop.DragOver += (_, e) =>
            {
                // 有东西在头顶时给个变淡反馈，不然不知道松手会落在哪
                card.Opacity = 0.6;
                e.AcceptedOperation = DataPackageOperation.Copy;
            };
            drop.DragLeave += (_, _) => card.Opacity = 1;
            drop.Drop += (_, e) =>
            {
                card.Opacity = 1;
                string? fromId = null;
                try
                {
                    if (e.Data?.Properties is { } props
                        && props.TryGetValue("segId", out var v)
                        && v is string s)
                    {
                        fromId = s;
                    }
                }
                catch { /* 拖拽通道不给数据就当没拖 */ }
                OnMergedOnto(fromId, seg.Id);
            };
            card.GestureRecognizers.Add(drop);
        }

        /// <summary>拖 from 段到 onto 段上：from 并入 onto，onto 的标签说了算。链式并（from 自己已有被并段）跟着一起搬。</summary>
        private async void OnMergedOnto(string? fromId, string ontoId)
        {
            if (string.IsNullOrEmpty(fromId) || fromId == ontoId) return;

            var all = await _pending.GetAllAsync();
            var from = all.FirstOrDefault(s => s.Id == fromId && s.Status == 0);
            if (from is null) return;

            // 已被并进别的卡的段不能再被拖（它已经在合并卡里，只能拖出去，不能再合并）
            foreach (var list in _absorbed.Values)
            {
                if (list.Any(a => a.Id == fromId)) return;
            }
            // onto 自己不能是别的集合的成员
            foreach (var list in _absorbed.Values)
            {
                if (list.Any(a => a.Id == ontoId)) return;
            }

            if (!_absorbed.TryGetValue(ontoId, out var target))
            {
                target = new List<LocalPendingSegment>();
                _absorbed[ontoId] = target;
            }
            if (_absorbed.Remove(fromId, out var chain)) target.AddRange(chain);
            target.Add(from);

            await LoadAsync();
        }

        // ============================================================
        // 已处理灰卡
        // ============================================================

        private View BuildDoneCard(LocalPendingSegment seg)
        {
            string timeText =
                $"{Period.ToLocalTime(seg.StartedAt):MM-dd HH:mm} – {Period.ToLocalTime(seg.EndedAt):HH:mm}"
                + $" · {FormatMin(Math.Max(1, seg.Minutes))}";

            string pieceText = seg.PieceCode.Length > 0
                ? _settings.DisplayName(seg.PieceCode)
                : "未知片";
            string tag = seg.Status == 3 ? "自动入库" : "已记入";

            var info = new VerticalStackLayout { Spacing = 2 };
            var head = new Label { Text = $"✓ {tag} · {pieceText}", FontSize = 13 };
            head.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb("#78766E"), Color.FromArgb("#A8A69E"));
            info.Children.Add(head);
            var time = new Label { Text = timeText, FontSize = 12 };
            time.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb("#9A9890"), Color.FromArgb("#6E6C66"));
            info.Children.Add(time);

            var card = new Border
            {
                StrokeThickness = 1,
                Padding = new Thickness(12, 8),
                Opacity = 0.72,
                Content = info,
            };
            card.SetAppThemeColor(Border.StrokeProperty,
                Color.FromArgb("#E9E6DE"), Color.FromArgb("#34342F"));
            return card;
        }

        // ============================================================
        // 四个面板：标签 / 时长 / 目标 / 备注（建在卡片下面，改完 LoadAsync 收起）
        // ============================================================

        /// <summary>标签：12 个片的胶囊网格。选中只改标签并落库，不再顺手记入（记入是右边那个按钮的事）。</summary>
        private View BuildPiecePicker(LocalPendingSegment seg)
        {
            var flex = new FlexLayout
            {
                Wrap = FlexWrap.Wrap,
                JustifyContent = FlexJustify.Start,
            };

            foreach (var piece in Pieces.All)
            {
                string code = piece.Code;
                bool selected = code == seg.PieceCode;
                flex.Children.Add(GoalChip(
                    $"{piece.Emoji} {_settings.DisplayName(piece.Code)}",
                    selected,
                    () => _ = SetPieceAsync(seg, code)));
            }
            return flex;
        }

        private async Task SetPieceAsync(LocalPendingSegment seg, string code)
        {
            seg.PieceCode = code;
            await _pending.UpdateAsync(seg);
            await LoadAsync();
        }

        /// <summary>
        /// 时长：滑块（单位分钟）。合并卡只改主段时长，使「总时长 = 主段 + 已并入各段」等于滑块值。
        /// 拖动停下 700ms 就落库并收起面板（不赌 Slider.DragCompleted 在各平台都触发）。
        /// 上限防呆：不能长过下一段开始、不能超过此刻、不跨出当天；没空档就只能保持或缩短。
        /// </summary>
        private View BuildDurationPanel(LocalPendingSegment seg, List<LocalPendingSegment> absorbed,
            int absorbedMin, int totalMin)
        {
            int min = absorbed.Count > 0 ? absorbedMin + 1 : 1;
            int cur = Math.Clamp(totalMin, min, int.MaxValue);
            int cap = Math.Max(cur, MaxTotalDurationMinutes(seg, absorbed, absorbedMin));
            int max = cap;

            var valueLabel = new Label { Text = $"时长：{cur} 分钟", FontSize = 13, FontAttributes = FontAttributes.Bold };
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = cur,
            };
            var stack = new VerticalStackLayout { Spacing = 2 };
            stack.Children.Add(valueLabel);
            stack.Children.Add(slider);
            stack.Children.Add(ThemedLabel(
                cur >= cap
                    ? $"已到上限 {cap} 分钟（后面接着下一段 / 到此刻为止，不能再长）"
                    : $"拖动调整，单位分钟（{min}–{cap}），最多到下一段开始或此刻",
                11, "#9A9890", "#6E6C66"));

            bool ready = false;
            int pending = cur;
            CancellationTokenSource? cts = null;
            slider.ValueChanged += async (_, e) =>
            {
                if (!ready) return;
                pending = Math.Clamp((int)Math.Round(e.NewValue), min, max);
                valueLabel.Text = $"时长：{pending} 分钟";
                cts?.Cancel();
                cts?.Dispose();
                cts = new CancellationTokenSource();
                try { await Task.Delay(700, cts.Token); }
                catch (TaskCanceledException) { return; }

                ready = false;   // 收尾一次，防止重复落库
                int segMin = Math.Max(1, pending - absorbedMin);
                seg.EndedAt = seg.StartedAt + segMin * 60_000L;
                await _pending.UpdateAsync(seg);
                await LoadAsync();
            };
            ready = true;
            return stack;
        }

        /// <summary>
        /// 可编辑的总时长上限（分钟）：从本段开始到「下一段待确认开始 / 此刻 / 当天结束」的最早者，
        /// 加上已并入段的分钟数（合并卡的滑块是总时长）。
        /// </summary>
        private int MaxTotalDurationMinutes(LocalPendingSegment seg, List<LocalPendingSegment> absorbed, int absorbedMin)
        {
            var absorbedIds = absorbed.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            var dayStart = Period.StartOfDay(DateTimeOffset.FromUnixTimeMilliseconds(seg.StartedAt));
            var todayStart = Period.StartOfDay(DateTimeOffset.UtcNow);
            long dayEnd = dayStart.AddDays(1).ToUnixTimeMilliseconds();
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long limitEnd = dayStart.ToUnixTimeMilliseconds() == todayStart.ToUnixTimeMilliseconds()
                ? Math.Min(dayEnd, now)
                : dayEnd;

            foreach (var other in _pendingCache)
            {
                if (other.Id == seg.Id || absorbedIds.Contains(other.Id) || other.Status != 0) continue;
                if (other.StartedAt > seg.StartedAt && other.StartedAt < limitEnd)
                    limitEnd = other.StartedAt;
            }

            long mainMs = limitEnd - seg.StartedAt;
            int mainMax = mainMs < 60_000L ? 1 : (int)(mainMs / 60_000L);
            return Math.Max(1, absorbedMin + mainMax);
        }

        /// <summary>目标：自动 / 不归 / 各目标（有则列小项，选完落前端态并收起；选中目标先留在面板里列小项）。</summary>
        private View BuildGoalPicker(LocalPendingSegment seg, Action rebuild, Func<Task> reload)
        {
            bool manual = _goalPicks.TryGetValue(seg.Id, out var pick);
            if (!manual) pick = ("", "");

            var flex = new FlexLayout
            {
                Wrap = FlexWrap.Wrap,
                JustifyContent = FlexJustify.Start,
            };

            flex.Children.Add(GoalChip("自动", !manual, () =>
            {
                _goalPicks.Remove(seg.Id);
                _ = reload();
            }));

            flex.Children.Add(GoalChip("不归目标", manual && pick.GoalId.Length == 0, () =>
            {
                _goalPicks[seg.Id] = ("", "");
                _ = reload();
            }));

            foreach (var goal in _activeGoals)
            {
                string goalId = goal.Id;
                flex.Children.Add(GoalChip(goal.Title, manual && pick.GoalId == goalId, () =>
                {
                    _goalPicks[seg.Id] = (goalId, string.Empty);
                    if (_stepsByGoal.TryGetValue(goalId, out var st) && st.Count > 0) rebuild();
                    else _ = reload();
                }));
            }

            var panel = new VerticalStackLayout { Spacing = 6 };
            panel.Children.Add(flex);

            if (manual && pick.GoalId.Length > 0
                && _stepsByGoal.TryGetValue(pick.GoalId, out var steps)
                && steps.Count > 0)
            {
                var stepFlex = new FlexLayout
                {
                    Wrap = FlexWrap.Wrap,
                    JustifyContent = FlexJustify.Start,
                };
                foreach (var step in steps)
                {
                    string stepId = step.Id;
                    string goalId = pick.GoalId;
                    stepFlex.Children.Add(GoalChip(step.Title, pick.StepId == stepId, () =>
                    {
                        _goalPicks[seg.Id] = (goalId, stepId);
                        _ = reload();
                    }));
                }
                panel.Children.Add(stepFlex);
            }

            return panel;
        }

        /// <summary>备注：内联编辑框 + 完成。点完成落库并收起（备注写进 pending_segments.Note）。</summary>
        private View BuildNotePanel(LocalPendingSegment seg)
        {
            var editor = new Editor
            {
                Placeholder = "这段在干嘛（可选）",
                FontSize = 12,
                HeightRequest = 64,
                Text = seg.Note,
            };
            var done = MakePill("完成", "#185FA5", "#FFFFFF", "#185FA5", "#FFFFFF");
            done.HeightRequest = 30;
            done.Padding = new Thickness(14, 0);
            done.HorizontalOptions = LayoutOptions.End;
            done.Clicked += async (_, _) =>
            {
                seg.Note = (editor.Text ?? string.Empty).Trim();
                await _pending.UpdateAsync(seg);
                await LoadAsync();
            };

            var panel = new VerticalStackLayout { Spacing = 6 };
            panel.Children.Add(editor);
            panel.Children.Add(done);
            return panel;
        }

        /// <summary>面板里的小胶囊：选中态填蓝，未选中态淡底。</summary>
        private Button GoalChip(string text, bool selected, Action onTap)
        {
            var btn = new Button
            {
                Text = text,
                FontSize = 12,
                HeightRequest = 30,
                Padding = new Thickness(10, 0),
                CornerRadius = 15,
            };

            if (selected)
            {
                btn.SetAppThemeColor(Button.BackgroundColorProperty,
                    Color.FromArgb("#185FA5"), Color.FromArgb("#185FA5"));
                btn.SetAppThemeColor(Button.TextColorProperty,
                    Color.FromArgb("#FFFFFF"), Color.FromArgb("#FFFFFF"));
            }
            else
            {
                btn.SetAppThemeColor(Button.BackgroundColorProperty,
                    Color.FromArgb("#E6F1FB"), Color.FromArgb("#1E3550"));
                btn.SetAppThemeColor(Button.TextColorProperty,
                    Color.FromArgb("#185FA5"), Color.FromArgb("#7FB4E8"));
            }

            btn.Clicked += (_, _) => onTap();
            return btn;
        }

        /// <summary>信息区/详情里显示的当前目标文案：自动映射 / 手动选择 / 不归。</summary>
        private string GoalToggleText(LocalPendingSegment seg)
        {
            if (!_goalPicks.TryGetValue(seg.Id, out var pick))
            {
                string autoId = _settings.HasGoalFor(seg.PieceCode) ? _settings.GoalFor(seg.PieceCode) : string.Empty;
                string autoName = _activeGoals.FirstOrDefault(g => g.Id == autoId)?.Title ?? string.Empty;
                return autoName.Length > 0 ? $"目标：自动 →「{autoName}」" : "目标：自动";
            }
            if (pick.GoalId.Length == 0) return "目标：不归";
            string name = _activeGoals.FirstOrDefault(g => g.Id == pick.GoalId)?.Title ?? "（已结束）";
            return $"目标：手动 →「{name}」";
        }

        // ============================================================
        // 详情浮层
        // ============================================================

        private void ShowDetail(LocalPendingSegment seg, List<LocalPendingSegment> absorbed,
            int totalMin, long fromTs, long toTs)
        {
            DetailTitle.Text = absorbed.Count > 0 ? $"时间片详情 · 合并 {absorbed.Count + 1} 段" : "时间片详情";
            DetailBody.Children.Clear();

            string piece = seg.PieceCode.Length > 0 ? _settings.DisplayName(seg.PieceCode) : "没猜出来";
            DetailBody.Children.Add(DetailRow("时间",
                $"{Period.ToLocalTime(fromTs):MM-dd HH:mm} – {Period.ToLocalTime(toTs):HH:mm}"));
            DetailBody.Children.Add(DetailRow("时长", $"{FormatMin(totalMin)}（{totalMin} 分钟）"));
            DetailBody.Children.Add(DetailRow("标签", piece));
            DetailBody.Children.Add(DetailRow("目标", GoalToggleText(seg).Replace("目标：", string.Empty)));
            DetailBody.Children.Add(DetailRow("备注", string.IsNullOrWhiteSpace(seg.Note) ? "（无）" : seg.Note));
            if (seg.SourceApp.Length > 0)
                DetailBody.Children.Add(DetailRow("证据", seg.SourceApp));

            if (absorbed.Count > 0)
            {
                DetailBody.Children.Add(DetailRow("合并片段", $"{absorbed.Count} 段（时长按各段相加）"));
                int n = 2;
                foreach (var a in absorbed)
                {
                    string ap = a.PieceCode.Length > 0 ? _settings.DisplayName(a.PieceCode) : "未分类";
                    string line = $"{Period.ToLocalTime(a.StartedAt):HH:mm}–{Period.ToLocalTime(a.EndedAt):HH:mm}"
                                  + $" · {Math.Max(1, a.Minutes)} 分钟 · {ap}";
                    if (!string.IsNullOrWhiteSpace(a.Note)) line += $"\n备注：{a.Note}";
                    DetailBody.Children.Add(DetailRow($"片段 {n}", line));
                    n++;
                }
            }

            DetailOverlay.IsVisible = true;
        }

        private static View DetailRow(string key, string value)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(68),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 8,
            };
            var k = new Label { Text = key, FontSize = 12, VerticalOptions = LayoutOptions.Start };
            k.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#78766E"), Color.FromArgb("#A8A69E"));
            var v = new Label { Text = value, FontSize = 13, LineBreakMode = LineBreakMode.WordWrap };
            v.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#2C2C2A"), Color.FromArgb("#E8E6DF"));
            grid.Children.Add(k);
            Grid.SetColumn(v, 1);
            grid.Children.Add(v);
            return grid;
        }

        private void OnCloseDetailClicked(object? sender, EventArgs e)
        {
            DetailOverlay.IsVisible = false;
        }

        // ============================================================
        // 入库 / 忽略
        // ============================================================

        /// <summary>
        /// 把一段写进正式时间块。confirmed = 人点过（状态 1）；
        /// 否则走兜底（状态 3 + AutoApplied 标记，统计口径可区分）。
        /// 有被并段时：时长 = 各段相加，起止取各段的并集（最早开始 ~ 最晚结束），
        /// 被并段物理删除（其信息已并入这一块）。
        /// </summary>
        private async Task ApplySegmentAsync(LocalPendingSegment seg, string pieceCode, bool confirmed)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            _absorbed.TryGetValue(seg.Id, out var absorbed);
            absorbed ??= new List<LocalPendingSegment>();
            int minutes = Math.Max(1, seg.Minutes) + absorbed.Sum(a => Math.Max(0, a.Minutes));

            long fromTs = seg.StartedAt;
            long toTs = seg.EndedAt;
            foreach (var a in absorbed)
            {
                if (a.StartedAt < fromTs) fromTs = a.StartedAt;
                if (a.EndedAt > toTs) toTs = a.EndedAt;
            }

            // 归目标：手动选择优先（"" = 明确不归），否则走片→目标自动映射
            string goalId;
            string stepId;
            if (_goalPicks.TryGetValue(seg.Id, out var pick))
            {
                goalId = pick.GoalId;
                stepId = pick.StepId;
            }
            else
            {
                goalId = _settings.HasGoalFor(pieceCode) ? _settings.GoalFor(pieceCode) : string.Empty;
                stepId = string.Empty;
            }

            await _blocks.InsertAsync(new LocalBlock
            {
                Id = Guid.NewGuid().ToString("N"),
                PieceCode = pieceCode,
                OccurredAt = seg.StartedAt,
                DurationMin = minutes,
                GoalId = goalId,
                GoalStepId = stepId,
                Note = seg.Note ?? string.Empty,
                Worth = 0,
                Lesson = string.Empty,
                PlanId = string.Empty,
                Anomaly = IsCrossDay(seg) ? 1 : 0,
                Mood = 0,
                // 重点：从这里开始，时间块终于有真实的起止时刻了
                StartedAt = fromTs,
                EndedAt = toTs,
                CreatedAt = now,
                UpdatedAt = now,
            });

            seg.Status = confirmed ? 1 : 3;
            seg.AutoApplied = !confirmed;
            seg.PieceCode = pieceCode;   // 换片后灰卡显示真实片，不是旧候选
            seg.ConfirmedAt = now;
            await _pending.UpdateAsync(seg);

            // 被并段结清：物理删（pending_segments 本来就是"过期直接物理删"的口径）
            foreach (var a in absorbed)
            {
                await _pending.DeleteAsync(a.Id);
            }
            _absorbed.Remove(seg.Id);
            _goalPicks.Remove(seg.Id);

            await LoadAsync();
        }

        /// <summary>忽略：合并集合连成员一起忽略（只标状态，不删库）。</summary>
        private async Task IgnoreAsync(LocalPendingSegment seg, List<LocalPendingSegment> absorbed)
        {
            seg.Status = 2;
            await _pending.UpdateAsync(seg);
            foreach (var a in absorbed)
            {
                a.Status = 2;
                await _pending.UpdateAsync(a);
            }
            _absorbed.Remove(seg.Id);
            _goalPicks.Remove(seg.Id);
            await LoadAsync();
        }

        /// <summary>「剩下的按候选全部入库」：空候选段跳过（留着等人挑）。</summary>
        private async void OnApplyAllClicked(object? sender, EventArgs e)
        {
            await ApplyAllPendingAsync();
        }

        private async Task ApplyAllPendingAsync()
        {
            foreach (var seg in await PendingTargetsAsync())
            {
                await ApplySegmentAsync(seg, seg.PieceCode, confirmed: false);
            }

            await LoadAsync();
        }

        /// <summary>兜底入库的对象：所有待确认段，排除已被并进别的卡的（它们跟着目标卡一起结清）。</summary>
        private async Task<List<LocalPendingSegment>> PendingTargetsAsync()
        {
            var absorbedIds = new HashSet<string>(
                _absorbed.Values.SelectMany(x => x).Select(x => x.Id),
                StringComparer.Ordinal);

            return (await _pending.GetAllAsync())
                .Where(s => s.Status == 0 && s.PieceCode.Length > 0 && !absorbedIds.Contains(s.Id))
                .ToList();
        }

        // ============================================================
        // 小工具
        // ============================================================

        private static bool IsCrossDay(LocalPendingSegment seg)
            => Period.ToLocalTime(seg.StartedAt).Date != Period.ToLocalTime(seg.EndedAt).Date;

        private static string FormatMin(int minutes)
            => minutes >= 60 ? $"{minutes / 60} 小时 {minutes % 60} 分" : $"{minutes} 分钟";

        /// <summary>胶囊按钮。浅色/深色主题各给一对色（bg/fg 各两份），压住两套主题。</summary>
        private static Button MakePill(string text, string bgL, string fgL, string bgD, string fgD)
        {
            var btn = new Button
            {
                Text = text,
                FontSize = 12,
                HeightRequest = 32,
                Padding = new Thickness(12, 0),
                CornerRadius = 16,
            };
            btn.SetAppThemeColor(Button.BackgroundColorProperty,
                Color.FromArgb(bgL), Color.FromArgb(bgD));
            btn.SetAppThemeColor(Button.TextColorProperty,
                Color.FromArgb(fgL), Color.FromArgb(fgD));
            return btn;
        }

        private static Label ThemedLabel(string text, double fontSize, string lightHex, string darkHex,
            LineBreakMode brk = LineBreakMode.WordWrap)
        {
            var lbl = new Label { Text = text, FontSize = fontSize, LineBreakMode = brk };
            lbl.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb(lightHex), Color.FromArgb(darkHex));
            return lbl;
        }

        private static void SetTabColor(Label lbl, bool active)
        {
            lbl.SetAppThemeColor(Label.TextColorProperty,
                active ? Color.FromArgb("#185FA5") : Color.FromArgb("#78766E"),
                active ? Color.FromArgb("#7FB4E8") : Color.FromArgb("#A8A69E"));
            lbl.FontAttributes = active ? FontAttributes.Bold : FontAttributes.None;
        }
    }
}
