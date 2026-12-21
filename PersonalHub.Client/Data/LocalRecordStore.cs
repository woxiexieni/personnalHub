using System.Collections.Concurrent;
using System.Reflection;
using PersonalHub.Client.Services;
using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 本地 SQLite 库的封装（账单表 / 事件反思表共用一个库文件）。
    ///
    /// 这是"离线优先"的地基：所有录入先落到这里，界面一律从这里读；
    /// 联网上传只是把 Synced=false 的记录搬去服务端，不阻塞用户操作。
    ///
    /// R1 起本地保留「最近 30 天 + 全部未同步」。本地这份只是**可丢弃的副本**，
    /// 任何时候删掉都能从服务端重建 —— 所以清理策略可以很笨（见 RecordLocalQueries.PruneLocalCacheAsync）。
    ///
    /// 懒初始化（首次访问才建表 + 迁移），避免 App 启动时做 IO。
    /// </summary>
    public class LocalRecordStore<T> where T : LocalRecordBase, new()
    {
        /// <summary>
        /// 历史库补列清单。
        ///
        /// 为什么不用 sqlite-net 的自动迁移：CreateTable 给老表补出来的是「可空、无默认值」，
        /// 老行会是 NULL，而 `WHERE Deleted = 0` 匹配不到 NULL —— 结果是老账在新版本里全部消失。
        /// 这里显式 ALTER 带 DEFAULT，并把可能残留的 NULL 回填掉。
        /// </summary>
        private static readonly (string Table, string Column, string Ddl)[] KnownColumns =
        {
            ("records",       "Direction", "INTEGER NOT NULL DEFAULT 0"),
            ("records",       "UpdatedAt", "INTEGER NOT NULL DEFAULT 0"),
            ("records",       "Deleted",   "INTEGER NOT NULL DEFAULT 0"),
            ("ThingsRecords", "UpdatedAt", "INTEGER NOT NULL DEFAULT 0"),
            ("ThingsRecords", "Deleted",   "INTEGER NOT NULL DEFAULT 0"),

            // R6.1：想法「已落实」。ideas 表是 R6 建的，手机上已经有一批行，
            // CreateTable 补出来的列是「可空、无默认值」→ 老行是 NULL →
            // 读进 bool / long 属性会直接抛异常（不是悄悄变 false）。必须显式补 DEFAULT 并回填。
            ("ideas",         "Done",      "INTEGER NOT NULL DEFAULT 0"),
            ("ideas",         "DoneAt",    "INTEGER NOT NULL DEFAULT 0"),

            // R7.1：事件卡挂问题卡。老行补空串，避免 NULL 穿到字符串字段。
            ("ThingsRecords", "ProblemId", "TEXT NOT NULL DEFAULT ''"),

            // R7.2：问题卡加分类标签（与事件卡共用词表）。老行补空串。
            ("problems",      "Tag",       "TEXT NOT NULL DEFAULT ''"),

            // R8：想法「升成信念」+ 拼词练习计数。老行补 0（bool / int / long 都读得动）。
            ("ideas",         "IsBelief",       "INTEGER NOT NULL DEFAULT 0"),
            ("ideas",         "PracticeCount",  "INTEGER NOT NULL DEFAULT 0"),
            ("ideas",         "LastPracticedAt","INTEGER NOT NULL DEFAULT 0"),

            // R8.2：想法「作废」。老行补 0。
            ("ideas",         "IsVoided",  "INTEGER NOT NULL DEFAULT 0"),
            ("ideas",         "VoidedAt",  "INTEGER NOT NULL DEFAULT 0"),

            // R9：想法「落实成果」链接。老行补空串，避免 NULL 穿到字符串字段。
            ("ideas",         "ArtifactUri", "TEXT NOT NULL DEFAULT ''"),

            // R39：成果类型 + 说明/链接文字。老行补 0 / 空串：老链接靠 ArtifactUri 继续显示。
            ("ideas",         "ArtifactKind", "INTEGER NOT NULL DEFAULT 0"),
            ("ideas",         "ArtifactText", "TEXT NOT NULL DEFAULT ''"),

            // R11：计划行动二次分类 + 四象限。
            // Important 的默认值是 **1** 而不是 0：ALTER TABLE ADD COLUMN 带 DEFAULT
            // 会给所有老行一次性填上这个值，等于"默认落 Ⅱ（重要不紧急）"。
            // 这正是我们要的 —— 老数据不需要人一条条归档，30 天没人碰会自己落 Ⅳ。
            ("ideas",         "PlanKind",  "INTEGER NOT NULL DEFAULT 0"),
            ("ideas",         "Urgent",    "INTEGER NOT NULL DEFAULT 0"),
            ("ideas",         "Important", "INTEGER NOT NULL DEFAULT 1"),
            ("ideas",         "TouchedAt", "INTEGER NOT NULL DEFAULT 0"),

            // R45：拖进Ⅰ = 「今天做」。老行补空串（TEXT 列回填 0 会变成字符串 "0"，被当成有效日期）。
            ("ideas",         "TodayPick", "TEXT NOT NULL DEFAULT ''"),

            // R16：目标来源 / 当前小项，时间块关联小项。老目标保留空来源。
            ("goals",         "SourceIdeaId", "TEXT NOT NULL DEFAULT ''"),
            ("goals",         "CurrentStepId", "TEXT NOT NULL DEFAULT ''"),
            ("goals",         "KeyResultsJson", "TEXT NOT NULL DEFAULT ''"),
            ("goals",         "PhasePlanJson", "TEXT NOT NULL DEFAULT ''"),
            ("blocks",        "GoalStepId", "TEXT NOT NULL DEFAULT ''"),

            // R18：小项 deadline / 原因 / 成果链接 / 完成时刻。
            // 按类型回填：数值回 0、TEXT 回 ''（老坑：TEXT 一律回 0 会变成字符串 "0"）。
            ("goal_steps",    "Deadline",     "INTEGER NOT NULL DEFAULT 0"),
            ("goal_steps",    "Reason",       "TEXT NOT NULL DEFAULT ''"),
            ("goal_steps",    "ArtifactUri",  "TEXT NOT NULL DEFAULT ''"),
            ("goal_steps",    "CompletedAt",  "INTEGER NOT NULL DEFAULT 0"),
            ("goal_steps",    "DefinitionOfDone", "TEXT NOT NULL DEFAULT ''"),
            ("goal_steps",    "Phase",        "INTEGER NOT NULL DEFAULT 0"),

            // R14.5：时间片特征列（运动状态 / Wi-Fi 身份）。老行补空串。
            // 这两列是切片引擎 v0.5 的输入 —— Wi-Fi 先验（这个 Wi-Fi 下你常干什么）就存在这。
            ("pending_segments", "Motion", "TEXT NOT NULL DEFAULT ''"),
            ("pending_segments", "Wifi",   "TEXT NOT NULL DEFAULT ''"),

            // R17：时间片处理完成时刻（确认页灰卡"隔天清空"的显示过滤依据）。老行补 0。
            ("pending_segments", "ConfirmedAt", "INTEGER NOT NULL DEFAULT 0"),

            // R35：时间片备注（确认页「备注」按钮改完直接落库）。老行补空串。
            ("pending_segments", "Note", "TEXT NOT NULL DEFAULT ''"),

            // R32.1：打卡达标后的"领奖"轮次。老规则补 0（= 从没领过，达标时会重新出现领奖按钮）。
            ("todo_rules", "RewardClaimedRound", "INTEGER NOT NULL DEFAULT 0"),

            // R36：逾期 5 步法②「缩小」的 60 分最小版正文。老规则补空串（= 没缩过，显示原文）。
            ("todo_rules", "ShrunkText", "TEXT NOT NULL DEFAULT ''"),

            // R48：回答语音时长。老回答补 0（= 没有语音）。音频本体在 answer_voices 表。
            ("answers", "VoiceDurationMs", "INTEGER NOT NULL DEFAULT 0"),
        };

        /// <summary>
        /// 同一个库文件只开一个连接。
        ///
        /// 以前是每个 Store（账单 / 反思 / 时间块 / 目标 / 计划 / 模式 / 练习）各开一个，
        /// 同一个库上挂 7~8 个 SQLiteAsyncConnection：每个都要各自打开文件、各自跑一次
        /// CreateTable + 迁移查询。冷启动/首次进页面时这些开销叠加，正是"要等七八秒"的主要来源。
        /// 连接本身是线程安全的（内部排队），共享没有副作用。
        /// </summary>
        private static readonly ConcurrentDictionary<string, SQLiteAsyncConnection> SharedConnections = new();

        private readonly SQLiteAsyncConnection _db;//共享数据库连接
        private readonly SemaphoreSlim _initGate = new(1, 1);//SemaphoreSlim是异步锁。lock是同步锁，new(1,1) 1：初始可用信号量。1：允许执行最大个数
        private bool _ready;

        public LocalRecordStore(string dbPath)
        {
            _db = Shared(dbPath);
        }

        /// <summary>
        /// 同一个库文件共用一条连接。成果图片表等非 LocalRecordStore&lt;T&gt; 的附属表也走这里，
        /// 避免再开一条 SQLiteAsyncConnection（冷启动多连接是历史上的"进页面等七八秒"元凶）。
        /// </summary>
        public static SQLiteAsyncConnection Shared(string dbPath) =>
            SharedConnections.GetOrAdd(Path.GetFullPath(dbPath), p => new SQLiteAsyncConnection(
                p,
                SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.SharedCache));

        /// <summary>本 store 对应的表名（raw SQL 用）。</summary>
        public string TableName =>
            typeof(T).GetCustomAttribute<TableAttribute>()?.Name ?? typeof(T).Name;

        /// <summary>确保本地库与表已就绪（懒初始化，内部并发安全）。</summary>
        public async Task EnsureReadyAsync()
        {
            if (_ready) return;

            await _initGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!_ready)
                {
                    await _db.CreateTableAsync<T>().ConfigureAwait(false);
                    await MigrateAsync().ConfigureAwait(false);
                    _ready = true;
                }
            }
            finally
            {
                _initGate.Release();//异步资源释放
            }
        }

        // ============================================================
        // 迁移
        // ============================================================

        private async Task MigrateAsync()
        {
            var tables = (await _db.QueryAsync<SqlNameRow>(
                    "SELECT name FROM sqlite_master WHERE type = 'table'").ConfigureAwait(false))
                .Select(x => x.name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var m in KnownColumns)
            {
                if (!tables.Contains(m.Table)) continue;

                var cols = (await _db.QueryAsync<SqlNameRow>($"PRAGMA table_info({m.Table})").ConfigureAwait(false))
                    .Select(x => x.name)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                if (cols.Contains(m.Column))
                {
                    // 列在但可能有 NULL（自动补列遗留）。文本列回填空串、数值列回填 0 ——
                    // 给 TEXT 回填 0 会让老行读出来是字符串 "0"
                    //（比如 ArtifactUri="0" 会被当成一个假链接、ProblemId="0" 永远匹配不上）。
                    string fill = m.Ddl.StartsWith("TEXT", StringComparison.OrdinalIgnoreCase) ? "''" : "0";
                    await _db.ExecuteAsync($"UPDATE {m.Table} SET {m.Column} = {fill} WHERE {m.Column} IS NULL")
                        .ConfigureAwait(false);
                }
                else
                {
                    await _db.ExecuteAsync($"ALTER TABLE {m.Table} ADD COLUMN {m.Column} {m.Ddl}")
                        .ConfigureAwait(false);
                }
            }
        }

        // ============================================================
        // 写
        // ============================================================

        /// <summary>写入一条本地记录。返回受影响行数（1 = 成功）。</summary>
        /// 使用sqlite的SQLite-net-pcl实现增删查改

        public async Task<int> InsertAsync(T record)
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            return await _db.InsertAsync(record).ConfigureAwait(false);
        }

        /// <summary>按主键覆盖写入（镜像同步用：服务端版本覆盖本地）。</summary>
        public async Task<int> UpsertAsync(T record)
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            return await _db.InsertOrReplaceAsync(record).ConfigureAwait(false);
        }

        /// <summary>按主键更新（编辑已有记录用）。</summary>
        public async Task<int> UpdateAsync(T record)
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            return await _db.UpdateAsync(record).ConfigureAwait(false);
        }

        /// <summary>按主键物理删除。只用于「从未同步过」的记录，见 RecordEntryPage 的删除逻辑。</summary>
        public async Task<int> DeleteAsync(string id)
        {
            await EnsureReadyAsync().ConfigureAwait(false);

            // 成果图单开一张表，想法物理删除时要顺手清掉 —— 不然永远没人读得到这张图，
            // 变成只占空间的孤儿行。表可能还没被创建过（从没留过图），失败静默忽略即可。
            if (typeof(T) == typeof(LocalIdea))
            {
                try { await _db.ExecuteAsync("DELETE FROM artifact_images WHERE idea_id = ?", id).ConfigureAwait(false); }
                catch { }
            }

            return await _db.DeleteAsync<T>(id).ConfigureAwait(false);
        }

        /// <summary>把指定的记录标记为"已同步"。只有服务端确认接收的 id 才应传进来。</summary>
        public async Task MarkSyncedAsync(IEnumerable<string> ids, long syncedAtMs)
        {
            await EnsureReadyAsync().ConfigureAwait(false);

            foreach (var id in ids)
            {
                var row = await _db.FindAsync<T>(id).ConfigureAwait(false);
                if (row == null) continue;

                row.Synced = true;
                row.SyncedAt = syncedAtMs;
                await _db.UpdateAsync(row).ConfigureAwait(false);
            }
        }

        // ============================================================
        // 恢复（服务端 → 本地，全量补回）
        // ============================================================

        /// <summary>
        /// 把服务端的一批记录合并进本地。**只补不删**，按版本号决定谁覆盖谁。
        ///
        /// 三条规则，顺序很重要：
        ///   1. 本地没有 → 直接插入（这就是"换机/重装后数据回来"的唯一来源）
        ///   2. 本地有但 Synced=false → 跳过。那说明本地这份还没传上去，
        ///      用服务端的旧版本覆盖它 = 用户刚记的东西凭空消失。
        ///   3. 本地有且已同步 → 谁的 UpdatedAt 新听谁的。
        ///
        /// 为什么和现有的 *MirrorService 不合并：
        /// 镜像的职责是「对齐最近 30 天」（带墓碑、会清理窗口外的副本），
        /// 恢复的职责是「把历史全部搬回来」（不带墓碑、绝不删除）。
        /// 两件事混在一起，就会出现"刚恢复完就被清理规则删掉"这种事。
        /// </summary>
        public async Task<RestoreStats> RestoreAsync(IReadOnlyList<T> remote, long syncedAtMs)
        {
            await EnsureReadyAsync().ConfigureAwait(false);

            int added = 0, updated = 0, kept = 0;

            foreach (var r in remote)
            {
                if (string.IsNullOrEmpty(r.Id)) continue;

                var local = await _db.FindAsync<T>(r.Id).ConfigureAwait(false);

                if (local is null)
                {
                    r.Synced = true;
                    r.SyncedAt = syncedAtMs;
                    await _db.InsertAsync(r).ConfigureAwait(false);
                    added++;
                    continue;
                }

                // 本地待上传 = 本地是更新的那份，不能碰
                if (!local.Synced)
                {
                    kept++;
                    continue;
                }

                long remoteVersion = (r as IVersioned)?.UpdatedAt ?? 0;
                long localVersion = (local as IVersioned)?.UpdatedAt ?? 0;

                if (remoteVersion > localVersion)
                {
                    r.Synced = true;
                    r.SyncedAt = syncedAtMs;
                    await _db.InsertOrReplaceAsync(r).ConfigureAwait(false);
                    updated++;
                }
                else
                {
                    kept++;
                }
            }

            return new RestoreStats(added, updated, kept, remote.Count);
        }

        /// <summary>本地这一类记录的总条数（含墓碑，用来判断"这台设备是不是空的"）。</summary>
        public async Task<int> CountAllAsync()
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            return await _db.Table<T>().CountAsync().ConfigureAwait(false);
        }

        // ============================================================
        // 读
        // ============================================================
        public async Task<T?> FindAsync(string id)
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            return await _db.FindAsync<T>(id).ConfigureAwait(false);
        }

        /// <summary>取某个自然日（固定 UTC+8，与服务端统计口径一致）的记录，按时间倒序。</summary>
        public async Task<List<T>> GetByLocalDateAsync(DateTime localDate)
        {
            var day = Period.StartOfDay(new DateTimeOffset(localDate));
            return await GetByRangeAsync(day.ToUnixTimeMilliseconds(), day.AddDays(1).ToUnixTimeMilliseconds())
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 取 [from, to) 区间内的记录（按"归天时间"过滤）。
        ///
        /// 为什么在内存里过滤而不是写 SQL：
        /// 泛型 T 的归天字段名不同（账单是 SpentAt、事件是 OccurredAt），
        /// 拼 SQL 需要类型判断；而 30 天最多几百行，内存过滤完全够用，还不会写错字段名。
        /// </summary>
        public async Task<List<T>> GetByRangeAsync(long from, long to, bool includeDeleted = false)
        {
            await EnsureReadyAsync().ConfigureAwait(false);

            var all = await _db.Table<T>().ToListAsync().ConfigureAwait(false);
            return all
                .Where(r => includeDeleted || !IsDeleted(r))
                .Where(r => r.DayTimestamp >= from && r.DayTimestamp < to)
                .OrderByDescending(r => r.DayTimestamp)
                .ToList();
        }

        /// <summary>取所有待同步（Synced=false）的记录。包含"待上传的墓碑"，它们也需要发给服务端。</summary>
        public async Task<List<T>> GetUnsyncedAsync()
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            return await _db.Table<T>()
                .Where(r => r.Synced == false)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        /// <summary>待同步条数。</summary>
        public async Task<int> CountUnsyncedAsync()
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            return await _db.Table<T>()
                .Where(r => r.Synced == false)
                .CountAsync()
                .ConfigureAwait(false);
        }

        /// <summary>
        /// R22 双机防串库：把本表所有行（含墓碑）全部置回待同步。
        ///
        /// 用途：客户端发现连到了另一个服务端实例（换了库），本地这些行在新库里
        /// 可能根本不存在 —— 全量对账一遍，新库才追得上本地。
        ///
        /// 幂等：重复执行无副作用。还有一层保护作用：镜像/恢复的合并规则是
        /// 「Synced=false 的行绝不被服务端版本覆盖」，先标记，旧库数据就盖不掉新数据。
        /// </summary>
        public async Task MarkAllUnsyncedAsync()
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            await _db.ExecuteAsync($"UPDATE \"{TableName}\" SET Synced = 0").ConfigureAwait(false);
        }

        /// <summary>取全部记录（含墓碑）。只给"表很小"的类型用（模式、目标这类），
        /// 账单/事件那种几千行的表不要调它。</summary>
        public async Task<List<T>> GetAllAsync()
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            return await _db.Table<T>().ToListAsync().ConfigureAwait(false);
        }

        // ============================================================
        // raw SQL（供 RecordLocalQueries 这类"表专用"逻辑使用）
        // ============================================================

        public async Task<int> ExecuteAsync(string sql, params object[] args)
        {
            await EnsureReadyAsync().ConfigureAwait(false);//无需切换上下文
            return await _db.ExecuteAsync(sql, args).ConfigureAwait(false);
        }

        public async Task<U> ExecuteScalarAsync<U>(string sql, params object[] args)
        {
            await EnsureReadyAsync().ConfigureAwait(false);
            return await _db.ExecuteScalarAsync<U>(sql, args).ConfigureAwait(false);
        }

        private static bool IsDeleted(T row) => row.Deleted;

        /// <summary>sqlite_master / PRAGMA table_info 的通用返回行。</summary>
        private sealed class SqlNameRow
        {
            public string name { get; set; } = string.Empty;
        }
    }

    /// <summary>一类记录的恢复结果。</summary>
    public sealed record RestoreStats(int Added, int Updated, int Kept, int RemoteTotal)
    {
        /// <summary>这一类到底有没有从服务端补进来东西。</summary>
        public int Touched => Added + Updated;
    }
}
