using PersonalHub.Client.Data;
using PersonalHub.Client.common.SysSet;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// R22 双机防串库：检测「连到的服务端实例换了」，换了就把本地全量置回待同步。
    ///
    /// 背景：出租屋和公司各跑一个服务端，库是两个独立副本。以前客户端只认地址不认库，
    /// Synced 标志跟着行走、不跟着库走 —— 手机在家里同步过的行（Synced=true）切到公司库后
    /// 永远不会再传，公司库停留在旧快照，表现就是"目标表格只剩一条"。
    ///
    /// 工作方式：ServerConnection 每次定位成功都带上服务端实例身份（Ping 返回的 server_id）；
    /// 身份变化时触发 <see cref="ServerConnection.ServerChanged"/>。这里比较身份和
    /// Preferences 里记的"上次同步的库"：不同 = 换库 = 对全部 11 类记录执行
    /// MarkAllUnsyncedAsync，走现有同步管线把新库灌满。
    ///
    /// 为什么标记要尽快：镜像/恢复的合并规则是「Synced=false 的行绝不被服务端版本覆盖」。
    /// 换库后先全量标记，旧库（公司那份旧快照）就盖不掉本地的新数据；随后上传的
    /// UpdatedAt 比旧库新，conflict 检查也让本地版本赢 —— 两个方向都安全。
    ///
    /// 首次运行（Preferences 没有记录）只记基线不标记：本地可能是空库，没必要空转。
    /// 幂等：标记本身可重复执行；服务端按 id upsert，重复上传不翻倍。
    /// </summary>
    public sealed class ServerSwitchService
    {
        private const string ServerIdKey = SysConfigParam.Keys.ServerId;

        private readonly ServerConnection _conn;
        private readonly LocalRecordStore<LocalRecord> _records;
        private readonly LocalRecordStore<ThingRecord> _things;
        private readonly LocalRecordStore<LocalBlock> _blocks;
        private readonly LocalRecordStore<LocalGoal> _goals;
        private readonly LocalRecordStore<LocalGoalStep> _goalSteps;
        private readonly LocalRecordStore<LocalPlan> _plans;
        private readonly LocalRecordStore<LocalPattern> _patterns;
        private readonly LocalRecordStore<LocalPractice> _practices;
        private readonly LocalRecordStore<LocalIdea> _ideas;
        private readonly LocalRecordStore<LocalProblem> _problems;
        private readonly LocalRecordStore<LocalIdeaLink> _ideaLinks;
        private readonly SemaphoreSlim _gate = new(1, 1);

        private bool _started;

        public ServerSwitchService(
            ServerConnection conn,
            LocalRecordStore<LocalRecord> records,
            LocalRecordStore<ThingRecord> things,
            LocalRecordStore<LocalBlock> blocks,
            LocalRecordStore<LocalGoal> goals,
            LocalRecordStore<LocalGoalStep> goalSteps,
            LocalRecordStore<LocalPlan> plans,
            LocalRecordStore<LocalPattern> patterns,
            LocalRecordStore<LocalPractice> practices,
            LocalRecordStore<LocalIdea> ideas,
            LocalRecordStore<LocalProblem> problems,
            LocalRecordStore<LocalIdeaLink> ideaLinks)
        {
            _conn = conn;
            _records = records;
            _things = things;
            _blocks = blocks;
            _goals = goals;
            _goalSteps = goalSteps;
            _plans = plans;
            _patterns = patterns;
            _practices = practices;
            _ideas = ideas;
            _problems = problems;
            _ideaLinks = ideaLinks;
        }

        /// <summary>订阅换库事件（幂等）。App 启动时调用一次。</summary>
        public void Start()
        {
            if (_started) return;
            _started = true;
            _conn.ServerChanged += OnServerChanged;
        }

        private void OnServerChanged() => _ = HandleAsync();

        /// <summary>
        /// 换库检测主体。在 ServerConnection 的锁外跑（事件是触发后异步执行），
        /// 里面只碰 store 和 Preferences，绝不能回头调 ServerConnection —— 会死锁。
        /// </summary>
        private async Task HandleAsync()
        {
            string? current = _conn.ServerId;
            if (string.IsNullOrEmpty(current)) return;

            if (!await _gate.WaitAsync(0).ConfigureAwait(false)) return;

            try
            {
                string last = SysConfigParam.Get(ServerIdKey, string.Empty);

                if (!string.IsNullOrEmpty(last) && last != current)
                {
                    // 换库确认：全量置回待同步（含墓碑）。下一次任意页面触发的同步会自动灌新库。
                    await _records.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _things.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _blocks.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _goals.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _goalSteps.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _plans.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _patterns.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _practices.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _ideas.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _problems.MarkAllUnsyncedAsync().ConfigureAwait(false);
                    await _ideaLinks.MarkAllUnsyncedAsync().ConfigureAwait(false);
                }

                // 无论是否标记，都把当前身份记为基线（首次运行只记基线、不动数据）
                SysConfigParam.Set(ServerIdKey, current);
            }
            catch
            {
                // 标记失败不落基线：下次定位到同一实例还会再试（last 仍是旧库身份）。
                // 绝不让换库检测把启动/同步链路拖垮。
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
