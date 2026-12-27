using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// R33 日历/待办主界面（照手机自带日历重做，用户 2026-12-17 拍板）。
    ///
    /// 布局：上面固定月历（左右滑切月），下面可跟手拖拽的待办面板（拖手柄上下移动，
    /// 停在任意高度，盖住部分日历）。两个手势彻底分开：
    ///   - 左右滑只挂在日期格上，用 Pan 自己判"水平位移占优"才切月 —— 不再用 Swipe + Tap 抢触摸。
    ///   - 上下拖只挂在面板手柄 SheetHead 上，列表区是独立 ScrollView，两者不打架。
    ///
    /// 视图转换 ☰ 直接跳独立的「计划行动」四象限页（QuadrantPage），这里不再内嵌四象限 ——
    /// 同一批待办在两个地方两种样子，只会让人怀疑哪个才算数。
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
        private static readonly Color LinkBlue = Color.FromArgb("#185FA5");
        private static readonly Color GoalRed = Color.FromArgb("#A32D2D");
        private static readonly Color BlueBar = Color.FromArgb("#6B9AD2");
        private static readonly Color RedBar = Color.FromArgb("#C25E5E");
        private static readonly Color TrackGray = Color.FromArgb("#E6E3DA");
        private static readonly Color DotGreen = Color.FromArgb("#4A8F3C");
        // 截止提醒四档色（用户 2026-12-17 拍板）：红/橙/黄/绿
        private static readonly Color DueOverdue = Color.FromArgb("#A32D2D");
        private static readonly Color DueToday = Color.FromArgb("#C8791A");
        private static readonly Color DueSoon = Color.FromArgb("#B5892F");
        private static readonly Color DueLater = Color.FromArgb("#4A8F3C");

        // 面板露出高度（收起态）：手柄 + 标题 + 一点点卡片，够看出"下面有待办"
        private const double SheetPeek = 150;
        // 切月的手势阈值：水平位移超过它、且明显大于垂直位移才算切月
        private const double SwipeThreshold = 45;
        // 拖面板的跟手增益（用户 2026-12-17："划着太慢，要上端跟着手指走"）。
        // 1.0 = 严格按手指位移；调大 = 面板跑得比手指快一点。嫌快/嫌慢改这一个数即可。
        private const double SheetDragGain = 1.35;

        private readonly TodoService _todos;
        private DateTime _cursorMonth;          // 当前显示的月份（1 号）
        private string _selectedDay = string.Empty;
        private HashSet<string> _pendingDays = new();
        private bool _loading;

        // 面板拖拽状态
        private double _sheetMaxY;              // 收起态 TranslationY（= 舞台高 - SheetPeek）
        private double _sheetGrabY;             // 手指按下时面板的 TranslationY
        private bool _sheetLaidOut;
#if ANDROID
        private float _dragRawStartY;           // 按下时的屏幕原始 Y（RawY，不受 TranslationY 影响）
        private bool _dragActive;
