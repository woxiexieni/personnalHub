using System.Text.Encodings.Web;
using System.Text.Json;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 目标中两组结构化文本的序列化入口。
    /// 第一版直接把 KR 与阶段路线存成 JSON，避免为一个只读展示的小数组再扩两张同步表；
    /// 所有读写都走这里，界面和数据库不要各自拼字符串。
    /// </summary>
    public static class GoalPlanJson
    {
        private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static string SerializeKeyResults(IEnumerable<AiGoalKeyResultDraft> items) =>
            JsonSerializer.Serialize(items, Options);

        public static List<AiGoalKeyResultDraft> ParseKeyResults(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new();
            try
            {
                return JsonSerializer.Deserialize<List<AiGoalKeyResultDraft>>(json, Options) ?? new();
            }
            catch
            {
                return new();
            }
        }

        public static string SerializePhases(IEnumerable<string> phases) =>
            JsonSerializer.Serialize(phases, Options);

        public static List<string> ParsePhases(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new();
            try
            {
                return (JsonSerializer.Deserialize<List<string>>(json, Options) ?? new())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x.Trim())
                    .ToList();
            }
            catch
            {
                return new();
            }
        }
    }
}
