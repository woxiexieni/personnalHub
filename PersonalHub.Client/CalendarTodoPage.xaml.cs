using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// R32 日历/待办主界面。
    ///
    /// 两个视图（日历 / 待办清单）读的是同一批数据：PlanKind==0 的想法 + todo_rules/todo_checkins。
    /// 月历格子里的"小点"来自 TodoService.GetPendingDaysAsync —— 有未落实待办的那天才画。
    /// 所有写操作都收敛到 TodoService，两个视图只同步"完成"这一个真值（idea.Done）。
    ///
    /// MAUI 陷阱（都有意为之，别改回去）：
    ///   - Border 没有 CornerRadius / CommandParameter → 圆角走 StrokeShape，参数走闭包捕获。
    ///   - Grid.Children.Add(view,row,col) 三参在 code-behind 不可用 → Grid.SetRow/SetColumn。
    ///   - UI 事件处理器里不写 ConfigureAwait(false)（否则 GoToAsync 抛 COMException）。
    ///   - Span 必须显式给 TextColor，否则深色下浅字压浅底。
    /// </summary>
    public partial class CalendarTodoPage : ContentPage
    {
        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#888780");
        private static readonly Color CardStroke = Color.FromArgb("#E3E0D8");
        private static readonly Color LinkBlue = Color.FromArgb("#185FA5");
        private static readonly Color GoalRed = Color.FromArgb("#A32D2D");
        private static readonly Color BlueBar = Color.FromArgb("#6B9AD2");
        private static readonly Color RedBar = Color.FromArgb("#C25E5E");
        private static readonly Color TrackGray = Color.FromArgb("#E6E3DA");
        private static readonly Color DotGreen = Color.FromArgb("#4A8F3C");

        private readonly TodoService _todos;
        private DateTime _cursorMonth;          // 当前显示的月份（1 号）
        private string _selectedDay = string.Empty;
        private HashSet<string> _pendingDays = new();
        private bool _listMode;
        private bool _loading;

        public CalendarTodoPage(TodoService todos)
        {
            InitializeComponent();
            _todos = todos;

            var today = TodoDays.Parse(TodoDays.Today());
            _cursorMonth = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            _selectedDay = TodoDays.Today();

            BuildWeekHeader();
            AttachSwipe();
            // 初始：日历视图 → 视图转换按钮深色（切到四象限后变蓝）
            ViewToggleBtn.TextColor = Color.FromArgb("#2C2C2A");
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await LoadAsync();
        }

        private void BuildWeekHeader()
        {
            WeekHeader.Children.Clear();
            // 周日开头（照截图）：日 一 二 三 四 五 六；周末淡一点
            var names = new[] { "日", "一", "二", "三", "四", "五", "六" };
            for (int col = 0; col < names.Length; col++)
            {
                var label = new Label
                {
                    Text = names[col],
                    FontSize = 12,
                    TextColor = col is 0 or 6 ? Color.FromArgb("#B4B2A9") : Muted,
                    HorizontalTextAlignment = TextAlignment.Center,
                    VerticalOptions = LayoutOptions.Center,
                };
                Grid.SetColumn(label, col);
                WeekHeader.Children.Add(label);
            }
        }

        // 左右滑换月：手势挂在月历容器上（纵向 ScrollView 与横向 Swipe 不冲突）
        private void AttachSwipe()
        {
            // 没有背景的 Grid 在 Android 上不接触摸；透明色不会像透明 BoxView 那样渲染成黑块。
            MonthGrid.BackgroundColor = Colors.Transparent;
            if (MonthGrid.GestureRecognizers.Count == 0)
                AttachMonthSwipes(MonthGrid);
        }

        /// <summary>
        /// 同一个左右滑要同时挂在容器和每个日期格上。
        /// 只挂容器时，格子（Border 自带透明背景）会先把触摸消费掉，Swipe 到不了父 Grid —— 这就是"滑了没反应"。
        /// </summary>
        private void AttachMonthSwipes(View view)
        {
            var left = new SwipeGestureRecognizer { Direction = SwipeDirection.Left };
            left.Swiped += (_, _) => OnSwipeMonth(1);
            var right = new SwipeGestureRecognizer { Direction = SwipeDirection.Right };
            right.Swiped += (_, _) => OnSwipeMonth(-1);
            view.GestureRecognizers.Add(left);
            view.GestureRecognizers.Add(right);
        }

        private async void OnSwipeMonth(int delta)
        {
            _cursorMonth = _cursorMonth.AddMonths(delta);
            // 先改标题：加载被 _loading 吞掉时也能立刻看到月份变了。
            MonthTitle.Text = $"{_cursorMonth.Year}年{_cursorMonth.Month}月";
            WeekLabel.Text = $"第{LunarCalendar.WeekOfYear(_cursorMonth)}周";
            await LoadAsync();
            StatusLabel.Text = delta > 0 ? "下月 →" : "← 上月";
        }

        // ============================================================
        // 加载 / 渲染月历
        // ============================================================

        private async Task LoadAsync()
        {
            if (_loading) return;
            _loading = true;
            try
            {
                int days = DateTime.DaysInMonth(_cursorMonth.Year, _cursorMonth.Month);
                string first = new DateTime(_cursorMonth.Year, _cursorMonth.Month, 1).ToString(TodoDays.Fmt);
                string last = new DateTime(_cursorMonth.Year, _cursorMonth.Month, days).ToString(TodoDays.Fmt);
                _pendingDays = await _todos.GetPendingDaysAsync(first, last);

                MonthTitle.Text = $"{_cursorMonth.Year}年{_cursorMonth.Month}月";
                // 第N周：取当月 1 号所在 ISO 周（照截图"第51周"的口径）
                WeekLabel.Text = $"第{LunarCalendar.WeekOfYear(_cursorMonth)}周";
                RenderMonth(days);
                await RenderSelectedDayAsync();

                var overdue = await _todos.GetOverdueCardsAsync();
                // 提示行只留"操作反馈"：没事的时候空着。
                // 常驻那句"左右滑换月…"压在卡片上，读起来像没清干净的多余小字。
                StatusLabel.Text = overdue.Count > 0
                    ? $"{overdue.Count} 项逾期未处理 · 去「计划行动」处理。"
                    : string.Empty;

                if (_listMode) await RenderListAsync();
            }
            catch (Exception ex)
            {
                StatusLabel.Text = "读取失败：" + ex.Message;
            }
            finally
            {
                _loading = false;
            }
        }

        private void RenderMonth(int daysInMonth)
        {
            MonthGrid.Children.Clear();
            MonthGrid.ColumnDefinitions.Clear();
            MonthGrid.RowDefinitions.Clear();
            for (int c = 0; c < 7; c++)
                MonthGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

            // 周日为一列：C# DayOfWeek 周日=0，直接就是偏移（照截图）
            int offset = (int)new DateTime(_cursorMonth.Year, _cursorMonth.Month, 1).DayOfWeek;
            int cells = offset + daysInMonth;
            int rows = (int)Math.Ceiling(cells / 7.0);
            for (int r = 0; r < rows; r++)
                MonthGrid.RowDefinitions.Add(new RowDefinition(GridLength.Star));

            string todayKey = TodoDays.Today();

            // 月初空位不铺任何 View：Grid  cells 留空就能排版。
            // 以前铺了 BoxView(Color=Transparent)，Android 上会渲染成黑块，
            // 就是截图里 12 月 1 日前那两格黑框。
            for (int d = 1; d <= daysInMonth; d++)
            {
                string key = new DateTime(_cursorMonth.Year, _cursorMonth.Month, d).ToString(TodoDays.Fmt);
                bool isToday = key == todayKey;
                bool isSelected = key == _selectedDay;
                bool hasPending = _pendingDays.Contains(key);

                var cell = BuildDayCell(d, key, isToday, isSelected, hasPending);
                int index = offset + d - 1;
                Grid.SetRow(cell, index / 7);
                Grid.SetColumn(cell, index % 7);
                MonthGrid.Children.Add(cell);
            }
        }

        private View BuildDayCell(int day, string key, bool isToday, bool isSelected, bool hasPending)
        {
            // 捕获 key 到闭包，不用 CommandParameter —— Border/手势的 sender 归属版本间有差异（记忆里的坑）
            string captured = key;
            var cellDate = TodoDays.Parse(key);
            var date = new DateTime(cellDate.Year, cellDate.Month, cellDate.Day);

            // 今天的数字外面套绿色实心圆（照截图）：用 Grid 叠一层圆底
            var numberHost = new Grid { WidthRequest = 34, HeightRequest = 34, HorizontalOptions = LayoutOptions.Center };
            if (isToday)
            {
                var circle = new Border
                {
                    BackgroundColor = DotGreen,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                    WidthRequest = 34,
                    HeightRequest = 34,
                };
                circle.StrokeShape = new RoundRectangle { CornerRadius = 17 };
                numberHost.Children.Add(circle);
            }
            else if (isSelected)
            {
                var circle = new Border
                {
                    BackgroundColor = Color.FromArgb("#E8F0FA"),
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                    WidthRequest = 34,
                    HeightRequest = 34,
                };
                circle.StrokeShape = new RoundRectangle { CornerRadius = 17 };
                numberHost.Children.Add(circle);
            }

            var dayLabel = new Label
            {
                Text = day.ToString(),
                FontSize = 15,
                FontAttributes = isToday || isSelected ? FontAttributes.Bold : FontAttributes.None,
                TextColor = isToday ? Colors.White : (isSelected ? LinkBlue : Ink),
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            };
            numberHost.Children.Add(dayLabel);

            // 农历/节气/节日小字（照截图"廿三/冬至/平安夜"）
            string small = LunarCalendar.SmallLabel(date);
            bool highlight = small is "冬至" or "圣诞节" or "元旦" or "春节" or "国庆节";
            var smallLabel = new Label
            {
                Text = small,
                FontSize = 9,
                TextColor = isToday ? DotGreen : (highlight ? Color.FromArgb("#A32D2D") : Color.FromArgb("#9A9992")),
                HorizontalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.NoWrap,
            };

            var stack = new VerticalStackLayout
            {
                Spacing = 1,
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Fill,
            };
            stack.Children.Add(numberHost);
            stack.Children.Add(smallLabel);

            // 有 pending 的小绿点（贴在小字下方，占位保持高度一致）
            if (hasPending)
                stack.Children.Add(new BoxView
                {
                    WidthRequest = 4, HeightRequest = 4, CornerRadius = 2,
                    Color = DotGreen, HorizontalOptions = LayoutOptions.Center,
                });

            var frame = new Border
            {
                BackgroundColor = Colors.Transparent,
                Stroke = Colors.Transparent,
                Padding = new Thickness(0),
                HeightRequest = 52,
            };
            frame.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() => OnDayTapped(captured)),
            });
            // 日期格自己也要认左右滑：父 Grid 收不到被格子消费的触摸。
            AttachMonthSwipes(frame);
            frame.Content = stack;
            return frame;
        }

        private async void OnDayTapped(string key)
        {
            _selectedDay = key;
            // 跨月点日期时把游标挪过去
            var d = TodoDays.Parse(key);
            if (d.Year != _cursorMonth.Year || d.Month != _cursorMonth.Month)
                _cursorMonth = new DateTime(d.Year, d.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            await LoadAsync();
        }

        // ============================================================
        // 导航 / 视图切换（月份靠滑动，视图靠底部按钮）
        // ============================================================

        private async void OnBack(object? sender, EventArgs e)
        {
            if (Shell.Current is not null && Shell.Current.Navigation.NavigationStack.Count > 1)
                await Shell.Current.GoToAsync("..");
        }

        // 右上角 ⋮：回今天（点它 > 选"回到今天"），避免再放月份按钮
        private async void OnTopMore(object? sender, EventArgs e)
        {
            string? choice = await DisplayActionSheet("日历", "取消", null, "回到今天");
            if (choice != "回到今天") return;
            var t = TodoDays.Parse(TodoDays.Today());
            _cursorMonth = new DateTime(t.Year, t.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            _selectedDay = TodoDays.Today();
            await LoadAsync();
        }

        /// <summary>
        /// 底部 ☰：直接打开独立的「计划行动」四象限页。
        /// 页内那套四象限连日历头一起撤掉了 —— 两套四象限长得不一样，
        /// 同一批待办在两个地方两种样子，只会让人怀疑哪个才算数。
        /// </summary>
        private async void OnToggleView(object? sender, EventArgs e)
        {
            await Shell.Current.GoToAsync(RecordCatalog.QuadrantRoute);
        }

        private void SwitchView(bool list)
        {
            _listMode = list;
            CalendarScroll.IsVisible = !list;
            ListScroll.IsVisible = list;
            // 视图转换按钮随当前视图变色：日历=深色，四象限=蓝色，给用户一个当前在哪的提示
            ViewToggleBtn.TextColor = list ? LinkBlue : Color.FromArgb("#2C2C2A");
        }

        // ============================================================
        // 卡片渲染
        // ============================================================

        private async Task RenderSelectedDayAsync()
        {
            DayCardList.Children.Clear();
            var cards = await _todos.GetCardsForDayAsync(_selectedDay);
            var d = TodoDays.Parse(_selectedDay);
            var date = new DateTime(d.Year, d.Month, d.Day);
            SelectedDayLabel.Text = (_selectedDay == TodoDays.Today() ? "今天 " : string.Empty) + TodoDays.ToLabel(_selectedDay);
            SelectedLunarLabel.Text = LunarCalendar.FullLabel(date);

            DayEmpty.IsVisible = cards.Count == 0;
            foreach (var card in cards)
                DayCardList.Children.Add(BuildCard(card));
        }

        private bool _checkinsExpanded;   // Ⅲ象限那组打卡是否展开

        private async Task RenderListAsync()
        {
            var overdue = await _todos.GetOverdueCardsAsync();
            OverdueSection.IsVisible = overdue.Count > 0;
            OverdueList.Children.Clear();
            foreach (var card in overdue)
                OverdueList.Children.Add(BuildCard(card, inOverdue: true));

            // 全部待办按 Urgent/Important 分四格，与独立四象限页同一批 LocalIdea（Kind=3/PlanKind=0）
            var all = await _todos.GetAllCardsAsync();
            var active = all.Where(c => !c.Done && !c.RetiredCard).ToList();

            foreach (var list in new[] { Quad1List, Quad2List, Quad3List, Quad4List })
                list.Children.Clear();

            foreach (var card in active)
            {
                var (u, i) = (card.Idea.Urgent, card.Idea.Important);
                var target = u && i ? Quad1List : (!u && i ? Quad2List : (u && !i ? Quad3List : Quad4List));

                // Ⅲ象限：重复打卡折叠成一组，不平铺（用户拍板，防象限塞满）
                if (u && !i && card.IsRepeat)
                    continue; // 统一在下面折叠区渲染

                target.Children.Add(BuildCard(card));
            }

            RenderCheckinGroup(active.Where(c => c.Idea.Urgent && !c.Idea.Important && c.IsRepeat).ToList());

            // 挂落点：拖到格子上改 Urgent/Important（复用独立四象限页的原生拖放模式）
            AttachDrop(Quad1, true, true);
            AttachDrop(Quad2, false, true);
            AttachDrop(Quad3, true, false);
            AttachDrop(Quad4, false, false);
        }

        /// <summary>Ⅲ象限的打卡组：一行标题 + 展开后逐张带进度条的卡。</summary>
        private void RenderCheckinGroup(List<TodoCard> checkins)
        {
            Quad3List.Children.Clear();
            if (checkins.Count == 0) return;

            int totalDone = checkins.Sum(c => c.ProgressDone);
            int totalTarget = checkins.Sum(c => c.ProgressTarget);
            Quad3List.Children.Add(MakeCheckinHead(checkins, totalDone, totalTarget));
            if (_checkinsExpanded)
                foreach (var c in checkins) Quad3List.Children.Add(BuildCard(c));
        }

        private Button MakeCheckinHead(List<TodoCard> checkins, int totalDone, int totalTarget)
        {
            var head = new Button
            {
                Text = $"今日打卡 {checkins.Count} 项 ({totalDone}/{totalTarget}) {(_checkinsExpanded ? "▾" : "▸")}",
                FontSize = 12,
                HeightRequest = 30,
                Padding = new Thickness(10, 0),
                CornerRadius = 15,
                BackgroundColor = Color.FromArgb("#F1EFE8"),
                TextColor = Ink,
                HorizontalOptions = LayoutOptions.Fill,
            };
            head.Clicked += (_, _) =>
            {
                _checkinsExpanded = !_checkinsExpanded;
                RenderCheckinGroup(checkins);
            };
            return head;
        }

        private void AttachDrop(View cell, bool urgent, bool important)
        {
            var drop = new DropGestureRecognizer { AllowDrop = true };
            drop.DragOver += (_, e) => e.AcceptedOperation = DataPackageOperation.Copy;
            drop.Drop += async (_, e) =>
            {
                try
                {
                    if (e.Data?.Properties is null ||
                        !e.Data.Properties.TryGetValue("ideaId", out object? v) ||
                        v is not string id) return;
                    await _todos.MoveToQuadrantAsync(id, urgent, important);
                    StatusLabel.Text = $"已移到「{QuadrantName(urgent, important)}」";
                    await LoadAsync();
                }
                catch (Exception ex) { StatusLabel.Text = "移动失败：" + ex.Message; }
            };
            cell.GestureRecognizers.Add(drop);
        }

        private static string QuadrantName(bool u, bool i)
            => u && i ? "Ⅰ 重要且紧急" : (!u && i ? "Ⅱ 重要不紧急" : (u && !i ? "Ⅲ 紧急不重要" : "Ⅳ 不紧急不重要"));

        private View BuildCard(TodoCard card, bool inOverdue = false)
        {
            var barColor = card.IsGoalStep ? RedBar : BlueBar;

            var cardBorder = new Border
            {
                BackgroundColor = card.Overdue ? Color.FromArgb("#FDF3F3") : Color.FromArgb("#F7F6F1"),
                Stroke = card.Overdue ? GoalRed : Color.FromArgb("#EFEDE5"),
                StrokeThickness = card.Overdue ? 1.5 : 1,
                Padding = new Thickness(14, 12),
            };
            cardBorder.StrokeShape = new RoundRectangle { CornerRadius = 12 };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(4),          // 左侧色束
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 10,
            };

            var bar = new BoxView { Color = barColor, CornerRadius = 2, VerticalOptions = LayoutOptions.Fill };
            Grid.SetColumn(bar, 0);
            grid.Children.Add(bar);

            var body = new VerticalStackLayout { Spacing = 5 };
            Grid.SetColumn(body, 1);
            grid.Children.Add(body);

            // 第一行：正文 + 完成/打卡按钮
            var row1 = new Grid { ColumnDefinitions = new ColumnDefinitionCollection { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };

            var text = new Label
            {
                Text = card.Text,
                FontSize = 14,
                TextColor = card.Done ? Muted : Ink,
                TextDecorations = card.Done ? TextDecorations.Strikethrough : TextDecorations.None,
                LineBreakMode = LineBreakMode.WordWrap,
                VerticalOptions = LayoutOptions.Center,
            };
            row1.Children.Add(text);

            var captured = card;
            View action;
            if (card.IsRepeat)
            {
                // 打卡是"记今天一次"，语义不同于勾选完成，保留文字按钮
                var checkBtn = new Button
                {
                    Text = card.CheckedToday ? "✓ 已打卡" : "打卡",
                    FontSize = 12,
                    HeightRequest = 30,
                    Padding = new Thickness(10, 0),
                    CornerRadius = 15,
                    BackgroundColor = card.CheckedToday ? DotGreen : LinkBlue,
                    TextColor = Colors.White,
                    VerticalOptions = LayoutOptions.Center,
                };
                checkBtn.Clicked += async (_, _) => await OnToggleDoneAsync(captured);
                action = checkBtn;
            }
            else
            {
                // 一次性待办：照截图的圆圈勾选（空心 ○ → 实心绿 ✓）
                var circle = new Border
                {
                    WidthRequest = 24,
                    HeightRequest = 24,
                    BackgroundColor = card.Done ? DotGreen : Colors.Transparent,
                    Stroke = card.Done ? DotGreen : Color.FromArgb("#C9C7BF"),
                    StrokeThickness = 1.5,
                    VerticalOptions = LayoutOptions.Center,
                };
                circle.StrokeShape = new RoundRectangle { CornerRadius = 12 };
                circle.GestureRecognizers.Add(new TapGestureRecognizer
                {
                    Command = new Command(async () => await OnToggleDoneAsync(captured)),
                });
                var mark = new Label
                {
                    Text = card.Done ? "✓" : string.Empty,
                    FontSize = 14,
                    TextColor = Colors.White,
                    HorizontalTextAlignment = TextAlignment.Center,
                    VerticalTextAlignment = TextAlignment.Center,
                };
                circle.Content = mark;
                action = circle;
            }
            Grid.SetColumn(action, 1);
            row1.Children.Add(action);
            body.Children.Add(row1);

            // 第二行：meta（时间 / 状态 / 奖励）+ ⋯ 菜单
            var metaRow = new Grid { ColumnDefinitions = new ColumnDefinitionCollection { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };

            var metaParts = new List<string>();
            if (!string.IsNullOrEmpty(card.DayTime)) metaParts.Add("🕑 " + card.DayTime);
            if (card.IsGoalStep) metaParts.Add("目标小项");
            if (!string.IsNullOrEmpty(card.Reward)) metaParts.Add("🎁 " + card.Reward);
            var metaLabel = new Label
            {
                Text = string.Join(" · ", metaParts),
                FontSize = 11,
                TextColor = Muted,
                LineBreakMode = LineBreakMode.WordWrap,
                VerticalOptions = LayoutOptions.Center,
            };
            metaRow.Children.Add(metaLabel);

            var moreBtn = new Button
            {
                Text = "⋯",
                FontSize = 16,
                WidthRequest = 34,
                HeightRequest = 28,
                Padding = new Thickness(0),
                CornerRadius = 14,
                BackgroundColor = Color.FromArgb("#F1EFE8"),
                TextColor = Muted,
                VerticalOptions = LayoutOptions.Center,
                IsVisible = card.IsRepeat || inOverdue || card.Done,
            };
            moreBtn.Clicked += async (_, _) => await OnMoreAsync(captured, inOverdue);
            Grid.SetColumn(moreBtn, 1);
            metaRow.Children.Add(moreBtn);
            body.Children.Add(metaRow);

            // 重复待办：进度条 + 领奖 + 达标接续按钮
            if (card.IsRepeat)
            {
                body.Children.Add(BuildProgress(card));
                if (card.Achieved)
                {
                    // 兑换那一步：达标只是攒够代币，点了「领奖」奖励才算真拿到。
                    // 没领就一直显示按钮，下次进来还在（RewardClaimedRound < Round）。
                    if (card.RewardClaimable)
                    {
                        var claimBtn = new Button
                        {
                            Text = $"🎁 领奖：{card.Reward}", FontSize = 12, HeightRequest = 32,
                            Padding = new Thickness(14, 0), CornerRadius = 16,
                            BackgroundColor = Color.FromArgb("#FAEEDA"), TextColor = Color.FromArgb("#854F0B"),
                            HorizontalOptions = LayoutOptions.Fill,
                        };
                        claimBtn.Clicked += async (_, _) => await OnClaimRewardAsync(captured);
                        body.Children.Add(claimBtn);
                    }
                    else if (card.RewardClaimed)
                    {
                        body.Children.Add(new Label
                        {
                            Text = $"🎁 已领：{card.Reward}", FontSize = 11, TextColor = Muted,
                            Margin = new Thickness(0, 2, 0, 0),
                        });
                    }

                    var contRow = new HorizontalStackLayout { Spacing = 8, Margin = new Thickness(0, 2, 0, 0) };
                    var againBtn = new Button
                    {
                        Text = "再来一轮", FontSize = 11, HeightRequest = 28, Padding = new Thickness(10, 0),
                        CornerRadius = 14, BackgroundColor = Color.FromArgb("#EAF3DE"), TextColor = Color.FromArgb("#3B6D11"),
                    };
                    againBtn.Clicked += async (_, _) => await OnContinueAsync(captured);
                    var endBtn = new Button
                    {
                        Text = "结束这次", FontSize = 11, HeightRequest = 28, Padding = new Thickness(10, 0),
                        CornerRadius = 14, BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Muted,
                    };
                    endBtn.Clicked += async (_, _) => await OnFinishAsync(captured);
                    contRow.Children.Add(againBtn);
                    contRow.Children.Add(endBtn);
                    body.Children.Add(contRow);
                }
            }

            // 拖拽源：Android 长按天然触发（项目里 QuadrantPage 已跑通的原生拖放）
            var drag = new DragGestureRecognizer();
            drag.DragStarting += (_, e) =>
            {
                try { e.Data.Properties["ideaId"] = card.Idea.Id; }
                catch { /* 平台不支持就拖不起来，不影响点 */ }
            };
            cardBorder.GestureRecognizers.Add(drag);

            cardBorder.Content = grid;
            return cardBorder;
        }

        private View BuildProgress(TodoCard card)
        {
            var wrap = new VerticalStackLayout { Spacing = 4, Margin = new Thickness(0, 2, 0, 0) };

            int target = Math.Max(1, card.ProgressTarget);
            var barGrid = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(), ColumnSpacing = 3, HeightRequest = 7 };
            for (int i = 0; i < target; i++)
                barGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

            for (int i = 0; i < target; i++)
            {
                var seg = new BoxView
                {
                    Color = i < card.ProgressDone ? (card.Achieved ? DotGreen : LinkBlue) : TrackGray,
                    CornerRadius = 2,
                    VerticalOptions = LayoutOptions.Fill,
                };
                Grid.SetColumn(seg, i);
                barGrid.Children.Add(seg);
            }
            wrap.Children.Add(barGrid);

            // 打卡明细："16✓ 17✓ 18✓" 直接显示哪几天完成
            var detail = new Label
            {
                Text = card.TodayChecksText,
                FontSize = 10,
                TextColor = Muted,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            wrap.Children.Add(detail);
            return wrap;
        }

        // ============================================================
        // 交互
        // ============================================================

        private async Task OnToggleDoneAsync(TodoCard card)
        {
            try
            {
                if (card.IsRepeat)
                {
                    // 打卡永远记在今天，不记在选中的历史日期上
                    bool nowChecked = await _todos.ToggleCheckInAsync(card.Idea.Id, card.Rule!.Round, TodoDays.Today());
                    StatusLabel.Text = nowChecked
                        ? $"打卡成功 · {card.Text}"
                        : $"已取消今天打卡 · {card.Text}";
                }
                else
                {
                    await _todos.MarkIdeaDoneAsync(card.Idea.Id, !card.Done);
                    StatusLabel.Text = card.Done ? "已取消落实" : "已落实 ✓";
                }
                await LoadAsync();
            }
            catch (Exception ex)
            {
                StatusLabel.Text = "操作失败：" + ex.Message;
            }
        }

        /// <summary>⋯ 菜单：达标 → 接续/结束/作废；逾期 → ①③④⑤；普通完成 → 取消落实/作废。</summary>
        private async Task OnMoreAsync(TodoCard card, bool inOverdue)
        {
            string? choice;
            if (card.Achieved)
            {
                choice = await DisplayActionSheet(card.Text, "取消", null,
                    "再来一轮（进度归零）", "结束这次", "放弃");
            }
            else if (inOverdue || card.Overdue)
            {
                // 逾期 5 步法：本版做 ①立刻做 ④改期 ⑤放弃（②③留下一版）
                choice = await DisplayActionSheet($"{card.Text} · {card.StatusText}", "取消", null,
                    "① 立刻做（今天补一次）", "④ 改期到今天", "⑤ 放弃");
            }
            else
            {
                choice = await DisplayActionSheet(card.Text, "取消", null, "取消落实", "作废这条");
            }

            try
            {
                switch (choice)
                {
                    case "再来一轮（进度归零）":
                        await _todos.ContinueRoundAsync(card.Idea.Id);
                        StatusLabel.Text = "已开启新一轮，进度归零，历史打卡保留。";
                        break;
                    case "结束这次":
                        await _todos.RetireAsDoneAsync(card.Idea.Id);
                        StatusLabel.Text = "已达标结束，四象限那边同步标为已落实。";
                        break;
                    case "① 立刻做（今天补一次）":
                        await _todos.ToggleCheckInAsync(card.Idea.Id, card.Rule!.Round, TodoDays.Today());
                        StatusLabel.Text = "今天补了一次卡。";
                        break;
                    case "④ 改期到今天":
                        await _todos.RescheduleAsync(card.Idea.Id, TodoDays.Today());
                        StatusLabel.Text = "窗口已挪到今天，进度保留。";
                        break;
                    case "⑤ 放弃":
                    case "作废这条":
                        await _todos.RetireAsVoidAsync(card.Idea.Id);
                        StatusLabel.Text = "已放弃（保留在库里，标为作废）。";
                        break;
                    case "取消落实":
                        await _todos.MarkIdeaDoneAsync(card.Idea.Id, false);
                        StatusLabel.Text = "已取消落实。";
                        break;
                }
                if (choice is not null && choice != "取消") await LoadAsync();
            }
            catch (Exception ex)
            {
                StatusLabel.Text = "操作失败：" + ex.Message;
            }
        }

        private async Task OnClaimRewardAsync(TodoCard card)
        {
            try
            {
                bool ok = await _todos.ClaimRewardAsync(card.Idea.Id);
                StatusLabel.Text = ok
                    ? $"已领奖：{card.Reward} · 去享受吧。"
                    : "这条本轮的奖已经领过了。";
                await LoadAsync();
            }
            catch (Exception ex) { StatusLabel.Text = "领奖失败：" + ex.Message; }
        }

        private async Task OnContinueAsync(TodoCard card)
        {
            try
            {
                await _todos.ContinueRoundAsync(card.Idea.Id);
                StatusLabel.Text = "新一轮开始，进度归零。";
                await LoadAsync();
            }
            catch (Exception ex) { StatusLabel.Text = "操作失败：" + ex.Message; }
        }

        private async Task OnFinishAsync(TodoCard card)
        {
            try
            {
                await _todos.RetireAsDoneAsync(card.Idea.Id);
                StatusLabel.Text = "已达标结束。";
                await LoadAsync();
            }
            catch (Exception ex) { StatusLabel.Text = "操作失败：" + ex.Message; }
        }

        private async void OnAddTodo(object? sender, EventArgs e)
        {
            // 带上当前选中的日期作为默认铺卡锚点（一次性待办就落在那天）
            await Shell.Current.GoToAsync($"{RecordCatalog.TodoEntryRoute}?day={_selectedDay}");
        }
    }
}
