using System;

namespace PersonalHub.Client.common.SysSet
{
    /// <summary>
    /// 系统配置的"声明部分"（R31）：所有落盘键名 + 默认值 + 枚举都集中在这里。
    ///
    /// partial 分工：本文件只放声明（一眼能查全项目有哪些磁盘键、默认值是多少）；
    /// SysConfigParam.cs 放行为（统一 Get/Set 门面 + 语言真值）。
    ///
    /// 铁律：键名字面值一律保持历史原样 —— 改一个键 = 老用户那项配置凭空丢失。
    /// </summary>
    public partial class SysConfigParam
    {
        public enum LanguageType
        {
            chinese = 1,
            english = 2,
        }

        /// <summary>全项目所有 Preferences 键名，按"用户配置 / 运行状态"分组。</summary>
        public static class Keys
        {
            // ---- 用户配置（低频写、跨页共享）----
            public const string SysConfig = "ph.sysconfig.v1";
            public const string CalendarMode = "cal_day_mode";
            public const string BlockLastDuration = "ph.blocks.lastDuration";
            public const string SegmentEnabled = "ph.segment.enabled";
            public const string ServerAddress = "server_address_last_ok";
            public const string ServerId = "ph.sync.lastServerId";
            public const string TimelinePrefix = "ph.timeline.";
            public const string TimelineSleepMinutes = TimelinePrefix + "sleep_min";
            public const string TimelineMinSegment = TimelinePrefix + "min_seg";
            public const string TimelineMergeGap = TimelinePrefix + "merge_gap";
            public const string TimelineMovedMeters = TimelinePrefix + "moved_m";
            public const string TimelineUseNewRules = TimelinePrefix + "new_rules";
            public const string TimelineWifiTags = TimelinePrefix + "wifi_tags";
            public const string PaymentRules = "ph.payment.rules.v1";
            public const string RewardLibrary = "ph.reward.library.v1";
            public const string Pieces = "ph.pieces.v1";
            public const string PiecesLastDurationPrefix = "ph.pieces.lastDuration.";

            // ---- 运行状态（高频写 / 一次性 / 缓存，保持各自存储节奏）----
            public const string PomodoroPrefix = "ph.pomodoro.";
            public const string PomodoroActive = PomodoroPrefix + "active";
            public const string PomodoroPiece = PomodoroPrefix + "piece";
            public const string PomodoroNote = PomodoroPrefix + "note";
            public const string PomodoroGoal = PomodoroPrefix + "goal";
            public const string PomodoroGoalStep = PomodoroPrefix + "goalStep";
            public const string PomodoroStepTitle = PomodoroPrefix + "stepTitle";
            public const string PomodoroMode = PomodoroPrefix + "mode";
            public const string PomodoroPlanned = PomodoroPrefix + "planned";
            public const string PomodoroStarted = PomodoroPrefix + "started";
            public const string PomodoroEnds = PomodoroPrefix + "ends";
            public const string PomodoroPaused = PomodoroPrefix + "paused";
            public const string PomodoroPausedAt = PomodoroPrefix + "pausedAt";
            public const string PomodoroPausedTotal = PomodoroPrefix + "pausedTotal";
            public const string PomodoroRemaining = PomodoroPrefix + "remaining";
            public const string LastSyncPrefix = "ph.lastSyncAtMs.";
            public const string RestoreOnce = "ph.restore.once";
            public const string QuadrantTodayPickSeeded = "ph.quadrant.todaypick.seeded.v1";
            public const string LastCrash = "last_crash";
            public const string AiCachePrefix = "ph.ai.v1.";
            //自动记账KEY
            public const string AutoRecordMoney = "ph.payment.auto_record";

        }

        /// <summary>默认值集中一处：老用户没动过设置时，行为和以前完全一致。</summary>
        public static class Defaults
        {
            public const LanguageType Language = LanguageType.chinese;
            public const string CalendarMode = "axis";
            public const int BlockLastDuration = 30;
            public const bool SegmentEnabled = true;

            // 与 TimelineSettings 里的旧 const 一一对应
            public const double TimelineSleepMinutes = 30;
            public const int TimelineMinSegment = 5;
            public const int TimelineMergeGap = 10;
            public const float TimelineMovedMeters = 80f;
            public const bool TimelineUseNewRules = true;
            //自动记账
            public const bool AutoRecordMoney = true;
        }
    }
}
