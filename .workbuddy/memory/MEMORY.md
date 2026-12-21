# PersonalHub 项目长期记忆

> 架构约定 / 踩坑清单 / 产品取向。逐日过程看 `.workbuddy/memory/YYYY-MM-DD.md`。

## 架构约定

<<<<<<< HEAD
- **系统配置中心（R31）**：`PersonalHub.Client/common/SysSet/` partial 分工——`SysConfigParam.define.cs` 只声明（`Keys`+`Defaults`+`LanguageType`），`SysConfigParam.cs` 只放行为（静态门面 `Get<T>/Set<T>/Remove` + `curLanguage` + `ToCultureCode`）。全项目落盘走门面，`Preferences.Get/Set` 只允许门面内部（3 处）。键名字面值保持历史原样（改键=老用户丢配置），新键先加 `Keys`。语言真值在 `SysConfigParam.curLanguage`（setter 自动落盘），`languageExtention.instance` 只做渲染；`MauiProgram` 注册 `AddSingleton<SysConfigParam>()`，页面别自己 `new`。待修：About 页 `IsAutoRecordMoneyOpen` 开关三断点（不落盘/无人读/不通知）。
- **多语言实时刷新（R30/R31）**：`{Binding [key], Source={x:Static helper:languageExtention.instance}}` 不认 `PropertyChanged("Item[]")`；`setCulture` 必须发 `OnNotifyValueChanged(null)` 才刷新，并设 `CultureInfo.CurrentUICulture`。自定义 ContentView 的选中变化要在 `SelectionChanged` 里显式赋 BindableProperty。
- 服务端（PersonalHub.Server）**无状态**：AI 只做"读上下文的翻译官"，上下文由客户端随请求带上，服务端不存不查。例外：问题卡(R7.2)/想法/事件卡/问题本/复盘本等作为普通记录落库，但 **AI 仍无状态**。
- **新增一类「可同步记录」固定四件套**：① proto `service`+`message` ② 服务端 `XxxRow`+`XxxStore`+`XxxServiceImpl`+`Db.CreateTables/Migrate`+`Program.cs` 两处注册(Store+MapGrpcService) ③ 客户端 `RecordExtentions.ToProto/ToLocal`、`RecordUploaders.XxxUploader`、`ServerConnection.NewXxxClient`、`MauiProgram`（store + uploader + `RecordSyncService<T>` + `Start()`）④ `RestoreService`（构造注入 store + 恢复步骤 + `CountLocalAsync` 计入）+ 管理端页面。
- 本地存储 `LocalRecordStore<T>` + `KnownColumns` 迁移补列：**新增字段必须同时改 KnownColumns**（否则老库读不到）。NULL 回填：TEXT→''、数值→0。`GetAsync` 不存在（用 `GetAllAsync().FirstOrDefault()`）。新表不需要 KnownColumns 迁移。
- 目录入口统一在 `Services/RecordCatalog.cs`（路由常量）+ `AppShell.xaml.cs` 注册路由 + `MauiProgram` 注册 + 页面；**概览卡片入口**在 `Services/OverviewCatalog.cs`（加一行 + `OverviewHubPage` 构造注入摘要服务）。
- 三层对象：事件卡（事实）→ 问题卡（判据+试法+证据）→ 模式（影子层，v2 真关联）。四象限/日历/待办/目标各按 R32/R33/R36 口径。
- 想法关系（R9）：衍生 + 矛盾两种边，`idea_links` 表走四件套；软引用（端点删边不删，显示"已不在库"）。落实成果=`LocalIdea.ArtifactUri`（不进边表）。
- 信念（R8）= `LocalIdea.IsBelief` 标记，不另建表；已同步（proto 五字段）。入口「⋯」菜单「升为信念」。
- AI 训练纪律：模型只想不负责事实——facts 空整卡丢弃；id 必须在请求清单内；单次最多 3 张卡。
- **自动时间片（R13）**：信号自动切段（`SegmentCapture.HandleSignal` 只在亮屏/解锁/熄屏/90 分钟超时切段）→ 候选标签 → 晚间"今日时间线"页批量确认 → 写 LocalBlock。v0 三件套（亮灭/应用使用/Wi-Fi），**定位不碰**。R31：必须用户显式点「记入」才写，没处理留 Status=0 下次还在。
- **自动记账规则（R28）**：人工教一次→本地规则（`Services/PaymentRules.cs` Preferences+JSON，纯本地不同步）。规则=通知原文挖掉数字的骨架+金额索引+方向+来源。`PaymentCapture.Parse()` 顺序：本地规则→内置关键词清单；设置页只查看/停用/删除，**不做关键词编辑框**。`wallet_probes` 只留疑似支付；服务心跳用 `PaymentCapture.LastWalletNotificationAt`（别拿 probes[0].NotifiedAt）。
- **待办逾期口径（R36，覆盖 R33）**：一次性待办只在锚点那天铺卡，**逾期项不再天天铺进"今日待办"**，改在"截止提醒"区呈现、详情页走 5 步法。没显式 Deadline 一律不算逾期。R33 的"延期铺到今天"已被用户反转——**别再按 R33 加回去**。5 步法（用户原创：①立刻做 ②缩小60分最小版 ③拆今天一小步 ④改期 ⑤放弃；②存 `todo_rules.ShrunkText` 不覆盖原文，③生成独立新待办）。
- **象限→今日待办（R45，用户 12-18 拍板）**：**Ⅰ整体≠今日待办**（否则没做完的Ⅰ项天天铺，违背 R36）。唯一连接是显式动作：**拖进Ⅰ = 打「今天做」标记**（`LocalIdea.TodayPick`=yyyy-MM-dd，拖出即清）；当天进一次日历待办，次日自然消失，不进截止提醒、不算逾期，也不建 `todo_rules`。`TodoService.GetCardsForDayAsync/GetPendingDaysAsync/GetAllCardsAsync` 读这个标记，`BuildTodayPickCard` 出无 Rule 的一次性卡；升级时 `MigrateQuadrantTodayPickOnceAsync` 一次性把存量Ⅰ项补齐（配置键只跑一次）。字段随 proto `today_pick=22` 同步，服务端要重建重启。
- **目标/OKR**：`LocalGoal` 刻意很瘦（Title/Status/NextStep/SourceIdeaId/CurrentStepId/IsCurrent/StartedAt）——"累计投入/趋势全是查出来的，存下来会错"。`LocalGoalStep` 目标内任务（Status 0待办1进行2完成3放弃4阻塞）。OKR（12-16 讨论未动手）：缺中间层 KR（可量化结果+数值进度）；KR 目标值/进度必须查 SQLite+用户拍板，不让模型编。`GoalListPage` 目前未调用任何 AI。
- **问题本（R41，一题多答）**：`LocalQuestion`(questions) + `LocalAnswer`(answers, QuestionId 软引用) + `AnswerImageStore`(answer_images)。回答数/最近回答**现查不落库**。proto `QuestionService` 四 rpc，图走 `bytes`。`QuestionService` 做摘要+CRUD；列表页 `QuestionListPage`，详情 `QuestionDetailPage`（默认倒序可切正序、只给"🖼 有图片"标志点开走 `ArtifactViewPage`、右上角＋弹 `Controls/AnswerComposeSheet.cs`，语音留接口）。
- **复盘本（R43，照 `design/UI设计稿.xlsx`「复盘设计」表）**：`LocalReview`(reviews) + `LocalReviewItem`(review_items: ReviewId/Section 0目标1事实2差距3下一步/SortOrder/Title/Text) + `LocalChatTurn`(chat_turns: Role/HasImage/[Ignore]ImageBytes) + `ReviewChatImageStore`(chat_images)。四段用 Section int 不单建表。服务端 `ReviewStore`+`ReviewServiceImpl`（6 个同步 rpc + `ChatReview`），`AiPrompts.ReviewChat/ParseReviewChat`（纪律：只搬原话不编、一次一问、四段顺序、摘不出空着）。界面 `ReviewListPage`（卡片内嵌四段默认展开可点收起、每条 `#标题|文字` 就地编辑即落库同步）+ `ReviewChatPage`（[QueryProperty ReviewId]、一次一问、图片 MediaPicker+压缩、完成时按四段建条目+对话落库）。AI 断网→降级"这句没整理出来"，原话留着。**图片只占位**：能发能存能显示，DeepSeek 纯文本**看不懂图**（要真看懂须换多模态模型+改 DeepSeekClient 消息结构）。**语音留接口**（点了提示用输入法小麦克风）。聊天记录全存并同步。
- **AI 能力清单**：`AiServiceImpl` 8 个原有 RPC（SuggestNextSteps/DecomposeGoal/ReviewGoal/FindRepeatingEvaluations/CommentWeek/CommentGoal/ExtractEvents/ReviewEvents）+ R43 加 ChatReview。`ExtractEvents`(:512) 是"乱话→结构化卡"模子。`AiAssistService` 三规矩：用户显式触发 / 当天缓存 / 失败静默。`ai.json` endpoint=DeepSeek chat/completions model=`deepseek-flash`。
=======
- **系统配置中心（R31）**：`common/SysSet/` partial —— `SysConfigParam.define.cs` 只声明（`Keys`+`Defaults`+`LanguageType`），`SysConfigParam.cs` 只放行为（静态门面 `Get<T>/Set<T>/Remove` + `curLanguage` + `ToCultureCode`）。落盘走门面，`Preferences.Get/Set` 只准门面内部。键名字面值保持历史原样，新键先加 `Keys`。语言真值 `SysConfigParam.curLanguage`（setter 自动落盘），`languageExtention.instance` 只做渲染；`MauiProgram` 注册单例，页面别自己 `new`。待修：About 页 `IsAutoRecordMoneyOpen` 开关未落盘/无人读/不通知。
- **多语言实时刷新（R30/R31）**：`{Binding [key], Source={x:Static helper:languageExtention.instance}}` 不认 `PropertyChanged("Item[]")`；`setCulture` 必须发 `OnNotifyValueChanged(null)` 并设 `CultureInfo.CurrentUICulture`。自定义 ContentView 选中变化在 `SelectionChanged` 显式赋 BindableProperty。
- 服务端 **无状态**：AI 只做"读上下文的翻译官"，上下文客户端带，服务端不存不查（记录本身照常落库）。
- **新增可同步记录四件套**：① proto `service`+`message` ② 服务端 `XxxRow`+`XxxStore`+`XxxServiceImpl`+`Db.CreateTables/Migrate`+`Program.cs` 两处注册 ③ 客户端 `RecordExtentions.ToProto/ToLocal`、`RecordUploaders.XxxUploader`、`ServerConnection.NewXxxClient`、`MauiProgram`（store+uploader+`RecordSyncService<T>`+`Start()`）④ `RestoreService`（注入 store+恢复步骤+`CountLocalAsync`）+ 管理端页面。
- 本地存储 `LocalRecordStore<T>` + `KnownColumns` 迁移：**新增字段必须同时改 KnownColumns**（TEXT→''、数值→0 回填）。`GetAsync` 不存在，用 `GetAllAsync().FirstOrDefault()`。新表不需要 KnownColumns。
- 目录入口：`Services/RecordCatalog.cs`（路由常量）+ `AppShell.xaml.cs` 注册 + `MauiProgram` 注册 + 页面；概览卡片在 `Services/OverviewCatalog.cs` + `OverviewHubPage` 注入摘要服务。
- 三层对象：事件卡（事实）→ 问题卡（判据+试法+证据）→ 模式（影子层）。想法关系（R9）：衍生+矛盾两种边，`idea_links` 走四件套，软引用；落实成果=`LocalIdea.ArtifactUri`。信念（R8）=`IsBelief` 标记不另建表。
- AI 纪律：模型只想不负责事实——facts 空整卡丢弃；id 必须在请求清单内；单次最多 3 张卡。**AI 不许编**：只从原话摘、不建议不安慰不诊断。
- **自动时间片（R13）**：信号切段（亮屏/解锁/熄屏/90分钟超时）→ 候选标签 → 晚间"今日时间线"批量确认 → LocalBlock；v0 三件套（亮灭/应用/Wi-Fi），不碰定位；必须用户点「记入」才写（Status=0 留待下次）。
- **自动记账（R28）**：本地规则 `Services/PaymentRules.cs`（Preferences JSON）；`PaymentCapture.Parse()` 本地规则→内置关键词；设置页只查看/停用/删除，**不做关键词编辑框**。心跳用 `PaymentCapture.LastWalletNotificationAt`。
- **待办逾期口径（R36，覆盖 R33）**：一次性待办只在锚点那天铺卡，**逾期不天天铺进今日待办**，走"截止提醒"区+详情 5 步法。没显式 Deadline 不算逾期。别再按 R33 加回"延期铺到今天"。5 步法：①立刻做②缩小60分最小版(存 `ShrunkText`)③拆今天一小步(生成新待办)④改期⑤放弃。
- **目标/OKR**：`LocalGoal` 极瘦（Title/Status/NextStep/SourceIdeaId/CurrentStepId/IsCurrent/StartedAt），累计投入全是查出来的；`LocalGoalStep` Status 0待办1进行2完成3放弃4阻塞。OKR 未动手：缺 KR 中间层，KR 进度必须查 SQLite+用户拍板。`GoalListPage` 未调用 AI。
- **语音消息（R45）**：只装 `Plugin.Maui.Audio` 3.1.1（4.0.0 是 net9）；`builder.AddAudio()`，录音/播放纯本地。**不做 App 内自动转写**（CommunityToolkit.Maui 8.0.1 无 `RecognizeAsync`，9.x 强拉 Maui.Controls 9 冲突；`ListenAsync` 无 GMS 不可用），配文字交给输入法语音转文字。语音存 `chat_voices` 附属表（turn_id/audio/duration_ms），转写文字放 `ChatTurn.Text`；proto 用 `voice_mark`（避开 bytes `audio` 生成的 `HasAudio`）。
- **待办提醒（R46）**：`Plugin.LocalNotification` 11.1.4（12.x 升 net9）；`UseLocalNotification` + Android 渠道 `AndroidImportance.High`+振动，系统级 AlarmManager。提醒时刻存 `LocalTodoRule.ReminderMinutes`（逗号分隔偏移分钟），`TodoReminderService` 排/取消（FNV 稳定 hash 做 ID，禁用 `.NET GetHashCode`——每进程随机）。新建待办点提醒先 `SaveCoreAsync()` 自动保存拿 ideaId。口径：一次性=锚点日+DayTime，重复=窗口内每天只排未来30天。
- **问题本（R41）**：`LocalQuestion`+`LocalAnswer`(QuestionId 软引用)+`AnswerImageStore`；回答数现查不落库；proto `QuestionService` 四 rpc，图走 bytes；详情默认倒序可切正序、只给"🖼 有图片"标志、右上角＋弹 `Controls/AnswerComposeSheet.cs`。
- **复盘本（R43，照 `design/UI设计稿.xlsx`「复盘设计」）**：`LocalReview`+`LocalReviewItem`（Section 0目标1事实2差距3下一步）+`LocalChatTurn`（Role/HasImage/[Ignore]ImageBytes）+`ReviewChatImageStore`；服务端 `ReviewStore`+`ReviewServiceImpl`（6 同步 rpc+`ChatReview`）；`AiPrompts.ReviewChat/ParseReviewChat`（只搬原话、一次一问、四段顺序、摘不出空着）。`ReviewListPage`（内嵌四段就地编辑即落库）+`ReviewChatPage`（图片 MediaPicker+压缩；**图片只占位**，DeepSeek 纯文本看不懂图；语音 R45 已接真实录音）。AI 断网→降级"这句没整理出来"。
- **AI 能力清单**：`AiServiceImpl` 8 个原有 RPC + `ChatReview`。`ExtractEvents` 是"乱话→结构化卡"模子。`AiAssistService`：用户显式触发 / 当天缓存 / 失败静默。`ai.json` model=`deepseek-flash`。
>>>>>>> 751f7c7ac76ccc5cad8e4ce1c0f1ba00487c95d9

