using PersonalHub.Client.Data;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 时间线切片的全部可调配置（R27）。
    ///
    /// 为什么集中在一个类：以前这些值是 SegmentCapture / SegmentForegroundService 里的
    /// const，调一次要改代码+重新打包+装机验证，半天一轮。做成 Preferences 后
    /// 手机上滑一下就能改、立即生效 —— 这才是这套规则能被快速试对的前提。
    ///
    /// 铁律：所有键带 "ph.timeline." 前缀，默认值和代码里的旧 const 一一对应，
    /// 老用户没动过设置时行为和以前完全一致。
    /// </summary>
    public static class TimelineSettings
    {
        private const string Prefix = "ph.timeline.";

        // Wi-Fi 场景标记：key = SSID 原文，value = 场景（home / company / sport / custom 文本）
        private const string WifiTagsKey = Prefix + "wifi_tags";
        private const string WifiTagsSep = "\u001f";   // 单元分隔符，SSID 里不可能出现
        private const string WifiTagsPair = "\u001e";

        public const string TagHome = "家";
        public const string TagCompany = "公司";
        public const string TagSport = "运动";
        public const string TagNone = "不标记";

        /// <summary>自定义场景候选（除固定的家/公司/运动之外，设置页里能加）。</summary>
        private static readonly string[] FixedTags = { TagNone, TagHome, TagCompany, TagSport };

        // ---- 数值阈值（分钟 / 米）----
        public const double DefaultSleepMinutes = 30;
        public const int DefaultMinSegmentMinutes = 5;
        public const int DefaultMergeGapMinutes = 10;
        public const float DefaultMovedMeters = 80f;

        public static double SleepMinutes => Get(Prefix + "sleep_min", DefaultSleepMinutes);
        public static int MinSegmentMinutes => (int)Get(Prefix + "min_seg", DefaultMinSegmentMinutes);
        public static int MergeGapMinutes => (int)Get(Prefix + "merge_gap", DefaultMergeGapMinutes);
        public static float MovedMeters => (float)Get(Prefix + "moved_m", DefaultMovedMeters);

        /// <summary>是否用新规则（Wi-Fi 场景 + 熄屏待判 + 通勤过程）。false = 退回旧规则。</summary>
        public static bool UseNewRules => Preferences.Default.Get(Prefix + "new_rules", true);

        public static void SetSleepMinutes(double v) => Preferences.Default.Set(Prefix + "sleep_min", v);
        public static void SetMinSegmentMinutes(int v) => Preferences.Default.Set(Prefix + "min_seg", v);
        public static void SetMergeGapMinutes(int v) => Preferences.Default.Set(Prefix + "merge_gap", v);
        public static void SetMovedMeters(float v) => Preferences.Default.Set(Prefix + "moved_m", v);
        public static void SetUseNewRules(bool v) => Preferences.Default.Set(Prefix + "new_rules", v);

        private static double Get(string key, double fallback)
        {
            try
            {
                // Preferences 泛型要类型一致：统一用 double 存，读出来再转弯。
                return Preferences.Default.Get(key, fallback);
            }
            catch
            {
                return fallback;
            }
        }

        // ============================================================
        // Wi-Fi 场景标记
        // ============================================================

        /// <summary>取某个 SSID 的场景标记；没标记返回 ""。</summary>
        public static string TagOf(string? ssid)
        {
            if (string.IsNullOrWhiteSpace(ssid)) return string.Empty;
            try
            {
                string raw = Preferences.Default.Get(WifiTagsKey, string.Empty);
                if (raw.Length == 0) return string.Empty;
                foreach (var pair in raw.Split(WifiTagsPair, StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = pair.Split(WifiTagsSep, StringSplitOptions.None);
                    if (kv.Length == 2 && string.Equals(kv[0], ssid, StringComparison.Ordinal))
                        return kv[1];
                }
            }
            catch { }
            return string.Empty;
        }

        public static bool IsHome(string? ssid) => TagOf(ssid) == TagHome;
        public static bool IsCompany(string? ssid) => TagOf(ssid) == TagCompany;

        /// <summary>设置某个 SSID 的场景；传 TagNone 或空 = 取消标记。</summary>
        public static void SetTag(string ssid, string tag)
        {
            if (string.IsNullOrWhiteSpace(ssid)) return;
            try
            {
                var map = ReadTags();
                if (string.IsNullOrWhiteSpace(tag) || tag == TagNone) map.Remove(ssid);
                else map[ssid] = tag;
                WriteTags(map);
            }
            catch { }
        }

        private static Dictionary<string, string> ReadTags()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            string raw = Preferences.Default.Get(WifiTagsKey, string.Empty);
            if (raw.Length == 0) return map;
            foreach (var pair in raw.Split(WifiTagsPair, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split(WifiTagsSep, StringSplitOptions.None);
                if (kv.Length == 2 && !string.IsNullOrEmpty(kv[0])) map[kv[0]] = kv[1];
            }
            return map;
        }

        private static void WriteTags(Dictionary<string, string> map)
        {
            string raw = string.Join(WifiTagsPair,
                map.Select(kv => kv.Key + WifiTagsSep + kv.Value));
            Preferences.Default.Set(WifiTagsKey, raw);
        }

        /// <summary>设置页用：已标记的 Wi-Fi 列表。</summary>
        public static IReadOnlyDictionary<string, string> AllTags() => ReadTags();

        /// <summary>设置页用：场景候选（固定的 + 用户自定义的）。</summary>
        public static string[] TagChoices()
        {
            var custom = AllTags().Values.Where(v =>
                !FixedTags.Contains(v, StringComparer.Ordinal)).Distinct();
            return FixedTags.Concat(custom).ToArray();
        }

        // ============================================================
        // 历史 SSID（从待确认段读，不用手打）
        // ============================================================

        /// <summary>设置页用：从历史段里出现过的 SSID（新→旧去重）。需要注入 store。</summary>
        public static async Task<List<string>> KnownSsidsAsync(
            LocalRecordStore<LocalPendingSegment> store)
        {
            try
            {
                var all = await store.GetAllAsync().ConfigureAwait(false);
                return all
                    .Where(s => !string.IsNullOrWhiteSpace(s.Wifi))
                    .OrderByDescending(s => s.StartedAt)
                    .Select(s => s.Wifi)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }
    }
}
