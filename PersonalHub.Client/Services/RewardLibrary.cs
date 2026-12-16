using System.Text.Json;
using PersonalHub.Client.common.SysSet;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 一条奖励 = 后备强化物。只有三个元素：
    ///   名称（这是什么）+ emoji（一眼认出）+ 类别（吃 / 玩 / 歇 / 买）。
    ///
    /// 刻意不放的东西：
    ///   - 价格 / 门槛次数：那是待办规则的事（集满几次才能领），绑在奖励上就锁死了复用。
    ///   - 兑换统计 / 稀有度 / 期限：账本 + Goodhart，只留"这个奖励你想要不想要"。
    ///
    /// 为什么要一个库：奖励是"你当下想要什么"，一个人很难每次现想。
    /// 但库只是菜单，不是建议清单 —— 里面全是用户自己点头留下的项，AI 不生成、
    /// 系统不推荐，第一次给的六个种子也随时能删，删空后不再回来。
    ///
    /// 铁律（同 PaymentRules）：纯本地、不上传、不进同步四件套。
    /// 换机不恢复 —— 一条"奶茶一杯"的奖励没有跨设备的价值。
    /// </summary>
    public sealed class RewardItem
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Glyph { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public long CreatedAt { get; set; }
    }

    /// <summary>奖励库的读写。静态类 + 锁，跟 PaymentRules 一个模子。</summary>
    public static class RewardLibrary
    {
        private const string StoreKey = SysConfigParam.Keys.RewardLibrary;
        private const string SeededKey = "ph.reward.seeded.v1";

        /// <summary>类别固定四类，不做自定义分类表单（用户讨厌表单感）。</summary>
        public static readonly string[] Categories = { "吃", "玩", "歇", "买" };

        /// <summary>各类默认 emoji，就地学时用户没选就按类别给一个。</summary>
        private static readonly Dictionary<string, string> CategoryGlyphs = new()
        {
            ["吃"] = "🍜", ["玩"] = "🎮", ["歇"] = "😌", ["买"] = "🛍️",
        };

        /// <summary>
        /// 空库时的六个种子，一碗汤都不会多。让人一进来就有得点，
        /// 而不是对着空框想"奖励该填什么"——这跟"不知道自己要什么"是同一个坑。
        /// 全是能删的，删空后不再回填。
        /// </summary>
        private static readonly (string Name, string Glyph, string Category)[] Seeds =
        {
            ("奶茶一杯", "🧋", "吃"),
            ("爱吃的那家水果", "🍰", "吃"),
            ("打两把游戏", "🎮", "玩"),
            ("看一部电影", "🎬", "玩"),
            ("躺半天不设闹钟", "😌", "歇"),
            ("买一双想很久的鞋", "👟", "买"),
        };

        private static readonly object Gate = new();
        private static List<RewardItem>? _cache;

        /// <summary>返回副本，按类别分组顺序。别让 UI 直接改内部缓存。</summary>
        public static List<RewardItem> GetAll()
        {
            lock (Gate)
            {
                return Load()
                    .OrderBy(r => Array.IndexOf(Categories, r.Category))
                    .ThenBy(r => r.CreatedAt)
                    .Select(Clone).ToList();
            }
        }

        /// <summary>首次打开才播种。用户删空后不要再把种子塞回去。</summary>
        public static List<RewardItem> EnsureSeeded()
        {
            lock (Gate)
            {
                var rules = Load();
                if (rules.Count == 0 && SysConfigParam.Get(SeededKey, string.Empty) != "1")
                {
                    long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    foreach (var (name, glyph, category) in Seeds)
                    {
                        rules.Add(new RewardItem
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Name = name, Glyph = glyph, Category = category, CreatedAt = now,
                        });
                    }
                    SysConfigParam.Set(SeededKey, "1");
                    Save(rules);
                }
                return rules.Select(Clone).ToList();
            }
        }

        /// <summary>
        /// 就地学：录入页手打了一个奖励，保存待办时顺手收进来。
        /// 同名（去首尾空白后完全相同）不重复堆，只补 emoji / 类别。
        /// </summary>
        public static RewardItem Learn(string name, string category = "")
        {
            string clean = (name ?? string.Empty).Trim();
            if (clean.Length == 0) return new RewardItem();
            if (Array.IndexOf(Categories, category) < 0) category = Categories[0];

            lock (Gate)
            {
                var rules = Load();
                var hit = rules.FirstOrDefault(r =>
                    string.Equals(r.Name.Trim(), clean, StringComparison.Ordinal));
                if (hit is not null)
                {
                    if (string.IsNullOrEmpty(hit.Glyph)) hit.Glyph = CategoryGlyphs[category];
                    if (string.IsNullOrEmpty(hit.Category)) hit.Category = category;
                    Save(rules);
                    return Clone(hit);
                }

                var item = new RewardItem
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = clean,
                    Glyph = CategoryGlyphs[category],
                    Category = category,
                    CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                };
                rules.Add(item);
                Save(rules);
                return Clone(item);
            }
        }

        /// <summary>库里改一项（名字 / emoji / 类别）。找不到就啥也不做。</summary>
        public static void Update(RewardItem value)
        {
            if (value is null || string.IsNullOrWhiteSpace(value.Name)) return;
            lock (Gate)
            {
                var rules = Load();
                var hit = rules.FirstOrDefault(r => r.Id == value.Id);
                if (hit is null) return;
                hit.Name = value.Name.Trim();
                hit.Glyph = value.Glyph ?? string.Empty;
                hit.Category = Categories.Contains(value.Category) ? value.Category : Categories[0];
                Save(rules);
            }
        }

        public static void Delete(string id)
        {
            lock (Gate)
            {
                var rules = Load();
                if (rules.RemoveAll(r => r.Id == id) > 0) Save(rules);
            }
        }

        public static void Clear()
        {
            lock (Gate)
            {
                _cache = new List<RewardItem>();
                SysConfigParam.Set(StoreKey, "[]");
                SysConfigParam.Set(SeededKey, "1"); // 清完不要下次又把种子塞回来
            }
        }

        // ============================================================
        // 持久化（Preferences + JSON，小数据，够用）
        // ============================================================

        private static List<RewardItem> Load()
        {
            if (_cache is not null) return _cache;

            string raw = SysConfigParam.Get(StoreKey, string.Empty);
            if (string.IsNullOrWhiteSpace(raw))
            {
                _cache = new List<RewardItem>();
                return _cache;
            }

            try
            {
                _cache = JsonSerializer.Deserialize<List<RewardItem>>(raw) ?? new List<RewardItem>();
            }
            catch
            {
                // 配置坏了不能让新增待办页崩掉 —— 退化成空库
                _cache = new List<RewardItem>();
            }
            return _cache;
        }

        private static void Save(List<RewardItem> rules)
        {
            _cache = rules;
            SysConfigParam.Set(StoreKey, JsonSerializer.Serialize(rules));
        }

        private static RewardItem Clone(RewardItem r) => new()
        {
            Id = r.Id, Name = r.Name, Glyph = r.Glyph,
            Category = r.Category, CreatedAt = r.CreatedAt,
        };
    }
}