## MAUI 陷阱（踩过别再踩）

- `TapGestureRecognizer.Tapped` 的 sender 是被点的 View 不是识别器，参数从 `e.Parameter` 取。
- `ConfigureAwait(false)` 绝不能在 UI 事件处理器/OnNavigatedTo（后续 `GoToAsync` COMException）。
- `Button` 无 `Stroke`/`HorizontalTextAlignment`(CS0117)；`Border` 无 `CommandParameter`/`CornerRadius`（用 `StrokeShape = new RoundRectangle{...}`），传参用闭包捕获。
- `Grid.Children.Add(view,row,col)` 三参 code-behind 不可用(CS1501)；用 `Grid.SetRow/SetColumn`（别对 `Children[i]` 索引器结果调，先存局部变量）；`ColumnDefinitions = "*,*"` 字符串 code-behind 不可用。`Content.Add` 不行——先建局部 Grid 再赋 `Content`。
- `Border` 类名做字段名与控件同名歧义。
- `Platforms/Android` 里 `Application` 解析成 Controls.Application——用 `global::Android.App.Application.Context`；`Android.Resource.*` 会相对解析成自己的 Resource，用 `global::Android.Resource.Drawable.*`。
- Android 监听服务只用 C# 特性 `[Service]+[IntentFilter]`；系统回调绝不抛异常；`"android.settings.ACTION_NOTIFICATION_LISTENER_SETTINGS"` 用字符串常量避 CA1416。
- Launcher 自定义 scheme（obsidian://）Android 11+ 要 `<queries>`。
- `TimePicker` 无 `TimeSelected`（监听 `PropertyChanged` 过滤 `Time`）；`Editor` 无 `MinHeight` 用 `HeightRequest`；`Span` 必须显式 `TextColor`。
- 主输入框别 `AutoSize="TextChanges"`（每敲一字整页重布局）；用固定 `MinimumHeightRequest`。
- 折叠无 Expander：`TapGestureRecognizer` 切 `IsVisible` + ▸/▾。
- **ScrollView 不能放 VerticalStackLayout**（无限高→不滚）；用 `Grid RowDefinitions="Auto,*"` 包。
- 枚举要限定：`EditorAutoSizeOption.TextChanges`、`LayoutOptions.Fill`、`AndroidImportance.High`。
- Android 绑定名：`StartForeground` 第三参 `ForegroundService` 枚举；`Java.Lang.JavaSystem.CurrentTimeMillis()`；`ReceiverFlags` 顶级枚举；`ISensorEventListener.OnAccuracyChanged` 第二参 `SensorStatus`。
- MAUI **有原生拖放** `DragGestureRecognizer`+`DropGestureRecognizer`（Android 长按触发），但卡片同时有 Tap + 子级 Button/Tap 时 Android 上长按不稳（R47）。稳做法：卡片保留 Tap 展开，`#if ANDROID` 用平台 View `LongClickable=true` + 原生 `LongClick` → `StartDragAndDrop(ClipData)`（起拖后系统发 ACTION_CANCEL 不会误触点击），四格用原生 `View.IOnDragListener` 接落点（别再叠 MAUI DropGestureRecognizer）；`#else` 保留 MAUI Drag/Drop。id 用页面字段 + ClipData 双通道。
- Android 打包（R46 起）：`Plugin.LocalNotification` 拉新版 AndroidX 主包，MAUI 8 自带旧版 *Ktx 含同名类 → D8 `JAVA0000 defined multiple times`。csproj 里用 android 条件引用对齐 Ktx 版本（Collection 1.4.0.4 / Activity 1.9.0.3 / Fragment 1.7.0.2 / Lifecycle.* 2.7.0.4）。Android 编译建议 `JAVA_TOOL_OPTIONS="-Xmx2g" ... -m:1`。
- 状态卡控件：`Border`+`RoundRectangle`，圆点用 `●` Label；平台逻辑全 `#if ANDROID`（字段/枚举也包，否则 Windows CS0414）。
- proto2 坑：`optional bytes image` 自动生成 `HasImage`，跟自定义 `has_image` 撞名 CS0102 → 自定义字段改名 `image_mark`。`SoftDelete<T>` 用 `Find<T>` 要 `where T : class, new()`。

