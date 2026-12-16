using PersonalHub.Client.Data;
using Personalhub;

namespace PersonalHub.Client.Services
{
    /// <summary>分类构成（金额单位：分）。</summary>
    public sealed record CategorySliceDto(
        int CategoryId, string Name, string Icon,
        long AmountCents, double Ratio, int Count,
        long PrevAmountCents, double DeltaRatio, bool HasPrev);

    /// <summary>支付方式构成（金额单位：分）。</summary>
    public sealed record PayMethodSliceDto(string Name, long AmountCents, double Ratio, int Count);

    /// <summary>一页统计所需的全部数据（金额单位：分）。</summary>
    public sealed record StructureDto(
        string Period,
        long RangeStart, long RangeEnd,
        long ExpenseCents, long IncomeCents, int ExpenseCount, long DailyAvgCents,
        long PrevExpenseCents, double DeltaRatio, bool HasPrev,
        long PrevRangeStart, long PrevRangeEnd, long GeneratedAt,
        IReadOnlyList<CategorySliceDto> Categories,
        IReadOnlyList<PayMethodSliceDto> PayMethods);

    /// <summary>
    /// 一次取数的结果。
    /// <list type="bullet">
    /// <item><see cref="IsStale"/> = true：上次的内存缓存（当前没连上服务端，本地也没有足够数据）。</item>
    /// <item><see cref="IsLocalEstimate"/> = true：用本地 30 天镜像现算的估算，口径与服务端不完全一致。</item>
    /// </list>
    /// </summary>
    public sealed record StatsFetch(StructureDto? Data, string? Error, bool IsStale, bool IsLocalEstimate = false);

    /// <summary>
    /// 统计页的数据来源。
    ///
    /// 取数策略（联网优先，离线降级）：
    ///  1. **只传档位，不传时间区间**。区间由服务端算并回传，否则手机和网页各算一遍，
    ///     迟早出现"手机说本月 3200、网页说 3100"，而且两边都能自圆其说。
    ///  2. **联网时**：服务端算权威结果，按档位缓存到内存（随进程消失）。
    ///  3. **断网时降级**：本地镜像有最近 30 天的记录，用它现算一份估算给页面看——
    ///     但明确打上 <see cref="StatsFetch.IsLocalEstimate"/> 让 UI 标注"离线估算"，绝不冒充服务端精确值。
    ///     本地镜像只有 30 天，所以"今日/本周/本月"能算准，"本年"必然缺数据 → 降级成近 30 天并说明。
    ///     注意：本地估算与服务端口径允许不一致，这是刻意接受的代价（离线可用性 > 离线精确性）。
    ///  4. **失败不抛异常**。统计页失败就退化成估算/缓存/空态，不应该让页面崩。
    /// </summary>
    public sealed class StatsService
    {
        private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(8);
        private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);
        private const int MirrorWindowDays = 30;

        private readonly ServerConnection _conn;
        private readonly LocalRecordStore<LocalRecord> _records;
        private readonly Dictionary<string, (StructureDto Data, DateTime At)> _cache = new();
        private readonly SemaphoreSlim _gate = new(1, 1);

        public StatsService(ServerConnection conn, LocalRecordStore<LocalRecord> records)
        {
            _conn = conn;
            _records = records;
        }

        public async Task<StatsFetch> GetAsync(string period, bool force = false, CancellationToken ct = default)
        {
            // 同一时刻只允许一个请求：切档位连点时，后面的会等前一个结束再判断缓存
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!force && _cache.TryGetValue(period, out var hit) &&
                    DateTime.UtcNow - hit.At < CacheTtl)
                {
                    return new StatsFetch(hit.Data, null, false);
                }

                // force 只表示"用户手动刷新"，顺带允许重新扫描一次地址；
                // 平时切档位不该每次都重扫局域网，那会把 0.1 秒的操作变成 2 秒。
                bool ok = await _conn.EnsureAsync().ConfigureAwait(false);
                if (!ok && force) ok = await _conn.EnsureAsync(force: true).ConfigureAwait(false);
                if (!ok)
                {
                    return await OfflineAsync(period, "连不上服务端", ct).ConfigureAwait(false);
                }

                var r = await _conn.NewAnalysisClient()
                    .GetSpendingStructureAsync(
                        new StructureRequest { Period = period },
                        deadline: DateTime.UtcNow.Add(CallTimeout),
                        cancellationToken: ct)
                    .ConfigureAwait(false);

