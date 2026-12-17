# PersonalHub 项目长期记忆

## 架构约定

- **系统配置中心（R31 定案，全迁）**：`PersonalHub.Client/common/SysSet/` 下 partial 分工——`SysConfigParam.define.cs` 只放声明（`Keys` 全项目落盘键名 + `Defaults` + `LanguageType`），`SysConfigParam.cs` 只放行为（静态门面 `Get<T>/Set<T>/Remove` + `curLanguage` + `ToCultureCode`）。全项目落盘都经门面，Grep `Preferences.Get/Set` 只允许门面内部 3 处。键名字面值保持历史原样（改键=老用户配置丢失），新键先加进 `Keys`。调度统一≠存储合一：运行状态（番茄钟/同步/缓存）走门面但保留各自键与节奏，不做全量 State 序列化（番茄钟每秒写 13 键会拖主线程）。语言真值在 `SysConfigParam.curLanguage`（setter 自动落盘），`languageExtention.instance` 只是渲染层：`App` 构造时 `setCulture(ToCultureCode(sysConfig.curLanguage))` 对齐，About 切换写 config + setCulture 各一次。`MauiProgram` 注册 `AddSingleton<SysConfigParam>()`，别让页面自己 `new`。另：About 页 `IsAutoRecordMoneyOpen` 开关目前是三个断点——自动属性 setter 不落盘 + 全项目无业务读它 + 不实现 INotifyPropertyChanged（12-14 诊断，待修）。
- **多语言实时刷新（R30/R31 定案）**：MAUI 索引器绑定 `{Binding [key], Source={x:Static helper:languageExtention.instance}}` **不认 `PropertyChanged("Item[]")`**（实测 + dotnet/maui#21181，编译绑定/Release 尤其明显）。切语言时 `setCulture` 必须发 `OnNotifyValueChanged(null)`（=所有属性变了，强制 [key] 重取）才刷新；`"Item[key]"` 也可但编译绑定有坑。另设 `CultureInfo.CurrentUICulture`。英文卫星 DLL 正常，资源层通常不是问题。自定义 ContentView 的"选中变化通知外部"要在 `SelectionChanged` 里显式赋值 BindableProperty，别只靠 TwoWay 回写时序。
- 服务端（PersonalHub.Server）保持**无状态**：AI 只做"读上下文的翻译官"，问题/模式清单由客户端随请求带上，服务端不存不查、不加表。例外（R7.2）：问题卡作为普通记录落服务端（`problems` 表 + `ProblemService`），但 AI 仍无状态。
- **新增一类「可同步记录」固定四件套**：① proto `service`+`message` ② 服务端 `XxxRow`+`XxxStore`+`XxxServiceImpl`+`Db.CreateTables`/`Migrate`+`Program.cs` 两处注册 ③ 客户端 `RecordExtentions.ToProto`、`RecordUploaders.XxxUploader`、`ServerConnection.NewXxxClient`、`MauiProgram` 注册 uploader + `RecordSyncService<T>` + `Start()` ④（可选）`RestoreService` 恢复步骤 + 管理端页面。
- 管理端页面模板照 `PersonalHub.Server/Pages/Ideas/Index.cshtml(.cs)`：card / kpis / filters / grid 四段，一次渲染上限 300 条，不做分页器。
- 本地存储 `LocalRecordStore<T>` + `KnownColumns` 迁移补列；新增字段必须同时改 KnownColumns，否则老库读不到。NULL 回填按列类型：TEXT 回 ''、数值回 0（曾一律回 0，TEXT 老行变字符串 "0"）。
- 目录入口统一在 `PersonalHub.Client/Services/RecordCatalog.cs`：加一种记录只改这里 + AppShell 一行路由 + MauiProgram 一行注册 + 一个录入页。
- 三层对象：事件卡（事实）→ 问题卡（判据+试法+证据）→ 模式（影子层，v2 再真关联）。
- 想法关系（R9）：**衍生**（方向有意义）+ **矛盾**（对称）两种边，`idea_links` 表走完整四件套；软引用（端点删了边不删，显示"已不在库"）。落实成果 = `LocalIdea.ArtifactUri`（obsidian:// URI，照 GoalId 模子，**不进边表**）。将来模式证据真关联 = 边表加 kind=2。带类型的边别贪多：边本身比边的分类值钱。
- 信念（R8）= 想法上加 `IsBelief` 标记，不另建表；已上服务端同步（proto 加 is_belief/practice_count/last_practiced_at/is_voided/voided_at 五字段），换机恢复不丢。入口在「⋯」菜单「升为信念」，纯标记不跳页。
- 训练纪律：模型只负责想，不负责事实——facts 空则整卡丢弃；id 必须在请求清单内；单次最多 3 张卡。
- **自动时间片（R13 v0 已交付，双端 0 错误）**：信号自动切段→候选标签→晚间"今日时间线"页批量确认→写 LocalBlock（StartedAt/EndedAt 从此有真值，日历视图前置）。复用 R12 捕获→待确认→确认模式。v0=保守三件套（屏幕亮灭 broadcast + 应用使用统计 + Wi-Fi 状态），加速度/蓝牙 v1，**定位不碰**。切片引擎 v0 纯规则，人工确认=标注回流，攒够 v1 端上手写轻量分类（不上云）。R31 废弃"关页自动入库"：必须用户显式点「记入」或「剩下的按候选全部入库」才写，没处理的段留 Status=0 下次还在。全局触摸流不可行。切片引擎信号驱动（`SegmentCapture.HandleSignal`，只有亮屏/解锁/熄屏/90 分钟超时切段），改设置不重算已有数据；`MovedMeters` 改读 TimelineSettings，但系统层 minDistance 在服务注册时定死，要重启服务才完全生效。
- **自动记账规则（R28）**：人工教一次→本地规则，R12「捕获→待确认→确认」标注回流的第二个实例。规则 = 通知原文挖掉所有数字的骨架 + 金额索引（通知常有第二个营销金额）+ 方向 + 来源；`Services/PaymentRules.cs` 存 Preferences+JSON，纯本地、不进同步四件套。`PaymentCapture.Parse()` 顺序：本地规则 → 内置关键词清单；设置页只查看/停用/删除，**不做关键词编辑框**。内置清单故意不补「支出」等词：保持"人点一次才学"的显式授权。
- `wallet_probes` 探针表 R28 起**只留疑似支付**（含金额或支付词），微信聊天消息不进表；假开检测不能再拿 `probes[0].NotifiedAt` 当心跳，改用 `PaymentCapture.LastWalletNotificationAt`（进程内时间戳，任意钱包包名通知都更新、只记时间不记内容）。凡靠"最近有没有通知"判断服务死活，都用这个心跳。
- **待办逾期口径（R36 定案，覆盖 R33）**：一次性待办只在锚点那天铺一次卡，**逾期项不再天天铺进"今日待办"**，改在"截止提醒"区集中呈现、进详情页走 5 步法。没显式设 Deadline 的待办一律不算逾期（录入日 RoundStart 不是截止日）、不进截止提醒区，只在四象限/库里找得到。R33 曾加的"延期持续铺到今天"已被用户明确反转（"逾期别显示、只显示今天"）——**别再按 R33 加回去**。5 步法是用户原创（①立刻做 ②缩小到60分最小版 ③拆今天一小步 ④改期选新时间 ⑤放弃；金句"对事实诚实，对自己温和，对下一步严格"），②存 `todo_rules.ShrunkText`（不覆盖原文），③生成独立新待办（无父子关系）。
- **目标/OKR**：`Data/LocalRecord.cs:338` 的 `LocalGoal` 刻意很瘦，只存 Title/Status/NextStep/SourceIdeaId/CurrentStepId/IsCurrent/StartedAt——"累计投入/最后活动/四周趋势全是查出来的，存下来会错"。`LocalGoalStep` 是目标内任务（Deadline/EstimateMin/PieceCode/ArtifactUri/Status 0待办1进行2完成3放弃4阻塞）。OKR 讨论（12-16，未动手）：项目已有 O（LocalGoal）和任务（LocalGoalStep），缺中间层 KR（可量化结果 + 数值进度）；AI 只把模糊目标拆成候选 O/KR 文字，KR 的目标值/当前进度/达成判定必须代码查 SQLite + 用户拍板，绝不让模型编。`GoalListPage` 目前**没调用任何 AI**——AI 能力建好了没接到目标页。

