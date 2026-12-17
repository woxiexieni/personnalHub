using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Personalhub;
using personalHub.Server.Analysis;
using personalHub.Server.Data;

namespace PersonalHub.Server.Pages.Records
{
    /// <summary>
    /// 账单列表：区间 / 方向 / 分类 / 关键字筛选 + 分页，可软删。
    ///
    /// 这里是「改错」的主入口 —— 复利闭环的第 2 步（数据可信）靠它兜底，
    /// 所以有两点不能省：已删记录能查出来（否则误删无从恢复）、
    /// 每条都能直接跳到编辑页。
    /// </summary>
    public class IndexModel : PageModel
    {
        private const int PageSize = 50;

        private readonly RecordStore _store;
        private readonly CategoryStore _categories;

        public IndexModel(RecordStore store, CategoryStore categories)
        {
            _store = store;
            _categories = categories;
        }

        [BindProperty(SupportsGet = true)] public string? From { get; set; }
        [BindProperty(SupportsGet = true)] public string? To { get; set; }
        [BindProperty(SupportsGet = true)] public int Direction { get; set; } = -1;
        [BindProperty(SupportsGet = true)] public int CategoryId { get; set; } = -1;
        [BindProperty(SupportsGet = true)] public string? Q { get; set; }
        [BindProperty(SupportsGet = true)] public bool Deleted { get; set; }
        [BindProperty(SupportsGet = true)] public int PageNumber { get; set; } = 1;

        public IReadOnlyList<CategoryRow> Categories { get; private set; } = Array.Empty<CategoryRow>();
        public IReadOnlyList<Record> Items { get; private set; } = Array.Empty<Record>();
        public int Total { get; private set; }
        public int TotalPages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));

        /// <summary>
        /// 区间汇总：只按 from/to 统计（排除软删），与上方方向/分类/关键字筛选无关。
        /// 列表回答"这段时间的账在哪"，汇总回答"这段时间花了多少"——两块口径分开，互不干扰。
        /// </summary>
        public StructureResult Summary { get; private set; } = default!;
        public string RangeLabel { get; private set; } = string.Empty;
        public IReadOnlyList<QuickRange> QuickRanges { get; private set; } = Array.Empty<QuickRange>();

        public sealed record QuickRange(string Label, string From, string To);

        public string CategoryName(int id)
            => Categories.FirstOrDefault(c => c.Id == id)?.Name ?? "未分类";

        public void OnGet()
        {
            var now = DateTimeOffset.UtcNow;

            // 默认看最近 30 天：既能覆盖"前几天记错了"，又不会一上来就把几年的数据全倒出来
            long from = Fmt.ParseLocal(From, dateOnly: true);
            long to = Fmt.ParseLocal(To, dateOnly: true);

            if (from == 0) from = Period.StartOfDay(now).AddDays(-29).ToUnixTimeMilliseconds();
            if (to == 0) to = Period.StartOfDay(now).AddDays(1).ToUnixTimeMilliseconds();
            else to = to + 86_400_000L;   // date 输入是"那一天"，查询要含当天 → 右端 +1 天

            if (to <= from) to = from + 86_400_000L;

            From = Fmt.ToDateInput(from);
            To = Fmt.ToDateInput(to - 1);   // 回显成"含当天"的那一天

            Categories = _categories.All();
            var catMap = Categories.ToDictionary(c => c.Id, c => (c.Name, c.Icon ?? string.Empty));
            (string Name, string Icon) Lookup(int id)
                => catMap.TryGetValue(id, out var c) ? c : ("未分类", string.Empty);

            // 区间汇总：覆盖整个 from/to，排除软删。刻意不传方向/分类筛选——
            // 汇总始终是"这段时间总共花了多少"，不管列表此刻筛成什么样。
            // 上一周期传空，避免在没有"同期"概念的自定义区间上显示误导性的环比。
            var rangeRows = _store.ListRows(from, to);
            int spanDays = Math.Max(1, (int)Math.Round((to - from) / 86_400_000.0));
            var pseudoRange = new PeriodRange(PeriodKind.Month, from, to, 0, 0, spanDays);
            Summary = SpendingAnalyzer.BuildStructure(
                rangeRows, Array.Empty<RecordRow>(), pseudoRange, Lookup);
            RangeLabel = $"{Fmt.Date(from)} ~ {Fmt.Date(to - 1)}";
            QuickRanges = BuildQuickRanges(now);

            var result = _store.Search(from, to, Direction, CategoryId, Q, Deleted, Math.Max(1, PageNumber), PageSize);

            Items = result.Items;
            Total = result.Total;
        }

        /// <summary>
        /// 快捷区间：今天 / 本月 / 上月 / 近30天 / 今年。
        /// 生成的日期直接填进 from/to，走同一套解析逻辑，口径完全对齐。
        /// </summary>
        private static IReadOnlyList<QuickRange> BuildQuickRanges(DateTimeOffset now)
        {
            var local = now.ToOffset(Period.Cst);
            var dayStart = new DateTimeOffset(local.Year, local.Month, local.Day, 0, 0, 0, Period.Cst);

            long Ms(DateTimeOffset d) => d.ToUnixTimeMilliseconds();
            string Date(long ms) => Fmt.ToDateInput(ms);

            var todayFrom = dayStart;
            var monthFrom = new DateTimeOffset(local.Year, local.Month, 1, 0, 0, 0, Period.Cst);
            var lastMonthFrom = monthFrom.AddMonths(-1);
            var yearFrom = new DateTimeOffset(local.Year, 1, 1, 0, 0, 0, Period.Cst);
            var last30From = dayStart.AddDays(-29);

            // to 是左闭右开的右端，填给 date 输入框要回退一天才是"含当天"
            string End(long toExclusive) => Date(toExclusive - 1);
            long tomorrow = Ms(dayStart.AddDays(1));

            return new[]
            {
                new QuickRange("今天", Date(Ms(todayFrom)), End(tomorrow)),
                new QuickRange("本月", Date(Ms(monthFrom)), End(tomorrow)),
                new QuickRange("上月", Date(Ms(lastMonthFrom)), End(Ms(monthFrom))),
                new QuickRange("近30天", Date(Ms(last30From)), End(tomorrow)),
                new QuickRange("今年", Date(Ms(yearFrom)), End(tomorrow)),
            };
        }

        /// <summary>软删（不物理删，随时能从"显示已删除"里找回来）。</summary>
        public IActionResult OnPostDelete(string id, string? returnUrl)
        {
            if (!string.IsNullOrEmpty(id))
            {
                var r = _store.SoftDelete(id);
                if (!r.Ok && r.Error != null) TempData["Err"] = r.Error;
                else TempData["Ok"] = "已删除（软删，勾选「显示已删除」还能看到）";
            }

            return Redirect(string.IsNullOrEmpty(returnUrl) ? "/records" : returnUrl);
        }

        /// <summary>分页链接：保留当前所有筛选条件，只换页码。</summary>
        public string PageUrl(int page)
        {
            var parts = new List<string>
            {
                "from=" + Uri.EscapeDataString(From ?? string.Empty),
                "to=" + Uri.EscapeDataString(To ?? string.Empty),
                "direction=" + Direction,
                "categoryId=" + CategoryId,
                "pageNumber=" + page,
            };
            if (!string.IsNullOrWhiteSpace(Q)) parts.Add("q=" + Uri.EscapeDataString(Q));
            if (Deleted) parts.Add("deleted=true");
            return "/records?" + string.Join("&", parts);
        }
    }
}
