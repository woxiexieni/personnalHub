using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 一条「待办规则」（R32 日历/待办）。
    ///
    /// 为什么不动 LocalIdea、另开一张表：
    ///   待办本体就是想法（Kind=3 / PlanKind=0），四象限和日历必须是同一张表的两个视图 ——
    ///   这条铁律保留。但"重复规则 / 奖励 / 时间"是**纯本地**的打卡配置，没有对应的 proto 字段，
    ///   也不该上服务端（换机恢复一条"每天发呆10分钟"的打卡规则毫无意义，跟 pending_pays 同理）。
    ///   把它们塞进 LocalIdea 就要连带改 proto / IdeaUploader / RestoreService / KnownColumns 一整套，
    ///   为一个本地概念动同步链路，风险收益不成比例。所以按 idea id 一对一挂这张表。
    ///
    /// B 模板方案：只存这一条规则，不物化未来的卡。日历渲染时按 RoundStart + WindowDays
    /// 临时"算"出每天该有哪些待办，完成状态看 todo_checkins。改规则全局立即生效。
    /// </summary>
    [Table("todo_rules")]
    public class LocalTodoRule : LocalRecordBase
    {
        [PrimaryKey]
        public override string Id { get; set; } = string.Empty;

        /// <summary>待办本体（LocalIdea.Id）。一对一。</summary>
        public string IdeaId { get; set; } = string.Empty;

        /// <summary>0=一次性待办 / 1=自定义重复（目标次数 + 窗口天数）。</summary>
        public int RepeatMode { get; set; }

        /// <summary>目标完成次数（如 5 天里完成 5 次）。仅 RepeatMode=1 有意义。</summary>
        public int TargetDays { get; set; }

        /// <summary>窗口天数（如 7 天内）。仅 RepeatMode=1 有意义。</summary>
        public int WindowDays { get; set; }

        /// <summary>奖励文字（"奶茶一杯"）。仅自定义重复可填。</summary>
        public string Reward { get; set; } = string.Empty;

        /// <summary>设置的时间 "HH:mm"，空=没设置（非强制）。</summary>
        public string DayTime { get; set; } = string.Empty;

        /// <summary>
        /// 提醒时刻（R46，多选）：逗号分隔的"提前分钟数"，如 "0,15,60" = 发生时 / 15分钟前 / 1小时前。
        /// 0=待办发生时；正数=提前 N 分钟；空串=不提醒。自定义时刻也存进这里。
        /// 纯本地（todo_rules 不同步），到点由 TodoReminderService 排系统通知。
        /// </summary>
        public string ReminderMinutes { get; set; } = string.Empty;

        /// <summary>true=目标小项（卡左束红）/ false=普通待办（蓝）。目标小项重复定死为无。</summary>
        public bool IsGoalStep { get; set; }

        /// <summary>截止日（Unix 毫秒）。0=无。目标小项 / 逾期改期用。</summary>
        public long Deadline { get; set; }

        /// <summary>当前第几轮。达标后"再来一轮" +1，进度归零重走，历史打卡按 Round 留着。</summary>
        public int Round { get; set; } = 1;

        /// <summary>本轮起始自然日 yyyy-MM-dd。B 模板铺卡的锚点。</summary>
        public string RoundStart { get; set; } = string.Empty;

        /// <summary>
        /// 最近一次已领奖的轮次。0=从没领过。
        /// 达标后要点「领奖」才写这个数（= 当前 Round），没点下次还在 ——
        /// 菜单建好不等于奖励生效，必须有个"领"的动作把链条闭上。
        /// 轮次比数值简单：一轮最多领一次，换新轮又能领，不用另外记日期/账本（反 Goodhart）。
        /// </summary>
        public int RewardClaimedRound { get; set; }

        /// <summary>
        /// 逾期 5 步法②「缩小」：60 分最小版正文（如"写 100 字烂稿"）。
        /// 不覆盖 Idea.Text（原意留着）；有值时卡片显示这行最小版，点它按原想法落实。
        /// 纯本地、不进同步四件套。
        /// </summary>
        public string ShrunkText { get; set; } = string.Empty;

        /// <summary>
        /// 本轮是否已收口（达标选"结束" / 逾期选"放弃"）。收口后不再自动铺卡。
        /// "再来一轮"时清回 false 并推进 Round。
        /// </summary>
        public bool Retired { get; set; }

        public long CreatedAt { get; set; }
        public long UpdatedAt { get; set; }

        // ---- 纯本地表，不走同步，恒默认值 ----
        public override bool Synced { get; set; }
        public override long SyncedAt { get; set; }
        public override bool Deleted { get; set; }

        public override long Timestamp => CreatedAt;

        [Ignore]
        public override long DayTimestamp => CreatedAt;
    }
}