## MAUI 陷阱（踩过别再踩）

- `TapGestureRecognizer.Tapped` 的 sender 是被点的 View，不是识别器；CommandParameter 只能从 `e.Parameter` 取（写 `sender is TapGestureRecognizer` 会静默失败）。
- `ConfigureAwait(false)` 绝不能出现在 UI 事件处理器/OnNavigatedTo 里，后续 `GoToAsync` 会 COMException。
- `Button` 没有 `Stroke`、没有 `HorizontalTextAlignment`（CS0117）——对齐用 HorizontalOptions + Padding，胶囊用 BackgroundColor + CornerRadius。
- `Grid.Children.Add(view,row,col)` 三参重载在 code-behind 不可用（CS1501）；用 `Grid.SetRow/SetColumn` 再 `Children.Add`，或 `grid.Add(view,row,col)` 扩展方法。
- `Border` 没有 `CommandParameter`（CS0117）——手势传参用**闭包捕获**（sender 归属版本间有差异，不赌版本）；也没有 `CornerRadius`（CS0117），圆角走 `StrokeShape = new RoundRectangle { CornerRadius = 4 }`。
- Platforms/Android 的 C# 里 `Application` 会解析到 `Microsoft.Maui.Controls.Application`（无 Context）——用 `global::Android.App.Application.Context`。
- Android 监听类服务（NotificationListenerService 等）：只用 C# 特性 `[Service(...)]`+`[IntentFilter]` 声明，.NET Android 自动合并 manifest，手写节点会撞车。系统绑定服务回调里绝不抛异常（可能被解绑，静默失效）。
- `Settings.ActionNotificationListenerSettings` 标注 API 22+（CA1416）；用常量字符串 `"android.settings.ACTION_NOTIFICATION_LISTENER_SETTINGS"` 全版本通用。
- Launcher 打第三方自定义 scheme（obsidian://）Android 11+ 必须在 Manifest 声明 `<queries>`，否则包可见性查询永远为空（TryOpenAsync 返回 false）。新手机端功能要过平台差异清单。
- `TimePicker` 没有 `TimeSelected` 事件（XAML 报 XFC0009）；监听 `PropertyChanged` 过滤 `Time`。
- `Span` 必须显式给 `TextColor`，否则深色主题浅字压浅底=没字。`Editor` 没有 `MinHeight`，限高用 `HeightRequest`。
- 主输入框别用 `AutoSize="TextChanges"`：每敲一字整页重布局，Windows 上光标滚出视野（用户"输入难受"元凶）。用固定 `MinimumHeightRequest`，超了框内滚动。
- 折叠没有现成 Expander：`TapGestureRecognizer` 切 `IsVisible` + 箭头 ▸/▾ 换向。
- **ScrollView 不能放进 VerticalStackLayout**：StackLayout 给子元素无限高约束 → ScrollView 按内容全高测量、永远不滚，超出高度直接被裁（2026-12-17 日历待办面板"列表滑不动"根因）。要「固定头 + 可滚内容」用 `Grid RowDefinitions="Auto,*"` 包（CalendarTodoPage 的 Sheet）。
- 枚举要限定：`EditorAutoSizeOption.TextChanges`、`LayoutOptions.Fill`；布局/图形枚举多在 `Microsoft.Maui.Layouts`（`FlexWrap/FlexJustify`、`AbsoluteLayoutFlags`，CS0103 别瞎找）。
- Android 绑定名（2026-11-24 R13 踩）：`ForegroundServiceType`/`StartForeground` 第三参是 `Android.Content.PM.ForegroundService` 枚举（specialUse=0x40000000，具名成员 API 34+，写数值避 CA1416）；`SystemClock.CurrentTimeMillis` 不存在 → `Java.Lang.JavaSystem.CurrentTimeMillis()`；`ReceiverFlags` 是顶级枚举不在 Context 里（NotExported=4，API 33+ 才显式给）；`CheckOpNoThrow` 返回 `AppOpsManagerMode`，比较用 `AppOpsManagerMode.Allowed`。
- Android 绑定名补充（2026-11-25 R14.5 踩）：`ISensorEventListener.OnAccuracyChanged` 第二参是 `SensorStatus`（非 SensorAccuracy）；`RegisterListener` 第三参绑定为 `SensorDelay`，传自定义微秒值直接 `(SensorDelay)500000` 强转（原生接受任意 int）；**在 `Platforms/Android` 命名空间下 `Android.Resource.*` 会被相对解析成 `PersonalHub.Client.Platforms.Android.Resource`（CS0234），必须写 `global::Android.Resource.Drawable.*`**（PomodoroForegroundService 踩了，SegmentForegroundService 在 `PersonalHub.Client` 命名空间没踩）。`VisualElement.Unloaded` 事件 .NET 8 可用（退订静态事件）。
- MAUI **有原生拖放**：`DragGestureRecognizer`+`DropGestureRecognizer`，Android 长按天然触发（QuadrantPage.xaml.cs 已跑通"长按拖走换格"，R17 时间线合并复用）。别凭"框架没有 X"估自研工作量——先搜本仓库有没有跑通的用法（2026-11-27 教训）。
- MAUI 状态卡控件干净做法（12-14 复用点）：XAML 用 `Border`+`RoundRectangle`，圆点用 `●` 字符 Label，Button 用 HorizontalOptions+Padding；平台专属逻辑一律 `#if ANDROID` 包 code-behind，XAML 照常渲染；字段/枚举只在 Android 分支用的，声明也要一起 `#if ANDROID` 包，否则 Windows 目标报 CS0414。

