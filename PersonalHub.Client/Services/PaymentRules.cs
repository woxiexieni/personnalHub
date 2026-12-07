using System.Text.Json;
using System.Text.RegularExpressions;
using PersonalHub.Client.common.SysSet;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 一条「人工教过一次」的支付通知规则（R28，纯本地）。
    ///
    /// 为什么不是让用户填关键词：通知原文长什么样，人在设置页里是想不起来的。
    /// 所以规则从原文里学 —— 把数字全部挖掉，剩下的固定骨架就是模板；
    /// 下次来一条文案相同、金额不同的通知，照样能认。
    ///
    /// 铁律（同 wallet_probes / pending_pays）：纯本地、不上传、不打日志、
    /// 不进同步四件套。服务端保持无状态，规则也只在这台手机上生效。
    /// </summary>
    public sealed class PaymentRule
    {
        public string Id { get; set; } = string.Empty;

        /// <summary>"alipay" / "wechat"。</summary>
        public string Source { get; set; } = string.Empty;

        /// <summary>标题+正文挖掉所有数字后的骨架。</summary>
        public string Skeleton { get; set; } = string.Empty;

        /// <summary>取第几个金额（0 起）。通知里常有第二个金额（"领6元话费券"）。</summary>
        public int AmountIndex { get; set; }

        /// <summary>0 支出 / 1 收入。</summary>
        public int Direction { get; set; }

        public bool Enabled { get; set; } = true;

        /// <summary>学习时的原文（截 120 字），设置页里给人看是哪条通知。</summary>
        public string Sample { get; set; } = string.Empty;

        public long CreatedAt { get; set; }
    }

    /// <summary>规则库的读写与匹配。所有公开方法都加锁 —— 监听服务在后台线程调 TryMatch，设置页在 UI 线程写。</summary>
    public static class PaymentRules
    {
        private const string StoreKey = SysConfigParam.Keys.PaymentRules;

        private static readonly object Gate = new();
        private static List<PaymentRule>? _cache;

        private static readonly string[] IncomeKeys =
            { "收款", "收入", "进账", "入账", "到账", "收到" };

        /// <summary>所有数字（含千分位、小数）→ 一个星号。骨架化的唯一依据。</summary>
        private static readonly Regex NumberRegex = new(
            @"[0-9][0-9,]*(?:\.[0-9]{1,2})?", RegexOptions.Compiled);

        /// <summary>金额必须带 ¥/￥ 前缀或"元"后缀 —— 与 PaymentCapture.cs:64 完全同一口径。</summary>
        private static readonly Regex AmountRegex = new(
            @"[¥￥]\s*(?<a>[0-9][0-9,]*(?:\.[0-9]{1,2})?)|(?<a>[0-9][0-9,]*(?:\.[0-9]{1,2})?)\s*元",
            RegexOptions.Compiled);

        // ============================================================
        // 匹配（Parse 的第一道闸之前）
        // ============================================================

        /// <summary>
        /// 命中返回 true 并给出金额/方向。没命中不改 out 参数、返回 false。
        /// 骨架太短（&lt; 10 字）的不匹配，避免一句闲话把什么都认成支付。
        /// </summary>
        public static bool TryMatch(string source, string title, string text,
            out double amount, out int direction, out string ruleId)
        {
            amount = 0;
            direction = 0;
            ruleId = string.Empty;

            string full = Join(title, text);
            if (string.IsNullOrWhiteSpace(full)) return false;
            string skeleton = Skeletonize(full);
            if (skeleton.Length < 10) return false;

            List<double> amounts = ExtractAmounts(full);
            if (amounts.Count == 0) return false;

            lock (Gate)
            {
                foreach (var rule in Load())
                {
                    if (!rule.Enabled) continue;
                    if (!string.Equals(rule.Source, source, StringComparison.Ordinal)) continue;
                    if (!SkeletonMatch(skeleton, rule.Skeleton)) continue;

                    int idx = Math.Clamp(rule.AmountIndex, 0, amounts.Count - 1);
                    double a = amounts[idx];
                    if (a <= 0 || a > 100_000) continue;

                    amount = a;
                    direction = rule.Direction;
                    ruleId = rule.Id;
                    return true;
                }
            }

            return false;
        }

        /// <summary>相等，或一方包含另一方（通知常被系统截短 / 追加"｜交易提醒"）。</summary>
        private static bool SkeletonMatch(string a, string b)
        {
            if (string.IsNullOrEmpty(b) || b.Length < 10) return false;
            return string.Equals(a, b, StringComparison.Ordinal)
                   || a.Contains(b, StringComparison.Ordinal)
                   || b.Contains(a, StringComparison.Ordinal);
        }

        public static string Skeletonize(string full)
            => NumberRegex.Replace(full ?? string.Empty, "*").Trim();

        /// <summary>按出现顺序取出全部带货币标记的数字。UI 的「认这条」也用它列出候选金额。</summary>
        public static List<double> ExtractAmounts(string full)
        {
            var result = new List<double>();
            if (string.IsNullOrEmpty(full)) return result;

            foreach (Match m in AmountRegex.Matches(full))
            {
                string digits = m.Groups["a"].Value.Replace(",", string.Empty);
                if (double.TryParse(digits, out double v) && v > 0) result.Add(v);
            }
            return result;
        }

        public static int GuessDirection(string full)
        {
            foreach (string k in IncomeKeys)
            {
                if (full.Contains(k, StringComparison.Ordinal)) return 1;
            }
            return 0;
        }

        public static string Join(string title, string text)
            => $"{title ?? string.Empty} {text ?? string.Empty}".Trim();

        // ============================================================
        // 学习与管理
        // ============================================================

        /// <summary>
        /// 从一条人工确认过的通知学规则。同源 + 同骨架 + 同金额索引已存在时只更新，
        /// 不重复堆规则（用户可能对着历史探针点很多次）。
        /// </summary>
        public static void Learn(string source, string title, string text,
            int amountIndex, int direction)
        {
            string full = Join(title, text);
            string skeleton = Skeletonize(full);
            if (skeleton.Length < 10) return;

            lock (Gate)
            {
                var rules = Load();
                var hit = rules.FirstOrDefault(r =>
                    r.Source == source && r.Skeleton == skeleton && r.AmountIndex == amountIndex);

                if (hit is null)
                {
                    rules.Add(new PaymentRule
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Source = source,
                        Skeleton = skeleton,
                        AmountIndex = amountIndex,
                        Direction = direction,
                        Enabled = true,
                        Sample = Cut(full, 120),
                        CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    });
                }
                else
                {
                    hit.Direction = direction;
                    hit.Enabled = true;
                    hit.Sample = Cut(full, 120);
                }

                Save(rules);
            }
        }

        /// <summary>设置页用：返回副本，别让 UI 直接改内部缓存。</summary>
        public static List<PaymentRule> GetAll()
        {
            lock (Gate)
            {
                return Load().Select(Clone).OrderByDescending(r => r.CreatedAt).ToList();
            }
        }

        public static void SetEnabled(string id, bool enabled)
        {
            lock (Gate)
            {
                var rules = Load();
                var hit = rules.FirstOrDefault(r => r.Id == id);
                if (hit is null || hit.Enabled == enabled) return;
                hit.Enabled = enabled;
                Save(rules);
            }
        }

        public static void Delete(string id)
        {
            lock (Gate)
            {
                var rules = Load();
                int n = rules.RemoveAll(r => r.Id == id);
                if (n > 0) Save(rules);
            }
        }

        /// <summary>一键回退：规则全停用（不删，随时能再开），解析回到内置关键词清单。</summary>
        public static void DisableAll()
        {
            lock (Gate)
            {
                var rules = Load();
                foreach (var r in rules) r.Enabled = false;
                Save(rules);
            }
        }

        public static void Clear()
        {
            lock (Gate)
            {
                _cache = new List<PaymentRule>();
                SysConfigParam.Set(StoreKey, "[]");
            }
        }

        // ============================================================
        // 持久化（Preferences + JSON，小数据，够用）
        // ============================================================

        private static List<PaymentRule> Load()
        {
            if (_cache is not null) return _cache;

            string raw = SysConfigParam.Get(StoreKey, string.Empty);
            if (string.IsNullOrWhiteSpace(raw))
            {
                _cache = new List<PaymentRule>();
                return _cache;
            }

            try
            {
                _cache = JsonSerializer.Deserialize<List<PaymentRule>>(raw) ?? new List<PaymentRule>();
            }
            catch
            {
                // 配置坏了不能让自动记账整个挂掉 —— 退化成空库，内置清单照常工作
                _cache = new List<PaymentRule>();
            }
            return _cache;
        }

        private static void Save(List<PaymentRule> rules)
        {
            _cache = rules;
            SysConfigParam.Set(StoreKey, JsonSerializer.Serialize(rules));
        }

        private static PaymentRule Clone(PaymentRule r) => new()
        {
            Id = r.Id,
            Source = r.Source,
            Skeleton = r.Skeleton,
            AmountIndex = r.AmountIndex,
            Direction = r.Direction,
            Enabled = r.Enabled,
            Sample = r.Sample,
            CreatedAt = r.CreatedAt,
        };

        private static string Cut(string s, int max)
            => string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s.Substring(0, max));
    }
}
