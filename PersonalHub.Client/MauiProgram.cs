using Microsoft.Extensions.Logging;
using Plugin.Maui.Audio;
using Plugin.LocalNotification;
using Plugin.LocalNotification.AndroidOption;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;
using PersonalHub.Client.common.SysSet;

namespace PersonalHub.Client
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            // 崩溃收件（临时诊断）：安卓上 async void 抛的异常没人接，进程直接消失，
            // 界面上什么都不留。这里先把最后一条存下来，下次启动由 App 弹出来 ——
            // 手机没连电脑、拿不到 logcat 的时候，这是唯一能定位"一搜索就闪退"的路子。
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                CrashLog.Record(e.ExceptionObject as Exception);

#if ANDROID
            global::Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, e) =>
            {
                CrashLog.Record(e.Exception);

                // 从 Java 侧抛回托管层的异常（典型：控件在原生 onMeasure / onLayout 里炸），
                // 默认处理是**终止进程** —— 没有弹框、没有堆栈，就是"闪退"。
                // 这里改成吞掉：这一帧的排版作废，下一帧照常画。宁可画面偶尔错位，
                // 也不要整个 App 消失；异常已经记进 CrashLog，下次启动能看到。
                e.Handled = true;
            };
#endif

            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .AddAudio()                  // R45：录音/播放（Plugin.Maui.Audio，纯本地）
                .UseLocalNotification(cfg => // R46：待办提醒（系统级通知 + 振动）
                {
#if ANDROID
                    cfg.AddAndroid(a => a.AddChannel(new NotificationChannelRequest
                    {
                        Id = TodoReminderService.ChannelId,
                        Name = "待办提醒",
                        Description = "待办到点提醒",
                        Importance = AndroidImportance.High, // 弹横幅 + 可振动
                        EnableVibration = true,  // 振动
                        VibrationPattern = new long[] { 0, 300, 150, 300 },
                    }));
#endif
                })
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                    
                });

#if DEBUG
    		builder.Logging.AddDebug();