## 构建/运行

- 客户端运行中锁 exe（MSB3021/MSB3027 只是复制失败，非代码错）。验证用 `-o obj/verify-build` 输出独立目录；多目标工程加 `-p:TargetFramework=net8.0-windows10.0.19041.0`，否则 ios 目标抢 runtimeconfig.json 报 MSB4018（非代码错）。
- Android 打包 java 退出码 1 / XAGJS7014 OutOfMemory = 页面文件/内存耗尽（非代码错，R12/R17 遇到）。连败用 `JAVA_TOOL_OPTIONS="-Xmx1g" dotnet build ... -m:1`（限 JVM 堆 + 串行，有 XA0033 警告但 0 错误）；tasklist/Get-Process 被安全策略拦，用 Python ctypes GlobalMemoryStatusEx 查水位。
- 服务端/客户端都要重启才能吃到新 rpc 与新 XAML。

## 产品取向（用户明确表达过）

- 问"能不能结合设置调一下"时**别在设置页做配置表单**：设置页离现场太远，人对着空输入框想不起数据长什么样。正解「就地学 + 集中管」——在现场（原文/卡片旁）一次点击把样本学成规则，设置页只列规则/停用/删除（R28 自动记账规则，用户拍板推荐项）。
- 讨厌表单感："8 字段表单换个马甲"=不合格。交互围绕"一次点击/一段话"，细节收进折叠区。
- 库必须随时可翻（照想法库模子：全量 + 按天倒序 + 筛选），不能只给"今日切片"。
- 担心 AI 成本，AI 调用要用户显式触发，不做后台自动跑。
- 强调"先沟通再动手"：方案先过一遍，点头再写代码。
- 阅读批注讨论（2026-11-10）：真痛点是"能不能坚持阅读"，不是缺工具。**别为习惯造工具**——功能等真实攒了痛点再做；批注卡方案（摘录+出处+一句话反应+指向信念，三种落点印证/修正/新增）已冻结未做。
- R24 习惯打卡（2026-11-30）：**整轮冻结，一行没写**。用户拿豆包完整打卡方案来问，跑完两个真实用例后自己醒悟（"行为模式功能我也没坚持用"）当场砍掉。教训：**用户拿现成方案来讨论时，第一句该问"你现在真的在用类似的东西吗"，而不是顺着方案挑口径/选阶段/定阈值**。现有 patterns/practices 已含习惯骨架（Habit Loop + InferStage + WeekStreak），任何"再加一层习惯系统"提议先用使用率事实挡回去。
- **成果与图片（R39 定案）**：成果是「落实」的附属信息，**未落实的小项绝不能有留成果入口**（想法库 ⋯ + 四象限两处操作条都按 idea.Done 闸门）。一条成果三选一：`ArtifactKind` 0文字链接/1图片/2语音占位（语音只摆图标、明确告知没实现）；文本框语义随类型变——文字类=链接/内容，图片语音类=说明；老 `ArtifactUri` 兼容保留并双写。图片**单开 `artifact_images` 表**（idea_id + JPEG BLOB），不进 ideas 主表（sqlite-net 读整行会拖 BLOB）；Android 原生压缩长边1080/JPEG75，抹 EXIF，不引 SkiaSharp。图片**随想法走同步**：proto Idea 加 artifact_kind/text/image(bytes)（不转 base64），IdeaUploader 从图片表装载到 `[Ignore]` 瞬态字段，RestoreService 写回图片表；服务端 ideas 加三列，gRPC `MaxSend/MaxReceive` 调到 16MB（默认 4MB 批量带图会爆）。服务端需重建重启才生效。时间概览的卡片点开是四 tab 就地面板（标签/时长/目标/备注），**没有记入/忽略**——那是时间线确认页的动作，别混进来。