                var dto = new StructureDto(
                    r.Period,
                    r.RangeStart, r.RangeEnd,
                    r.ExpenseCents, r.IncomeCents, r.ExpenseCount, r.DailyAvgCents,
                    r.PrevExpenseCents, r.DeltaRatio, r.HasPrev,
                    r.PrevRangeStart, r.PrevRangeEnd, r.GeneratedAt,
                    r.Categories.Select(c => new CategorySliceDto(
                        c.CategoryId, c.Name, c.Icon, c.AmountCents, c.Ratio, c.Count,
                        c.PrevAmountCents, c.DeltaRatio, c.HasPrev)).ToList(),
                    r.PayMethods.Select(p => new PayMethodSliceDto(
                        p.Name, p.AmountCents, p.Ratio, p.Count)).ToList());

                _cache[period] = (dto, DateTime.UtcNow);
                return new StatsFetch(dto, null, false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return await OfflineAsync(period, ex.Message, ct).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// 断网/失败时的降级取数：先试本地 30 天镜像现算一份估算；
        /// 本地也没有记录时，再退回内存缓存（上次服务端结果）；都没有就是空。
        /// </summary>
        private async Task<StatsFetch> OfflineAsync(string period, string error, CancellationToken ct)
        {
            var estimate = await BuildLocalEstimateAsync(period, ct).ConfigureAwait(false);
            if (estimate is not null)
            {
                return new StatsFetch(estimate, error, false, IsLocalEstimate: true);
            }

            return _cache.TryGetValue(period, out var hit)
                ? new StatsFetch(hit.Data, error, true)
                : new StatsFetch(null, error, false);
        }

        /// <summary>
        /// 用本地镜像现算一份结构。返回 null 表示本地一条都没有（此时该退回缓存）。
        ///
        /// 口径说明（与服务端刻意允许不一致）：
        /// - 时间区间本地算；"今日/本周/本月"用镜像里的记录算得准；
        /// - "本年"跨度远超 30 天镜像，强行显示会严重偏小 → 改算"近 30 天"，并在 Range 里写清楚；
        /// - 环比需要上期数据，镜像没有 → HasPrev=false，不显示环比数字；
        /// - 金额单位与服务端一致（分）。
        /// </summary>
        private async Task<StructureDto?> BuildLocalEstimateAsync(string period, CancellationToken ct)
        {
            (long from, long to) = period switch
            {
                "today" => Period.Today(),
                "week" => Period.ThisWeek(),
                "month" => Period.ThisMonth(),
                _ => Period.LastDays(MirrorWindowDays),   // year：降成近 30 天
            };
            bool degradedYear = period == "year";

            var rows = (await _records.GetByRangeAsync(from, to).ConfigureAwait(false))
                .Where(r => !r.Deleted)
                .ToList();
            if (rows.Count == 0) return null;

            long ToCents(double amount) => (long)Math.Round(amount * 100, MidpointRounding.AwayFromZero);

            long expense = rows.Where(r => r.Direction == 0).Sum(r => ToCents(r.Amount));
            long income = rows.Where(r => r.Direction == 1).Sum(r => ToCents(r.Amount));
            int expenseCount = rows.Count(r => r.Direction == 0);

            // 日均按区间覆盖天数算（from/to 是 Unix 毫秒，一天 = 86400000 ms）
            int days = (int)Math.Max(1, (to - from) / 86_400_000L);
            long dailyAvg = days > 0 ? expense / days : 0;

            // 分类构成（金额分）
            var cats = LocalCacheService.FallbackCategories.ToDictionary(c => c.Id);
            var categories = rows.Where(r => r.Direction == 0 && r.Amount > 0)
                .GroupBy(r => r.CategoryId)
                .Select(g =>
                {
                    long amt = g.Sum(r => ToCents(r.Amount));
                    cats.TryGetValue(g.Key, out var meta);
                    return new CategorySliceDto(
                        g.Key, meta?.Name ?? "未分类", meta?.Icon ?? string.Empty,
                        amt, expense > 0 ? amt / (double)expense : 0, g.Count(),
                        0, 0, false);
                })
                .OrderByDescending(c => c.AmountCents)
                .ToList();

            // 支付方式构成
            var payMethods = rows.Where(r => r.Direction == 0 && r.Amount > 0 && !string.IsNullOrWhiteSpace(r.PayMethod))
                .GroupBy(r => r.PayMethod)
                .Select(g =>
                {
                    long amt = g.Sum(r => ToCents(r.Amount));
                    return new PayMethodSliceDto(
                        g.Key, amt, expense > 0 ? amt / (double)expense : 0, g.Count());
                })
                .OrderByDescending(p => p.AmountCents)
                .ToList();

            string label = degradedYear ? "近30天" : period;
            return new StructureDto(
                label, from, to,
                expense, income, expenseCount, dailyAvg,
                0, 0, false, 0, 0,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                categories, payMethods);
        }

        /// <summary>服务端地址（用于在页面上显示"数据来自哪台机器"）。</summary>
        public string? Address => _conn.Address;
    }
}