## 构建/运行

- 客户端运行中锁 exe（MSB3021/MSB3027 非代码错）。验证用 `-o obj/verify-build`；多目标加 `-p:TargetFramework=net8.0-windows10.0.19041.0`。
- Android 打包 java 退出 1 / XAGJS7014 = 内存耗尽。用 `JAVA_TOOL_OPTIONS="-Xmx1g" dotnet build ... -m:1`。
- 服务端/客户端都要重启才能吃到新 rpc / 新 XAML。

## 产品取向（用户明确表达过）

- **别在设置页做配置表单**：正解「就地学 + 集中管」（R28）。
- 讨厌表单感：交互围绕"一次点击/一段话"，细节收折叠区。
- 库必须随时可翻（全量+按天倒序+筛选），不能只给"今日切片"。
- 担心 AI 成本：显式触发不做后台自动跑。**AI 不许编**。
- 强调"先沟通再动手"：方案先过再写码，没想清的点先问。
- 别为习惯造工具（R24 冻结）：先问"你现在真在用类似的东西吗"。
- **复盘**是用户自认短板，形态该是**对话式引导**（一次一问），不是四框表单。
- 成果/图片（R39）：未落实小项不得留成果入口；`ArtifactKind` 0文字链接/1图片/2语音占位；图单开 `artifact_images` 附属表（JPEG BLOB），Android 压长边1080/JPEG75 抹 EXIF，proto 走 bytes，gRPC 限 16MB。