#endif

            // 服务端连接：启动时自动探测（缓存 → 模拟器别名 → 扫描本网段找 :5000）。
            // 候选/扫描逻辑在 Services/ServerLocator.cs；通道的持有与重建在 Services/ServerConnection.cs。
            // 这里只注册管理器，真正定位放到后台做，避免拖慢启动。
            builder.Services.AddSingleton<ServerConnection>();

            // ===== 离线优先：本地 SQLite 库 =====
            // 两个记录类型共用一个库文件（表名不同：records / ThingsRecords）。
            // sqlite-net 的异步连接按"路径+标志"共享同一底层连接，所以两个 Store 不会互相锁死。
            string dbPath = Path.Combine(FileSystem.AppDataDirectory, "personalhub.db3");
            builder.Services.AddSingleton(new LocalRecordStore<LocalRecord>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<ThingRecord>(dbPath));

            // R12：自动记账的待确认流水（纯本地表 pending_pays，不走同步）。
            builder.Services.AddSingleton(new LocalRecordStore<LocalPendingPay>(dbPath));

            // R15：钱包通知探针（纯本地表 wallet_probes）。只用来回答"通知到底有没有来"，
            // 留最近 40 条，不进同步、不进账本。
            builder.Services.AddSingleton(new LocalRecordStore<LocalWalletProbe>(dbPath));

            // R13：自动时间片的待确认段（纯本地表 pending_segments，不走同步 ——
            // 理由同 pending_pays：待确认的价值只在当天，确认后的正式块才走同步）。
            builder.Services.AddSingleton(new LocalRecordStore<LocalPendingSegment>(dbPath));

            // R2：时间块 + 目标（同一库文件，表名 blocks / goals）。
            builder.Services.AddSingleton(new LocalRecordStore<LocalBlock>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<LocalGoal>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<LocalGoalStep>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<LocalPlan>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<LocalPattern>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<LocalPractice>(dbPath));

            // R6：想法（原材料仓库，与"行动"无关）
            builder.Services.AddSingleton(new LocalRecordStore<LocalIdea>(dbPath));

            // R39：成果图片单独一张表（不拖累想法库列表查询），跟想法一起同步。
            builder.Services.AddSingleton(new ArtifactImageStore(dbPath));

            // R41：问题本（一题多答）。母表 + 回答子表 + 回答图片表 + 查询服务，全走同步。
            builder.Services.AddSingleton(new LocalRecordStore<LocalQuestion>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<LocalAnswer>(dbPath));
            builder.Services.AddSingleton(new AnswerImageStore(dbPath));
            builder.Services.AddSingleton(new AnswerVoiceStore(dbPath)); // R48：回答语音本体
            builder.Services.AddSingleton<QuestionService>();

            // R43：复盘本（四段结构化 + 对话）。三张表 + 聊天图片 + 服务，全走同步。
            builder.Services.AddSingleton(new LocalRecordStore<LocalReview>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<LocalReviewItem>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<LocalChatTurn>(dbPath));
            builder.Services.AddSingleton(new ReviewChatImageStore(dbPath));
            builder.Services.AddSingleton(new ReviewChatVoiceStore(dbPath)); // R45：语音本体
            builder.Services.AddSingleton<ReviewService>();

            // R32：日历/待办（纯本地表 todo_rules / todo_checkins，不走同步四件套）。
            // 待办本体是想法；重复规则/奖励/打卡只留在本地，换机恢复没有意义。
            builder.Services.AddSingleton(new LocalRecordStore<LocalTodoRule>(dbPath));
            builder.Services.AddSingleton(new LocalRecordStore<LocalTodoCheckin>(dbPath));
            builder.Services.AddSingleton<TodoService>();
            builder.Services.AddSingleton<TodoReminderService>(); // R46：待办到点系统通知 + 振动

            // R7.1：问题卡 —— 控制环的"还债"层。
            // R7.2 起上服务端（表 + 上传 + 恢复）：判据/试法/证据是慢慢攒的长期资产，
            // 只留在单机上，换台设备就全没了。服务端仍然不替客户端做判断，
            // 只是把它当成一类普通记录存下来。
            builder.Services.AddSingleton(new LocalRecordStore<LocalProblem>(dbPath));

            // R9：想法关系边（衍生 / 矛盾）—— 想法库的"这张卡连着哪张卡"。
            // 同步照问题卡的模子：边也是认知资产，换机不丢。
            builder.Services.AddSingleton(new LocalRecordStore<LocalIdeaLink>(dbPath));

            // ===== 上传器：每类记录一个（proto 差异全部关在这里）=====
            builder.Services.AddSingleton<IRecordUploader<LocalRecord>, RecordUploader>();
            builder.Services.AddSingleton<IRecordUploader<ThingRecord>, ThingUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalBlock>, BlockUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalGoal>, GoalUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalGoalStep>, GoalStepUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalPlan>, PlanUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalPattern>, PatternUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalPractice>, PracticeUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalIdea>, IdeaUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalProblem>, ProblemUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalIdeaLink>, IdeaLinkUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalQuestion>, QuestionUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalReview>, ReviewUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalReviewItem>, ReviewItemUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalChatTurn>, ChatTurnUploader>();
            builder.Services.AddSingleton<IRecordUploader<LocalAnswer>, AnswerUploader>();

            // ===== 同步器：泛型只吃本地模型，所以一个类服务三种记录 =====
            builder.Services.AddSingleton<RecordSyncService<LocalRecord>>();
            builder.Services.AddSingleton<RecordSyncService<ThingRecord>>();
            builder.Services.AddSingleton<RecordSyncService<LocalBlock>>();
            builder.Services.AddSingleton<RecordSyncService<LocalGoal>>();
            builder.Services.AddSingleton<RecordSyncService<LocalGoalStep>>();
            builder.Services.AddSingleton<RecordSyncService<LocalPlan>>();
            builder.Services.AddSingleton<RecordSyncService<LocalPattern>>();
            builder.Services.AddSingleton<RecordSyncService<LocalPractice>>();
            builder.Services.AddSingleton<RecordSyncService<LocalIdea>>();
            builder.Services.AddSingleton<RecordSyncService<LocalProblem>>();
            builder.Services.AddSingleton<RecordSyncService<LocalIdeaLink>>();
            builder.Services.AddSingleton<RecordSyncService<LocalQuestion>>();
            builder.Services.AddSingleton<RecordSyncService<LocalReview>>();
            builder.Services.AddSingleton<RecordSyncService<LocalReviewItem>>();
            builder.Services.AddSingleton<RecordSyncService<LocalChatTurn>>();
            builder.Services.AddSingleton<RecordSyncService<LocalAnswer>>();

            // ===== 缓存层：最近 30 天镜像 + 今日汇总 + 分类 =====
            // 只负责"从服务端拉下来把本地副本对齐"，上传仍然归 RecordSyncService。
            builder.Services.AddSingleton<LocalCacheService>();

            // 恢复：把服务端的全部历史搬回本地（换机 / 重装用）。
            // 与上面两个镜像服务不是一回事：镜像只管最近 30 天，这个管"全部历史"。
            // 2026-10-21：界面上那个"数据与恢复"页撤掉了（用户不需要一个要自己记得点的入口），
            // 改成**本机为空时自动跑一次** —— 见 StartupRestoreService。
            builder.Services.AddSingleton<RestoreService>();
            builder.Services.AddSingleton<StartupRestoreService>();

            // R22 双机防串库：检测"连到的服务端实例换了"，换了就把本地全量置回待同步，
            // 走现有同步管线把新库灌满。没有它，手机换服务器后旧行永远不重传（Synced 跟行不跟库）。
            builder.Services.AddSingleton<ServerSwitchService>();

            // 想法的"服务端 → 本机"对齐：想法以前只有上传、没有镜像，
            // 于是卸载重装之后服务端明明有数据、界面却是空的（用户 2026-10-21 报的问题）。
            builder.Services.AddSingleton<IdeaHistoryService>();

            // 时间块 / 目标的"服务端 → 本地"对齐（与 LocalCacheService 同一思路，独立因为表不同）。
            builder.Services.AddSingleton<BlockMirrorService>();

            // 事情片的本地偏好：钉子 / 改名 / 隐藏 / 上次时长（设备偏好，不同步）。
            builder.Services.AddSingleton<PieceSettings>();

            // 系统配置中心（R31）：全局唯一实例，构造时从 Preferences 读出上次的语言。
            // 所有页面注入这同一个对象，不再各 new 各的。
            builder.Services.AddSingleton<SysConfigParam>();

            // AI 助手（§27）：只有用户点按钮时才会走到这里；key 在服务端 ai.json，客户端拿不到。
            builder.Services.AddSingleton<AiAssistService>();

            // R45：语音消息。录音/播放由 AddAudio() 注册，VoiceService 只依赖 IAudioManager。
            builder.Services.AddSingleton<VoiceService>();

            // ===== 统计：状态页的数据来源（档位 → 服务端算好的结构结果）=====
            // 不做本地聚合：本地只有 30 天副本，拿它算"本月/本年"必然缺数据。
            builder.Services.AddSingleton<StatsService>();

            // 注册页面：让 Shell 通过 DI 创建页面，从而把依赖注入构造函数。
            // 不注册的话，Shell 会退回 Activator.CreateInstance 找无参构造 → MissingMethodException 启动崩溃。
            builder.Services.AddTransient<OverviewHubPage>(); // Tab 1：概览目录
            builder.Services.AddTransient<RecordHubPage>();   // Tab 2：记录目录
            builder.Services.AddTransient<MainPage>();        // 目录 → 支出概览
            builder.Services.AddTransient<TimeOverviewPage>(); // 目录 → 时间概览
            builder.Services.AddTransient<WeekReviewPage>();   // 目录 → 这周回顾（周对比，0 输入）
            builder.Services.AddTransient<RecordEntryPage>();   // 目录 → 账单
            builder.Services.AddTransient<RecordDothingPage>(); // 目录 → 事件卡（录入）
            builder.Services.AddTransient<EventListPage>();     // 目录 → 事件卡库（全量 + 筛选）
            builder.Services.AddTransient<BlockEntryPage>();    // 目录 → 时间块（R2 主入口）
            builder.Services.AddTransient<TimelineConfirmPage>(); // 时间块页顶部 → 自动时间线确认（R13）
            builder.Services.AddTransient<BlockLibraryPage>();  // 时间概览页内 → 时间块库（R10 全量可翻 + 轻编辑）
            builder.Services.AddTransient<PayLibraryPage>();    // 支出概览页「明细 ›」→ 账单明细库（R14.5）
            builder.Services.AddTransient<GoalListPage>();      // 时间块页顶部 → 目标
            builder.Services.AddTransient<PatternListPage>();   // 目录 → 行为模式
            builder.Services.AddTransient<PatternDetailPage>(); // 模式列表 → 详情（带 ?id=）
            builder.Services.AddTransient<IdeaEntryPage>();     // 目录 → 想法（记一条）
            // R25：这两页改单例 —— 以前每次点进去都 new 一个页面，XAML / 筛选 chip / 拖放手势
            // 全部重建，进来要顿一两秒。单例让页面常驻，第二次起只刷数据不重建控件。
            // 安全前提：同一时间导航栈里这两页各只有一个实例（想法库 ↔ 四象限来回切）。
            builder.Services.AddSingleton<IdeaListPage>();      // 目录 → 想法库（列表 + 转成目标）
            builder.Services.AddSingleton<QuadrantPage>();      // 想法库 → 计划行动四象限（R11）
            builder.Services.AddTransient<BeliefGamePage>();    // 想法行 → 信念拼词（R8；拼对计数 R8.2 起同步）
            builder.Services.AddTransient<ProblemListPage>();   // 目录 → 问题卡（R7.1）
            builder.Services.AddTransient<ProblemEditPage>();   // 问题卡列表/AI 建议立卡 → 建卡/编辑
            builder.Services.AddSingleton<CalendarTodoPage>();  // 概览 → 日历/待办（R32；单例避免每次回来重建月历）
            builder.Services.AddTransient<TodoEntryPage>();     // 日历页 + 号 → 新增待办（R32）
            builder.Services.AddTransient<TodoDetailPage>();    // 日历页卡片 → 待办详情（R33）
            builder.Services.AddTransient<ReminderPage>();      // 待办编辑/详情 → 提醒设置（R46）
            builder.Services.AddTransient<QuestionListPage>();  // 概览 → 问题本（R41）
            builder.Services.AddTransient<ReviewListPage>();    // 概览 → 复盘本（R43）
            builder.Services.AddTransient<ReviewChatPage>();    // 复盘列表 ＋ → 与 AI 对话（R43）
            builder.Services.AddTransient<QuestionDetailPage>(); // 问题本列表 → 问题详情/回答流（R41）

            var app = builder.Build();

            // 启动即后台预热一次地址探测，让首次「Ping / 同步」更快。
            var connection = app.Services.GetRequiredService<ServerConnection>();

            _ = Task.Run(async () =>
            {
                try { await connection.EnsureAsync().ConfigureAwait(false); }
                catch { /* 探测失败不影响启动，页面/同步触发时会重试 */ }
            });

            // 网络恢复时自动同步（每类记录各挂一次；Start() 内部幂等，只会订阅一次）。
            app.Services.GetRequiredService<RecordSyncService<LocalRecord>>().Start();
            app.Services.GetRequiredService<RecordSyncService<ThingRecord>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalBlock>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalGoal>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalGoalStep>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalPlan>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalPattern>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalPractice>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalIdea>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalProblem>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalIdeaLink>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalQuestion>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalReview>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalReviewItem>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalChatTurn>>().Start();
            app.Services.GetRequiredService<RecordSyncService<LocalAnswer>>().Start();

            // R22：换库检测挂在所有同步器之后，订阅 ServerConnection.ServerChanged。
            app.Services.GetRequiredService<ServerSwitchService>().Start();

            // R46：待办提醒 —— 启动后台全量重排一次（改过系统时间/通知被系统清过时兜底）。
            _ = Task.Run(async () =>
            {
                try { await app.Services.GetRequiredService<TodoReminderService>().RescheduleAllAsync().ConfigureAwait(false); }
                catch { /* 提醒重排失败不影响启动 */ }
            });

            // R12：自动记账 —— 把待确认流水的 store 交给静态捕获桥。
            // Android 通知监听服务在 DI 容器外面（系统直接绑定它），只能走静态入口。
            PaymentCapture.Initialize(
                app.Services.GetRequiredService<LocalRecordStore<LocalPendingPay>>(),
                app.Services.GetRequiredService<LocalRecordStore<LocalWalletProbe>>());


            // R13：自动时间片 —— 同一个道理，前台服务由系统拉起，走静态入口。
            SegmentCapture.Initialize(app.Services.GetRequiredService<LocalRecordStore<LocalPendingSegment>>());

            // R14.5：番茄钟状态必须能跨进程复活。
            // 卡片里也会 Initialize，那是"用户打开过录入页"的路径；而清后台之后
            // START_STICKY 把前台服务单独拉起来时，界面上根本没卡片 —— 只能在这里初始化，
            // 顺便把上次没走完的番茄钟恢复出来（PomodoroState.Initialize 内部会 TryRestore）。
            PomodoroState.Initialize(
                app.Services.GetRequiredService<LocalRecordStore<LocalBlock>>(),
                app.Services.GetRequiredService<PieceSettings>());

            return app;
        }
    }
}