#endif

        // 切月手势状态（每个日期格各有一套，用字典按 sender 存起点，避免多指串味）
        private readonly Dictionary<View, double> _panStartX = new();
        private readonly HashSet<View> _panHandled = new();

        public CalendarTodoPage(TodoService todos)
        {
            InitializeComponent();
            _todos = todos;

            var today = TodoDays.Parse(TodoDays.Today());
            _cursorMonth = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            _selectedDay = TodoDays.Today();

            BuildWeekHeader();
            AttachSheetDrag();

            // 舞台高度出来后定位面板（构造时 Height=0，必须等布局）
            Stage.SizeChanged += (_, _) => InitSheetPosition();
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            InitSheetPosition();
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

        // ============================================================
        // 面板拖拽（跟手，停在任意高度）
        // ============================================================

        private void InitSheetPosition()
        {
            if (_sheetLaidOut || Stage.Height <= 0) return;
            _sheetMaxY = Math.Max(0, Stage.Height - SheetPeek);
            Sheet.TranslationY = _sheetMaxY;   // 初始收起：只露出手柄 + 标题
            _sheetLaidOut = true;
        }

        private void AttachSheetDrag()
        {
#if ANDROID
            // Android 必须用原生触摸 + RawY（屏幕绝对坐标）拖拽，不能用 PanGestureRecognizer：
            // Pan 报的是「相对接收视图的坐标」，而 Sheet 本身正被 TranslationY 平移 ——
            // Android 会把手指坐标反变换回未平移的视图坐标系，面板一跟着走、测到的位移就变小，
            // 形成「越跟手 → 测到越少 → 顿一下」的反馈回路，表现就是发涩 / 忽快忽慢 / 疯狂闪动。
            // RawY 是屏幕坐标，不受视图平移影响；按下时记一次基准，每帧绝对映射 = 面板上端严格跟手。
            // 只挂手柄区（SheetHead）：列表区是独立 ScrollView，各自收自己的触摸，不打架。
            SheetHead.HandlerChanged += (_, _) => HookAndroidSheetDrag();
            HookAndroidSheetDrag();
#else
            // 非 Android（Windows 鼠标）：没有平移坐标系问题，继续用 Pan。
            var pan = new PanGestureRecognizer();
            pan.PanUpdated += (_, e) =>
            {
                switch (e.StatusType)
                {
                    case GestureStatus.Started:
                        _sheetGrabY = Sheet.TranslationY;
                        break;
                    case GestureStatus.Running:
                        double y = _sheetGrabY + e.TotalY * SheetDragGain;
                        Sheet.TranslationY = Math.Clamp(y, 0, _sheetMaxY);
                        break;
                }
            };
            SheetHead.GestureRecognizers.Add(pan);
#endif
        }

#if ANDROID
        private void HookAndroidSheetDrag()
        {
            if (SheetHead.Handler?.PlatformView is global::Android.Views.View view)
                view.SetOnTouchListener(new SheetDragTouchListener(this));
        }

        private sealed class SheetDragTouchListener : Java.Lang.Object, global::Android.Views.View.IOnTouchListener
        {
            private readonly CalendarTodoPage _page;
            public SheetDragTouchListener(CalendarTodoPage page) => _page = page;

            public bool OnTouch(global::Android.Views.View? v, global::Android.Views.MotionEvent? e)
                => e is not null && _page.HandleSheetTouch(e);
        }

        private bool HandleSheetTouch(global::Android.Views.MotionEvent e)
        {
            switch (e.ActionMasked)
            {
                case global::Android.Views.MotionEventActions.Down:
                    _sheetGrabY = Sheet.TranslationY;
                    _dragRawStartY = e.RawY;
                    _dragActive = true;
                    return true;
                case global::Android.Views.MotionEventActions.Move:
                    if (_dragActive)
                    {
                        double density = Microsoft.Maui.Devices.DeviceDisplay.Current.MainDisplayInfo.Density;
                        double dy = (e.RawY - _dragRawStartY) / density;
                        Sheet.TranslationY = Math.Clamp(_sheetGrabY + dy, 0, _sheetMaxY);
                    }
                    return true;
                case global::Android.Views.MotionEventActions.Up:
                case global::Android.Views.MotionEventActions.Cancel:
                    _dragActive = false;
                    return true;
            }
            return true;
        }
#endif

        // ============================================================
        // 切月手势（Pan 自己判方向，不用 Swipe）
        // ============================================================

        /// <summary>
        /// 左右滑挂在每个日期格上：MAUI 里子 View 会先消费触摸，滑不到父容器，
        /// 所以不能只挂 MonthGrid。Pan 靠 TotalX/TotalY 自己判方向，只有水平占优才切月。
        /// </summary>
        private void AttachMonthPan(View view)
        {
            var pan = new PanGestureRecognizer();
            pan.PanUpdated += (_, e) =>
            {
                switch (e.StatusType)
                {
                    case GestureStatus.Started:
                        _panStartX[view] = 0;
                        _panHandled.Remove(view);
                        break;

                    case GestureStatus.Running:
                    case GestureStatus.Completed:
                        if (_panHandled.Contains(view)) return;
                        if (Math.Abs(e.TotalX) < SwipeThreshold) return;
                        // 水平位移要明显大于垂直位移，避免斜着点日期被当成切月
                        if (Math.Abs(e.TotalX) < Math.Abs(e.TotalY) * 1.4) return;
                        _panHandled.Add(view);
                        OnSwipeMonth(e.TotalX < 0 ? 1 : -1);
                        break;

                    case GestureStatus.Canceled:
                        _panHandled.Remove(view);
                        break;
                }
            };
            view.GestureRecognizers.Add(pan);
        }

        private async void OnSwipeMonth(int delta)
        {
            _cursorMonth = _cursorMonth.AddMonths(delta);
            // 先改标题：加载被 _loading 吞掉时也能立刻看到月份变了
            MonthTitle.Text = $"{_cursorMonth.Year}年{_cursorMonth.Month}月";
            WeekLabel.Text = $"第{LunarCalendar.WeekOfYear(_cursorMonth)}周";
            await LoadAsync();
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
                WeekLabel.Text = $"第{LunarCalendar.WeekOfYear(_cursorMonth)}周";
                RenderMonth(days);
                await RenderSelectedDayAsync();
                await RenderDueRemindersAsync();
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
            string captured = key;
            var cellDate = TodoDays.Parse(key);
            var date = new DateTime(cellDate.Year, cellDate.Month, cellDate.Day);

            // 今天的数字外面套绿色实心圆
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
            // 切月 Pan 也挂格子：父 Grid 收不到被格子消费的触摸。
            AttachMonthPan(frame);
            frame.Content = stack;
            return frame;
        }

        private async void OnDayTapped(string key)
        {
            _selectedDay = key;
            var d = TodoDays.Parse(key);
            if (d.Year != _cursorMonth.Year || d.Month != _cursorMonth.Month)
                _cursorMonth = new DateTime(d.Year, d.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            await LoadAsync();
        }

        // ============================================================
        // 导航
        // ============================================================

        private async void OnBack(object? sender, EventArgs e)
        {
            if (Shell.Current is not null && Shell.Current.Navigation.NavigationStack.Count > 1)
                await Shell.Current.GoToAsync("..");
        }

        private async void OnTopMore(object? sender, EventArgs e)
        {
            string? choice = await DisplayActionSheet("日历", "取消", null, "回到今天");
            if (choice != "回到今天") return;
            var t = TodoDays.Parse(TodoDays.Today());
            _cursorMonth = new DateTime(t.Year, t.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            _selectedDay = TodoDays.Today();
            await LoadAsync();
        }

        private async void OnToggleView(object? sender, EventArgs e)
        {
            await Shell.Current.GoToAsync(RecordCatalog.QuadrantRoute);
        }

        private async void OnAddTodo(object? sender, EventArgs e)
        {
            await Shell.Current.GoToAsync($"{RecordCatalog.TodoEntryRoute}?day={Uri.EscapeDataString(_selectedDay)}");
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

            DaySectionTitle.Text = (_selectedDay == TodoDays.Today() ? "今日待办" : "当日待办");
            DayEmpty.IsVisible = cards.Count == 0;
            foreach (var card in cards)
                DayCardList.Children.Add(BuildCard(card));
        }

        /// <summary>
        /// 截止提醒区：所有设了截止日期、还没收口的待办，四档紧急度现算、从高到低排。
        /// 跟"选中哪天"无关 —— 这是集中看"哪些要到了"的地方，跟上面的当日待办互补。
        /// </summary>
        private async Task RenderDueRemindersAsync()
        {
            DueList.Children.Clear();
            var reminders = await _todos.GetDueRemindersAsync();
            DueCountLabel.Text = reminders.Count > 0 ? $"{reminders.Count} 条" : string.Empty;
            DueEmpty.IsVisible = reminders.Count == 0;
            foreach (var r in reminders)
                DueList.Children.Add(BuildDueCard(r));
        }

        private View BuildDueCard(DueReminder r)
        {
            Color accent = r.Urgency switch
            {
                DueUrgency.Overdue => DueOverdue,
                DueUrgency.Today => DueToday,
                DueUrgency.Soon => DueSoon,
                _ => DueLater,
            };
            string dot = r.Urgency switch
            {
                DueUrgency.Overdue => "🔴",
                DueUrgency.Today => "🟠",
                DueUrgency.Soon => "🟡",
                _ => "🟢",
            };

            var cardBorder = new Border
            {
                BackgroundColor = Color.FromArgb("#F7F6F1"),
                Stroke = r.Urgency == DueUrgency.Overdue ? Color.FromArgb("#E7C9C9") : Color.FromArgb("#EFEDE5"),
                StrokeThickness = 1,
                Padding = new Thickness(12, 9),
            };
            cardBorder.StrokeShape = new RoundRectangle { CornerRadius = 10 };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(18),                 // 色点
                    new ColumnDefinition(GridLength.Star),    // 正文 + 副行
                    new ColumnDefinition(GridLength.Auto),    // 距到期
                },
                ColumnSpacing = 8,
            };

            var dotLabel = new Label { Text = dot, FontSize = 12, VerticalOptions = LayoutOptions.Center };
            Grid.SetColumn(dotLabel, 0);
            grid.Children.Add(dotLabel);

            var stack = new VerticalStackLayout { Spacing = 3 };
            var captured = r;
            var text = new Label
            {
                Text = r.Idea.Text,
                FontSize = 13,
                TextColor = r.Idea.Done ? Muted : Ink,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            text.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await OnOpenDetailAsync(captured.Idea.Id)),
            });
            stack.Children.Add(text);
            stack.Children.Add(new Label
            {
                Text = $"截止 {r.DueKey}",
                FontSize = 10,
                TextColor = Muted,
            });
            Grid.SetColumn(stack, 1);
            grid.Children.Add(stack);

            var badge = new Label
            {
                Text = r.StatusText,
                FontSize = 11,
                TextColor = accent,
                FontAttributes = FontAttributes.Bold,
                VerticalOptions = LayoutOptions.Center,
                HorizontalTextAlignment = TextAlignment.End,
            };
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            // 详情入口也铺整卡（除正文外），点 badge / 空白处都能进
            cardBorder.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await OnOpenDetailAsync(captured.Idea.Id)),
            });

            cardBorder.Content = grid;
            return cardBorder;
        }

        private View BuildCard(TodoCard card)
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

            // 第一行：正文（点它进详情）+ 完成/打卡按钮
            var row1 = new Grid { ColumnDefinitions = new ColumnDefinitionCollection { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };

            var captured = card;
            var text = new Label
            {
                // 5 步法②缩小过：卡面显示最小版（执行门槛更低），原文进详情页，没被覆盖。
                Text = card.HasShrunk ? card.ShrunkText : card.Text,
                FontSize = 14,
                TextColor = card.Done ? Muted : Ink,
                TextDecorations = card.Done ? TextDecorations.Strikethrough : TextDecorations.None,
                LineBreakMode = LineBreakMode.WordWrap,
                VerticalOptions = LayoutOptions.Center,
            };
            // 点正文进详情页（用户 2026-12-17 拍板：详情跳独立页，不是弹层）
            text.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await OnOpenDetailAsync(captured)),
            });
            row1.Children.Add(text);

            View action;
            if (card.IsRepeat)
            {
                // 只有系统今天能打卡（用户 2026-12-17 拍板：翻到昨天/明天都不能打，
                // 未来打了是自欺、过去补卡也没必要）。非今天的卡按钮置灰只读，
                // 历史打卡状态仍显示（✓ 已打卡），但不能再改。
                bool canCheck = string.IsNullOrEmpty(captured.CardDay)
                    || captured.CardDay == TodoDays.Today();
                var checkBtn = new Button
                {
                    Text = !canCheck
                        ? (card.CheckedOnDay ? "✓ 已打卡" : "今天才能打")
                        : (card.CheckedOnDay ? "✓ 已打卡" : "打卡"),
                    FontSize = 12,
                    HeightRequest = 30,
                    Padding = new Thickness(10, 0),
                    CornerRadius = 15,
                    BackgroundColor = !canCheck
                        ? Color.FromArgb("#EDEBE4")
                        : (card.CheckedOnDay ? DotGreen : LinkBlue),
                    TextColor = !canCheck ? Muted : Colors.White,
                    IsEnabled = canCheck,
                    VerticalOptions = LayoutOptions.Center,
                };
                checkBtn.Clicked += async (_, _) => await OnToggleDoneAsync(captured);
                action = checkBtn;
            }
            else
            {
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

            // 第二行：meta（时间 / 状态 / 延期 / 奖励）+ ⋯ 菜单
            var metaRow = new Grid { ColumnDefinitions = new ColumnDefinitionCollection { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };

            var metaParts = new List<string>();
            if (card.IsTodayPick) metaParts.Add("⚡ 今天做");
            if (!string.IsNullOrEmpty(card.DayTime)) metaParts.Add("🕑 " + card.DayTime);
            if (card.IsGoalStep) metaParts.Add("目标小项");
            if (card.HasShrunk) metaParts.Add("↘ 已缩小");
            if (card.OverdueDays > 0) metaParts.Add($"⚠ 延期 {card.OverdueDays} 天 · 原定 {card.DueLabel}");
            if (!string.IsNullOrEmpty(card.Reward)) metaParts.Add("🎁 " + card.Reward);
            var metaLabel = new Label
            {
                Text = string.Join(" · ", metaParts),
                FontSize = 11,
                TextColor = card.OverdueDays > 0 ? GoalRed : Muted,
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
                IsVisible = card.IsRepeat || card.OverdueDays > 0 || card.Done,
            };
            moreBtn.Clicked += async (_, _) => await OnMoreAsync(captured);
            Grid.SetColumn(moreBtn, 1);
            metaRow.Children.Add(moreBtn);
            body.Children.Add(metaRow);

            // 重复待办：进度条 + 领奖 + 达标接续按钮
            if (card.IsRepeat)
                body.Children.Add(BuildProgress(card));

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

        private async Task OnOpenDetailAsync(TodoCard card)
            => await OnOpenDetailAsync(card.Idea.Id);

        private async Task OnOpenDetailAsync(string ideaId)
        {
            await Shell.Current.GoToAsync(
                $"{RecordCatalog.TodoDetailRoute}?id={Uri.EscapeDataString(ideaId)}");
        }

        private async Task OnToggleDoneAsync(TodoCard card)
        {
            try
            {
                if (card.IsRepeat)
                {
                    // 只有系统今天能打卡（用户 2026-12-17 拍板）。卡片按钮已置灰，
                    // 这里再挡一道：防止详情等其他入口带着非今天的 CardDay 绕过来写库。
                    string day = string.IsNullOrEmpty(card.CardDay) ? TodoDays.Today() : card.CardDay;
                    if (day != TodoDays.Today())
                    {
                        StatusLabel.Text = "只能给今天打卡，过去和未来都不算。";
                        return;
                    }
                    bool nowChecked = await _todos.ToggleCheckInAsync(card.Idea.Id, card.Rule!.Round, day);
                    StatusLabel.Text = nowChecked
                        ? $"打卡成功 · {card.Text}"
                        : $"已取消打卡 · {card.Text}";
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
        private async Task OnMoreAsync(TodoCard card)
        {
            string? choice;
            if (card.Achieved)
            {
                choice = await DisplayActionSheet(card.Text, "取消", null,
                    "再来一轮（进度归零）", "结束这次", "放弃");
            }
            else if (card.OverdueDays > 0)
            {
                // 一次性延期没有"打卡补次数"这回事；打卡类④是"再给一次机会"（按剩余次数延长截止日）
                choice = card.IsRepeat
                    ? await DisplayActionSheet($"{card.Text} · {card.StatusText}", "取消", null,
                        "① 今天补一次", "④ 再给一次机会（延长截止日）", "⑤ 放弃")
                    : await DisplayActionSheet($"{card.Text} · {card.StatusText}", "取消", null,
                        "④ 改期到今天", "⑤ 放弃");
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
                    case "① 今天补一次":
                        await _todos.ToggleCheckInAsync(card.Idea.Id, card.Rule!.Round, TodoDays.Today());
                        StatusLabel.Text = "今天补了一次卡。";
                        break;
                    case "④ 改期到今天":
                        await _todos.RescheduleAsync(card.Idea.Id, TodoDays.Today());
                        StatusLabel.Text = "截止日已改到今天，进度保留。";
                        break;
                    case "④ 再给一次机会（延长截止日）":
                        await _todos.RescheduleAsync(card.Idea.Id, TodoDays.Today());
                        StatusLabel.Text = "已按还差几次延长截止日，历史打卡全保留。";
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
    }
}
