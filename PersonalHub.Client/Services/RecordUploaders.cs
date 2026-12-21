using Personalhub;
using PersonalHub.Client.Data;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 账单上传器：LocalRecord 列表 → UploadRecordsRequest → RecordService.UploadRecords。
    ///
    /// 这里就是「不同 proto 定义带来的差异」的全部所在地。
    /// 再加一类记录，只是再写一个长得差不多的类，同步流程完全不动。
    /// </summary>
    public sealed class RecordUploader : IRecordUploader<LocalRecord>
    {
        /// <summary>单次上传的超时。局域网内正常是毫秒级，10 秒足够兜住"Wi-Fi 假连通"。</summary>
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;

        public RecordUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "账单";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalRecord> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            // 通道可能因为换网络失效，这里确保一下（EnsureAsync 内部有锁，重复调用很便宜）。
            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadRecordsRequest();
            request.Records.AddRange(items.Select(x => x.ToProto()));

            // gRPC 客户端必须**每次从当前通道新建**，不能缓存单例（通道换了客户端就指向旧地址）。
            var resp = await _conn.NewRecordClient()
                .UploadRecordsAsync(
                    request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>
    /// 事件反思上传器：ThingRecord 列表 → UploadThingsRequest → ThingService.UploadThings。
    /// 与 <see cref="RecordUploader"/> 结构完全对称，只有字段和 RPC 名字不同。
    /// </summary>
    public sealed class ThingUploader : IRecordUploader<ThingRecord>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;

        public ThingUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "事件";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<ThingRecord> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadThingsRequest();
            request.Things.AddRange(items.Select(x => x.ToProto()));

            var resp = await _conn.NewThingClient()
                .UploadThingsAsync(
                    request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>
    /// 时间块上传器：LocalBlock 列表 → UploadBlocksRequest → BlockService.UploadBlocks。
    /// 与上面两个结构完全对称 —— 这就是把 proto 差异关进 UploadAsync 的好处。
    /// </summary>
    public sealed class BlockUploader : IRecordUploader<LocalBlock>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;

        public BlockUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "时间块";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalBlock> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadBlocksRequest();
            request.Blocks.AddRange(items.Select(x => x.ToProto()));

            var resp = await _conn.NewBlockClient()
                .UploadBlocksAsync(
                    request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>计划上传器：LocalPlan 列表 → UploadPlansRequest → PlanService.UploadPlans。</summary>
    public sealed class PlanUploader : IRecordUploader<LocalPlan>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;

        public PlanUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "计划";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalPlan> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadPlansRequest();
            request.Plans.AddRange(items.Select(x => x.ToProto()));

            var resp = await _conn.NewPlanClient()
                .UploadPlansAsync(
                    request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>目标上传器：LocalGoal 列表 → UploadGoalsRequest → GoalService.UploadGoals。</summary>
    public sealed class GoalUploader : IRecordUploader<LocalGoal>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;

        public GoalUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "目标";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalGoal> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadGoalsRequest();
            request.Goals.AddRange(items.Select(x => x.ToProto()));

            var resp = await _conn.NewGoalClient()
                .UploadGoalsAsync(
                    request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    public sealed class GoalStepUploader : IRecordUploader<LocalGoalStep>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);
        private readonly ServerConnection _conn;

        public GoalStepUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "目标小项";

        public async Task<UploadOutcome> UploadAsync(
            IReadOnlyList<LocalGoalStep> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;
            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadGoalStepsRequest();
            request.Steps.AddRange(items.Select(x => x.ToProto()));
            var resp = await _conn.NewGoalClient()
                .UploadGoalStepsAsync(
                    request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>模式上传器：LocalPattern 列表 → UploadPatternsRequest → PatternService.UploadPatterns。</summary>
    public sealed class PatternUploader : IRecordUploader<LocalPattern>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;

        public PatternUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "模式";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalPattern> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadPatternsRequest();
            request.Patterns.AddRange(items.Select(x => x.ToProto()));

            var resp = await _conn.NewPatternClient()
                .UploadPatternsAsync(request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>练习上传器：LocalPractice 列表 → UploadPracticesRequest → PatternService.UploadPractices。</summary>
    public sealed class PracticeUploader : IRecordUploader<LocalPractice>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;

        public PracticeUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "练习";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalPractice> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadPracticesRequest();
            request.Practices.AddRange(items.Select(x => x.ToProto()));

            var resp = await _conn.NewPatternClient()
                .UploadPracticesAsync(request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>想法上传器：LocalIdea 列表 → UploadIdeasRequest → IdeaService.UploadIdeas。</summary>
    public sealed class IdeaUploader : IRecordUploader<LocalIdea>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;
        private readonly ArtifactImageStore _images;

        public IdeaUploader(ServerConnection conn, ArtifactImageStore images)
        {
            _conn = conn;
            _images = images;
        }

        public string DisplayName => "想法";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalIdea> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            await _conn.EnsureAsync().ConfigureAwait(false);

            // 图片本体在附属表里，按条读出来塞进瞬态字段，ToProto 再映射成 bytes。
            // 只读图片类想法 —— 文字类不碰那张表。
            foreach (var idea in items)
            {
                if (idea.ArtifactKind != ArtifactHelper.Image) continue;
                var img = await _images.GetAsync(idea.Id).ConfigureAwait(false);
                idea.ArtifactImageBytes = img?.Jpeg ?? Array.Empty<byte>();
            }

            var request = new UploadIdeasRequest();
            request.Ideas.AddRange(items.Select(x => x.ToProto()));

            var resp = await _conn.NewIdeaClient()
                .UploadIdeasAsync(request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>
    /// 问题卡上传器：LocalProblem 列表 → UploadProblemsRequest → ProblemService.UploadProblems。
    ///
    /// 与其它上传器结构完全对称。唯一的差别是它上传的**不是事实记录，而是"我要改什么"**——
    /// 所以服务端会再守一遍闸 1（判据不能为空），判据空着的卡会整批里单条失败，
    /// 客户端保持 Synced=false 下次再试，而不是把卡丢掉。
    /// </summary>
    public sealed class ProblemUploader : IRecordUploader<LocalProblem>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;

        public ProblemUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "问题卡";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalProblem> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadProblemsRequest();
            request.Problems.AddRange(items.Select(x => x.ToProto()));

            var resp = await _conn.NewProblemClient()
                .UploadProblemsAsync(request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>问题本母表上传器（R41）：LocalQuestion → QuestionService.UploadQuestions。</summary>
    public sealed class QuestionUploader : IRecordUploader<LocalQuestion>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);
        private readonly ServerConnection _conn;
        public QuestionUploader(ServerConnection conn) => _conn = conn;
        public string DisplayName => "问题本";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalQuestion> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;
            await _conn.EnsureAsync().ConfigureAwait(false);
            var request = new UploadQuestionsRequest();
            request.Questions.AddRange(items.Select(x => x.ToProto()));
            var resp = await _conn.NewQuestionClient()
                .UploadQuestionsAsync(request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout), cancellationToken: ct)
                .ConfigureAwait(false);
            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>问题本回答上传器（R41/R48）：图片/语音本体按条装载（同想法成果图 R39）。</summary>
    public sealed class AnswerUploader : IRecordUploader<LocalAnswer>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);
        private readonly ServerConnection _conn;
        private readonly AnswerImageStore _images;
        private readonly AnswerVoiceStore _voices;

        public AnswerUploader(ServerConnection conn, AnswerImageStore images, AnswerVoiceStore voices)
        {
            _conn = conn;
            _images = images;
            _voices = voices;
        }

        public string DisplayName => "问题本回答";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalAnswer> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;
            await _conn.EnsureAsync().ConfigureAwait(false);
            foreach (var a in items)
            {
                if (a.ArtifactKind == 1)
                {
                    var img = await _images.GetAsync(a.Id).ConfigureAwait(false);
                    a.ArtifactImageBytes = img?.Jpeg ?? Array.Empty<byte>();
                }
                else if (a.ArtifactKind == 2)
                {
                    var voice = await _voices.GetAsync(a.Id).ConfigureAwait(false);
                    a.ArtifactAudioBytes = voice?.Audio ?? Array.Empty<byte>();
                    if (voice is not null) a.VoiceDurationMs = voice.DurationMs;
                }
            }
            var request = new UploadAnswersRequest();
            request.Answers.AddRange(items.Select(x => x.ToProto()));
            var resp = await _conn.NewQuestionClient()
                .UploadAnswersAsync(request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout), cancellationToken: ct)
                .ConfigureAwait(false);
            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>复盘母表上传器（R43）。</summary>
    public sealed class ReviewUploader : IRecordUploader<LocalReview>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);
        private readonly ServerConnection _conn;
        public ReviewUploader(ServerConnection conn) => _conn = conn;
        public string DisplayName => "复盘";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalReview> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;
            await _conn.EnsureAsync().ConfigureAwait(false);
            var request = new UploadReviewsRequest();
            request.Reviews.AddRange(items.Select(x => x.ToProto()));
            var resp = await _conn.NewReviewClient()
                .UploadReviewsAsync(request, deadline: DateTime.UtcNow.Add(UploadTimeout), cancellationToken: ct)
                .ConfigureAwait(false);
            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount, FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>复盘四段条目上传器（R43）。</summary>
    public sealed class ReviewItemUploader : IRecordUploader<LocalReviewItem>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);
        private readonly ServerConnection _conn;
        public ReviewItemUploader(ServerConnection conn) => _conn = conn;
        public string DisplayName => "复盘条目";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalReviewItem> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;
            await _conn.EnsureAsync().ConfigureAwait(false);
            var request = new UploadReviewItemsRequest();
            request.Items.AddRange(items.Select(x => x.ToProto()));
            var resp = await _conn.NewReviewClient()
                .UploadReviewItemsAsync(request, deadline: DateTime.UtcNow.Add(UploadTimeout), cancellationToken: ct)
                .ConfigureAwait(false);
            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount, FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>复盘对话轮次上传器（R43/R45）：图片、语音按条装载（AI 不读媒体内容）。</summary>
    public sealed class ChatTurnUploader : IRecordUploader<LocalChatTurn>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);
        private readonly ServerConnection _conn;
        private readonly ReviewChatImageStore _images;
        private readonly ReviewChatVoiceStore _voices;
        public ChatTurnUploader(ServerConnection conn, ReviewChatImageStore images, ReviewChatVoiceStore voices)
        {
            _conn = conn; _images = images; _voices = voices;
        }
        public string DisplayName => "复盘对话";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalChatTurn> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;
            await _conn.EnsureAsync().ConfigureAwait(false);
            foreach (var t in items)
            {
                if (t.HasImage == 1)
                {
                    var img = await _images.GetAsync(t.Id).ConfigureAwait(false);
                    t.ImageBytes = img?.Jpeg ?? Array.Empty<byte>();
                }
                if (t.HasVoice == 1)
                {
                    var v = await _voices.GetAsync(t.Id).ConfigureAwait(false);
                    t.VoiceBytes = v?.Audio ?? Array.Empty<byte>();
                }
            }
            var request = new UploadChatTurnsRequest();
            request.Turns.AddRange(items.Select(x => x.ToProto()));
            var resp = await _conn.NewReviewClient()
                .UploadChatTurnsAsync(request, deadline: DateTime.UtcNow.Add(UploadTimeout), cancellationToken: ct)
                .ConfigureAwait(false);
            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount, FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }

    /// <summary>
    /// 想法关系上传器：LocalIdeaLink 列表 → UploadIdeaLinksRequest → IdeaLinkService.UploadIdeaLinks。
    ///
    /// 与其它上传器结构对称。上传的是**边**不是卡：服务端会守"两端非空 / 不自连 / 不重复"，
    /// 重复边返回已存在的那条（不算失败），客户端照常标记 Synced。
    /// </summary>
    public sealed class IdeaLinkUploader : IRecordUploader<LocalIdeaLink>
    {
        private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(10);

        private readonly ServerConnection _conn;

        public IdeaLinkUploader(ServerConnection conn) => _conn = conn;

        public string DisplayName => "想法关系";

        public async Task<UploadOutcome> UploadAsync(IReadOnlyList<LocalIdeaLink> items, CancellationToken ct = default)
        {
            if (items.Count == 0) return UploadOutcome.Empty;

            await _conn.EnsureAsync().ConfigureAwait(false);

            var request = new UploadIdeaLinksRequest();
            request.Links.AddRange(items.Select(x => x.ToProto()));

            var resp = await _conn.NewIdeaLinkClient()
                .UploadIdeaLinksAsync(request,
                    deadline: DateTime.UtcNow.Add(UploadTimeout),
                    cancellationToken: ct)
                .ConfigureAwait(false);

            return new UploadOutcome
            {
                Accepted = resp.AcceptedCount,
                FailedIds = resp.FailedIds.ToArray(),
                ErrorMsg = string.IsNullOrEmpty(resp.ErrorMsg) ? null : resp.ErrorMsg,
            };
        }
    }
}
