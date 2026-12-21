using System.Text;
using System.Text.Json;
using Personalhub;
using personalHub.Server.Data;

namespace personalHub.Server.Ai
{
    /// <summary>模型返回且**已通过校验**的一条下一步建议。</summary>
    public sealed record StepOption(string Action, string PieceCode, int Minutes);

    public sealed record PromptGoalKeyResult(
        string Statement, string TargetText, int TargetValue, string Unit, string Evidence);

    public sealed record PromptGoalStep(
        string Title, string PieceCode, int EstimateMin, string DefinitionOfDone);

    public sealed record PromptGoalDraft(
        string Objective,
        string PhaseTitle,
        IReadOnlyList<string> Phases,
        IReadOnlyList<PromptGoalKeyResult> KeyResults,
        IReadOnlyList<PromptGoalStep> Steps,
        IReadOnlyList<string> Assumptions);

    public sealed record PromptGoalDecompose(
        bool NeedsClarification,
        string Question,
        PromptGoalDraft? Draft);

    public sealed record PromptGoalReview(
        string Summary,
        IReadOnlyList<string> Advice,
        string NextPhaseTitle,
        IReadOnlyList<PromptGoalStep> NextSteps);

    /// <summary>已通过校验的一个模式提议（evidence 是原文回填，不是模型写的）。</summary>
    public sealed record Proposal(
        string Title, string Trigger, string OldResponse, string NewResponse,
        IReadOnlyList<string> Evidence, int Count);

    /// <summary>
    /// 提示词 + **结果校验**。这个文件是整套 AI 接入里唯一重要的地方。
    ///
    /// 核心原则：模型只负责"想"，不负责"事实"。
    ///   - 片 code、时长档位、证据原句，全部由代码生成/回填，模型只能从给定选项里挑。
    ///   - 任何一条不合规就丢掉那一条；全都不合规就当这次没生成（客户端走规则版）。
    ///
    /// 为什么这么严：这个项目的 AI 不是"聊天"，它要把结果直接填进一个真实输入框。
    /// 一个编出来的片 code（"reading"）会让用户点「排进今天」时无声失败，
    /// 而用户以为"AI 帮我排好了"——这比不给建议差得多。
    /// </summary>
    public static class AiPrompts
    {
        /// <summary>目标动作的字数上限。超过就说明它不是一个"今天能做完"的动作。</summary>
        private const int MaxActionLen = 24;

        /// <summary>固定时长档（与客户端 Pieces.Durations 一致）。</summary>
        private static readonly int[] Durations = { 5, 15, 30, 45, 60, 90, 120, 180 };

        // ============================================================
        // A. 提议下一步
        // ============================================================

        public static (string System, string User) NextStep(
            Goal goal,
            IReadOnlyList<Block> blocks30d,
            IReadOnlyList<Idea> planIdeas,
            IReadOnlyList<string> todayPieces)
        {
            const string system = """
                你是一个记录整理助手，不是教练。

                任务：根据材料，提出 1~3 个「今天就能做完」的下一步。

                硬性要求：
                1. action 不超过 20 个字，必须是一个**能判断做没做完**的动作。
                   好："读第 3 章，写 3 条笔记"；坏："多读书"、"提升效率"、"继续努力"。
                2. piece 只能从材料给出的片里选一个 code，不许自己发明。
                3. minutes 只能是 5/15/30/45/60/90/120/180 之一。
                4. 不写理由、不写鼓励、不问问题、不解释。只给动作本身。
                5. 材料里有「上次的下一步」时，优先把它拆小或接着做；材料里有「上次学到的」时，优先按它做。
                6. 材料不足（比如没有任何历史）就返回空数组，不要硬编。

                只输出 JSON，格式：
                {"options":[{"action":"读第 3 章，写 3 条笔记","piece":"learn","minutes":30}]}
                """;

            var sb = new StringBuilder();
            sb.AppendLine($"目标：{goal.Title}");

            if (!string.IsNullOrWhiteSpace(goal.NextStep))
                sb.AppendLine($"上次的下一步（可能没做完）：{goal.NextStep}");

            if (blocks30d.Count == 0)
            {
                sb.AppendLine("最近 30 天这个目标没有任何时间块。");
            }
            else
            {
                sb.AppendLine("最近 30 天这个目标的片（次数 / 分钟）：");
                foreach (var g in blocks30d
                    .Where(b => !string.IsNullOrEmpty(b.PieceCode))
                    .GroupBy(b => b.PieceCode!)
                    .OrderByDescending(g => g.Count())
                    .Take(6))
                {
                    sb.AppendLine($"- {g.Key}：{g.Count()} 次 / {g.Sum(b => Math.Max(0, b.DurationMin))} 分钟");
                }
            }

            var lessons = blocks30d
                .Where(b => !string.IsNullOrWhiteSpace(b.Lesson))
                .OrderByDescending(b => b.OccurredAt)
                .Select(b => b.Lesson!.Trim())
                .Distinct()
                .Take(5)
                .ToList();

            if (lessons.Count > 0)
            {
                sb.AppendLine("上次学到的（用户自己写的）：");
                foreach (var l in lessons) sb.AppendLine("- " + l);
            }

            if (planIdeas.Count > 0)
            {
                sb.AppendLine("用户记下但还没做的「计划/行动」类想法（挑一条搬过来也可以）：");
                foreach (var i in planIdeas.Take(10)) sb.AppendLine("- " + OneLine(i.Text, 80));
            }

            if (todayPieces.Count > 0)
            {
                sb.AppendLine("今天已经排过的片（不要再排同样的）：" + string.Join("、", todayPieces));
            }

            sb.AppendLine("可用的片（code 必须从这里取）：" + PieceList());

            return (system, sb.ToString());
        }

        /// <summary>
        /// 校验并清洗模型输出。返回空列表 = 这次没生成，调用方应返回 ok=false。
        /// </summary>
        public static List<StepOption> ParseNextSteps(string raw)
        {
            var list = new List<StepOption>();
            if (!TryRoot(raw, out var root)) return list;
            if (!root.TryGetProperty("options", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;

            var valid = new HashSet<string>(Pieces.All.Select(p => p.Code), StringComparer.Ordinal);

            foreach (var el in arr.EnumerateArray())
            {
                string action = OneLine(Str(el, "action"), MaxActionLen + 8);
                string piece = Str(el, "piece").Trim().ToLowerInvariant();
                int minutes = Int(el, "minutes");

                if (action.Length == 0 || action.Length > MaxActionLen) continue;
                if (!valid.Contains(piece)) continue;           // 编出来的片直接丢，不"猜他想说哪个"

                // 时长不合规不丢整条：吸到最近的固定档（动作本身还是有用的）
                list.Add(new StepOption(action, piece, NearestDuration(minutes)));

                if (list.Count >= 3) break;
            }

            // 同一个动作说两遍没有意义（模型有时会换个说法给两条一样的）
            return list
                .GroupBy(o => o.Action, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToList();
        }

        // ============================================================
        // A2. 未成形计划 → 可编辑目标草案
        // ============================================================

        private static readonly string[] GoalPieceCodes =
            { "work", "code", "sleep", "daily", "entertain", "sport" };

        private static readonly IReadOnlyDictionary<string, string> GoalPieceNames =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["work"] = "赚钱 / 工作",
                ["code"] = "折腾 / 写代码 / 学习",
                ["sleep"] = "睡觉",
                ["daily"] = "日常",
                ["entertain"] = "娱乐",
                ["sport"] = "运动",
            };

        public static (string System, string User) DecomposeGoal(Idea idea, string note)
        {
            const string system = """
                你是一个务实的行动计划拆解员。用户只有一条还没想清楚的长期想法，你要把它变成一个
                可执行、可验收、不会靠幻想推进的目标草案。

                硬性要求：
                1. objective 只有一个，必须是可检查方向的结果句，不超过 60 字；不要写口号。
                2. key_results 1~3 条，每条是“结果”而不是任务；必须给出可观察的证据。
                   statement 不超过 80 字；target_text 写清目标值（如“连续 4 周”“完成 1 套”），
                   evidence 写清拿什么验收（链接、文件、记录、清单等）。
                3. phases 给 3~5 个大致阶段，phase_title 只放当前阶段标题。
                4. steps 只展开当前阶段的 2~5 个具体步骤，不把后面阶段全部拆成待办。
                   每步都要有可独立完成的 title、预计分钟分钟数和 definition_of_done。
                   definition_of_done 必须是“做完后能看到/检查的具体结果”，不是“理解”“努力”“尽量”。
                5. 每个步骤预计时间只能取 5/15/30/45/60/90/120/180 分钟之一；
                   piece 只能从给定列表里选。
                6. 不编造用户没说过的截止日期、考试分数、粉丝数、收入、历史数据或能力。
                   信息不完整但可以合理假设时，把假设写进 assumptions 后继续给草案。
                7. 只有缺少一个会导致方向完全错误的关键信息时才问一个问题：
                   needs_clarification=true，question 不超过 60 字，其余字段留空。
                   能合理假设就不要问；不要连续追问。
                8. 只输出 JSON，不输出 Markdown 或解释。

                JSON 格式：
                {"needs_clarification":false,"question":"","objective":"...","phase_title":"...",
                 "phases":["...","...","..."],
                 "key_results":[{"statement":"...","target_text":"...","target_value":0,"unit":"","evidence":"..."}],
                 "assumptions":["..."],
                 "steps":[{"title":"...","piece":"work","minutes":30,"definition_of_done":"..."}]}
                """;

            var sb = new StringBuilder();
            sb.AppendLine("用户记下的长期想法原文：");
            sb.AppendLine(OneLine(idea.Text, 1500));
            if (!string.IsNullOrWhiteSpace(note))
            {
                sb.AppendLine();
                sb.AppendLine("用户对澄清问题的补充：");
                sb.AppendLine(OneLine(note, 500));
            }
            sb.AppendLine();
            sb.AppendLine("可用的事情片（piece 只能从这里选）：" + GoalPieceList());
            return (system, sb.ToString());
        }

        /// <summary>
        /// 校验拆解草案。宁可整份不返回，也不把编造的片、空验收或几十个步骤写进目标。
        /// </summary>
        public static PromptGoalDecompose ParseDecomposeGoal(string raw)
        {
            var empty = new PromptGoalDecompose(false, string.Empty, null);
            if (!TryRoot(raw, out var root)) return empty;

            if (Bool(root, "needs_clarification"))
            {
                string question = OneLine(Str(root, "question"), 100, ellipsis: true);
                return question.Length == 0 ? empty : new PromptGoalDecompose(true, question, null);
            }

            string objective = OneLine(Str(root, "objective"), 60, ellipsis: true);
            if (objective.Length == 0) return empty;

            var keyResults = new List<PromptGoalKeyResult>();
            if (root.TryGetProperty("key_results", out var krArr) && krArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in krArr.EnumerateArray())
                {
                    string statement = OneLine(Str(el, "statement"), 80, ellipsis: true);
                    if (statement.Length == 0) continue;

                    int targetValue = Math.Clamp(Int(el, "target_value"), 0, 1_000_000);
                    string unit = OneLine(Str(el, "unit"), 16);
                    string targetText = OneLine(Str(el, "target_text"), 60, ellipsis: true);
                    if (targetText.Length == 0 && targetValue > 0)
                        targetText = targetValue + (unit.Length > 0 ? " " + unit : string.Empty);

                    string evidence = OneLine(Str(el, "evidence"), 100, ellipsis: true);
                    if (evidence.Length == 0) continue;

                    keyResults.Add(new PromptGoalKeyResult(
                        statement, targetText, targetValue, unit, evidence));
                    if (keyResults.Count >= 3) break;
                }
            }
            if (keyResults.Count == 0) return empty;

            string phaseTitle = OneLine(Str(root, "phase_title"), 30, ellipsis: true);
            var phases = new List<string>();
            if (root.TryGetProperty("phases", out var phaseArr) && phaseArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in phaseArr.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.String) continue;
                    string p = OneLine(el.GetString(), 30, ellipsis: true);
                    if (p.Length == 0 || phases.Contains(p)) continue;
                    phases.Add(p);
                    if (phases.Count >= 5) break;
                }
            }

            if (phaseTitle.Length == 0 && phases.Count > 0) phaseTitle = phases[0];
            if (phaseTitle.Length == 0) return empty;
            if (!phases.Contains(phaseTitle))
            {
                phases.Insert(0, phaseTitle);
                if (phases.Count > 5) phases.RemoveAt(phases.Count - 1);
            }

            var steps = ParseGoalStepArray(root, "steps", 5);
            if (steps.Count == 0) return empty;

            var assumptions = new List<string>();
            if (root.TryGetProperty("assumptions", out var assumptionsArr)
                && assumptionsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in assumptionsArr.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.String) continue;
                    string a = OneLine(el.GetString(), 100, ellipsis: true);
                    if (a.Length == 0 || assumptions.Contains(a)) continue;
                    assumptions.Add(a);
                    if (assumptions.Count >= 4) break;
                }
            }

            return new PromptGoalDecompose(false, string.Empty, new PromptGoalDraft(
                objective, phaseTitle, phases, keyResults, steps, assumptions));
        }

        // ============================================================
        // A3. 基于真实执行记录复盘，必要时起草下一阶段
        // ============================================================

        public static (string System, string User) ReviewGoal(
            Goal goal,
            IReadOnlyList<GoalStep> steps,
            IReadOnlyList<Block> blocks30d)
        {
            const string system = """
                你是一个基于记录做复盘的执行分析员。你只能使用给定事实，不能把“计划过”当成“做过”，
                也不能因为用户失败就批评或鼓励。

                任务：做一次短复盘，并判断是否适合起草下一阶段。

                硬性要求：
                1. summary 用一句话归纳真实状态，不超过 80 字，必须引用至少一个实际状态或时间事实。
                2. advice 给 1~3 条，每条不超过 80 字；动作必须具体，可从“继续当前步 / 拆分步骤 /
                   调整预计时间 / 暂停 / 开始下一阶段”中选择，不要空泛鸡汤。
                3. 只有当前阶段的所有步骤都已完成或明确放弃，或者目标还没有步骤时，
                   才允许给 next_phase_title 和 2~4 个 next_phase_steps。
                   当前仍有待办、进行中或阻塞步骤时，next_phase_title 和 next_phase_steps 必须为空，
                   应针对当前步骤给建议。
                4. next_phase_steps 的每一步都必须有具体 title、合法 piece、固定档分钟数和
                   可检查的 definition_of_done；不要一次展开多个未来阶段。
                5. 如果原目标写有阶段路线，下一阶段标题优先沿用路线里的下一项，除非实际记录表明需要调整。
                6. 不编造任何记录里没有的时间、次数、完成结果或原因。材料太少就直接说太少。
                7. 绝不把任何步骤自动视为完成，也不输出“已替你完成”。
                8. 只输出 JSON。

                JSON 格式：
                {"summary":"...","advice":["..."],"next_phase_title":"",
                 "next_phase_steps":[{"title":"...","piece":"work","minutes":30,"definition_of_done":"..."}]}
                """;

            var sb = new StringBuilder();
            sb.AppendLine($"目标：{OneLine(goal.Title, 80)}");
            sb.AppendLine($"目标状态：{(goal.Status == 1 ? "暂停" : goal.Status == 0 ? "进行中" : "其他")}");
            sb.AppendLine($"累计投入（全部时间）：{Math.Max(0, goal.TotalMinutes)} 分钟");

            string krs = OneLine(goal.KeyResultsJson, 1200);
            if (krs.Length > 0) sb.AppendLine("关键结果（JSON）：" + krs);

            string phases = OneLine(goal.PhasePlanJson, 500);
            if (phases.Length > 0) sb.AppendLine("阶段路线（JSON）：" + phases);

            var minutesByStep = blocks30d
                .Where(b => !string.IsNullOrEmpty(b.GoalStepId))
                .GroupBy(b => b.GoalStepId!, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => g.Sum(x => Math.Max(0, x.DurationMin)),
                    StringComparer.Ordinal);

            sb.AppendLine();
            sb.AppendLine("全部步骤（按阶段与顺序）：");
            if (steps.Count == 0)
            {
                sb.AppendLine("- 还没有步骤");
            }
            else
            {
                foreach (var s in steps.OrderBy(x => x.Phase).ThenBy(x => x.SortOrder).ThenBy(x => x.CreatedAt))
                {
                    minutesByStep.TryGetValue(s.Id, out int actual);
                    string status = s.Status switch
                    {
                        1 => "进行中",
                        2 => "已完成",
                        3 => "已放弃",
                        4 => "阻塞",
                        _ => "待办",
                    };
                    sb.AppendLine(
                        $"- 阶段 {(s.Phase > 0 ? s.Phase : 1)}｜{status}｜{OneLine(s.Title, 100)}｜" +
                        $"预计 {s.EstimateMin} 分｜近30天实际 {actual} 分｜" +
                        $"验收：{OneLine(s.DefinitionOfDone, 120)}" +
                        (!string.IsNullOrWhiteSpace(s.Reason) ? $"｜原因：{OneLine(s.Reason, 80)}" : string.Empty) +
                        (s.CompletedAt > 0 ? $"｜完成时间：{DateTimeOffset.FromUnixTimeMilliseconds(s.CompletedAt).ToLocalTime():yyyy-MM-dd HH:mm}" : string.Empty));
                }
            }

            int recentTotal = blocks30d.Sum(b => Math.Max(0, b.DurationMin));
            int unassigned = blocks30d
                .Where(b => string.IsNullOrEmpty(b.GoalStepId))
                .Sum(b => Math.Max(0, b.DurationMin));
            sb.AppendLine();
            sb.AppendLine($"最近 30 天时间块：{blocks30d.Count} 条，共 {recentTotal} 分钟；未挂到具体步骤 {unassigned} 分钟。");

            var lessons = blocks30d
                .Where(b => !string.IsNullOrWhiteSpace(b.Lesson))
                .OrderByDescending(b => b.OccurredAt)
                .Select(b => OneLine(b.Lesson, 120))
                .Distinct()
                .Take(5)
                .ToList();
            if (lessons.Count > 0)
            {
                sb.AppendLine("用户留下的经验：");
                foreach (var lesson in lessons) sb.AppendLine("- " + lesson);
            }

            sb.AppendLine();
            sb.AppendLine("可用的事情片（piece 只能从这里选）：" + GoalPieceList());
            return (system, sb.ToString());
        }

        public static PromptGoalReview? ParseReviewGoal(string raw)
        {
            if (!TryRoot(raw, out var root)) return null;

            string summary = OneLine(Str(root, "summary"), 140, ellipsis: true);
            if (summary.Length == 0) return null;

            var advice = new List<string>();
            if (root.TryGetProperty("advice", out var adviceArr) && adviceArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in adviceArr.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.String) continue;
                    string line = OneLine(el.GetString(), 100, ellipsis: true);
                    if (line.Length == 0 || advice.Contains(line)) continue;
                    advice.Add(line);
                    if (advice.Count >= 3) break;
                }
            }

            string nextTitle = OneLine(Str(root, "next_phase_title"), 40, ellipsis: true);
            var nextSteps = ParseGoalStepArray(root, "next_phase_steps", 4);
            if (nextTitle.Length == 0 || nextSteps.Count == 0)
            {
                nextTitle = string.Empty;
                nextSteps.Clear();
            }

            return new PromptGoalReview(summary, advice, nextTitle, nextSteps);
        }

        // ============================================================
        // B. 评价聚类 → 一个可练的模式
        // ============================================================

        /// <summary>低于这个条数不调模型：样本不够时它一定会编。</summary>
        public const int MinIdeasForClustering = 12;

        /// <summary>低于这个条数不调模型：样本不够时它一定会编。</summary>
        public const int MinOccurrences = 3;

        public static (string System, string User) Clustering(IReadOnlyList<Idea> ideas)
        {
            const string system = """
                你是一个记录整理员，不是心理咨询师。

                材料是用户自己写下的「评价」类想法（对某件事的看法、对自己的判断）。
                任务：找出**反复出现**的反应模式，整理成一条可以练的行为模式。

                硬性要求：
                1. 只提至少出现 3 次的模式。宁可一条都不提，也不要凑。
                2. 不要评价用户、不要用「总是」「从不」「你不该」「问题在于」这类词。
                3. new_response 必须是一个具体的动作（下次那种情况发生时，做什么），不是心态。
                   好："先复述对方观点，再回答"；坏："保持冷静"。
                4. evidence 填材料的序号（方括号里的数字），2~4 个，**必须是原文里真实存在的**。
                   不要改写原句，不要自己造句。
                5. 最多 2 条。一条都没有就返回空数组。

                只输出 JSON，格式：
                {"proposals":[{"title":"被质疑时先不反驳","trigger":"...","old_response":"...","new_response":"...","evidence":[3,7,11]}]}
                """;

            var sb = new StringBuilder("想法原文（序号｜内容）：\n");
            for (int i = 0; i < ideas.Count; i++)
            {
                sb.Append(i).Append("｜").AppendLine(OneLine(ideas[i].Text, 100));
            }

            return (system, sb.ToString());
        }

        /// <summary>
        /// 校验聚类结果。evidence 用序号回填原文 —— 模型碰不到那几行字，编不出来。
        /// </summary>
        public static List<Proposal> ParseProposals(string raw, IReadOnlyList<Idea> ideas)
        {
            var list = new List<Proposal>();
            if (!TryRoot(raw, out var root)) return list;
            if (!root.TryGetProperty("proposals", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;

            foreach (var el in arr.EnumerateArray())
            {
                string title = OneLine(Str(el, "title"), 30);
                string newResp = OneLine(Str(el, "new_response"), 120);
                if (title.Length == 0 || newResp.Length == 0) continue;

                var evidence = new List<string>();
                if (el.TryGetProperty("evidence", out var ev) && ev.ValueKind == JsonValueKind.Array)
                {
                    foreach (var idEl in ev.EnumerateArray())
                    {
                        if (idEl.ValueKind != JsonValueKind.Number) continue;
                        int idx = idEl.GetInt32();
                        if (idx < 0 || idx >= ideas.Count) continue;   // 越界序号一律丢

                        string text = OneLine(ideas[idx].Text, 80);
                        if (!evidence.Contains(text)) evidence.Add(text);
                        if (evidence.Count >= 4) break;
                    }
                }

                // 没有一条能对上原文 = 这条是编的，整条丢掉
                if (evidence.Count < 2) continue;

                // 模型给的次数不可信，用证据实际覆盖的条数当次数
                list.Add(new Proposal(
                    title,
                    OneLine(Str(el, "trigger"), 60),
                    OneLine(Str(el, "old_response"), 60),
                    newResp,
                    evidence,
                    evidence.Count));

                if (list.Count >= 2) break;
            }

            return list;
        }

        // ============================================================
        // C. 周回顾的一句话
        // ============================================================

        public static (string System, string User) WeekComment(WeekFacts f)
        {
            const string system = """
                你是一个记录员，只做一件事：把这个星期和上个星期的**数字差别**写成一句话。

                硬性要求：
                1. 一句话，不超过 40 个字。只陈述差别，不评论。
                2. 不说好坏、不给建议、不鼓励、不预测、不用"应该"。
                3. 只使用材料里的数字，不要推算材料里没有的东西。
                4. 如果数字之间看不出明显差别，就返回空字符串 —— 什么都不说，比编一句强。

                只输出 JSON：{"text":"..."}
                """;

            var sb = new StringBuilder();
            sb.AppendLine($"区间：{f.WeekLabel}");
            sb.AppendLine($"本周投入：{f.ThisMinutes} 分钟；上周：{f.LastMinutes} 分钟");
            sb.AppendLine($"本周留记录的天数：{f.Days} 天，共 {f.Blocks} 条");
            sb.AppendLine($"进行中的目标 {f.ActiveGoals} 条，本周动过 {f.MovedGoals} 条");

            if (!string.IsNullOrWhiteSpace(f.TopShift)) sb.AppendLine("变化最大的片：" + f.TopShift);
            if (!string.IsNullOrWhiteSpace(f.Repeat)) sb.AppendLine("反复说过的话：" + f.Repeat);

            return (system, sb.ToString());
        }

        public static string ParseWeekComment(string raw)
        {
            if (!TryRoot(raw, out var root)) return string.Empty;
            string text = OneLine(Str(root, "text"), 60);
            return text;
        }

        // ============================================================
        // C2. 目标 30 天：归纳，不建议
        // ============================================================
        //
        // 这一块是整个系统里最容易做歪的地方。模型天生爱给建议，一给建议，
        // 用户拿到的就是一张"你应该去做什么"的清单 —— 那正是反 Goodhart 要避免的东西。
        //
        // 所以提示词的禁令写得比要求还长：只许指出重复，不许给方向。
        // 事实由客户端算好（条数/时长/分布/原话），模型只负责"这些之间有什么共同点"。

        public static (string System, string User) GoalComment(GoalFacts f)
        {
            const string system = """
                你是一个记录员，只做一件事：把这个目标最近一段时间的记录里**重复出现的东西**指出来。

                硬性要求（违反任何一条都算失败）：
                1. 只归纳，不建议。禁止出现"你应该/建议/不如/可以试试/下次要/值得/需要"这类字眼。
                2. 输出 2 到 4 行，每行不超过 40 个字。
                3. 只使用材料里出现过的事实和原话，不要推算材料里没有的东西，不要编造动机。
                4. material 里给出的原话可以引用，但一个字都不许改写、不许润色。
                5. 看不出重复就返回空数组 —— 什么都不说，比凑一句强。
                6. 不评价好坏、不打分、不说"进步了/退步了/效率高/效率低"。

                可以写的样子（举例，不是模板）：
                "13 段里 7 段标了一般，都在同一件事上返工"
                "两句经验说的是同一个动作：先写下来再动手"

                只输出 JSON：{"lines":["...","..."]}
                """;

            var sb = new StringBuilder();
            sb.AppendLine($"目标：{f.GoalTitle}");
            sb.AppendLine($"区间：最近 {f.Days} 天，共 {f.Blocks} 段，{f.Minutes} 分钟");
            sb.AppendLine($"评价分布：值得 {f.WorthGood} 段 / 一般 {f.WorthMid} 段 / 别做了 {f.WorthBad} 段");

            if (!string.IsNullOrWhiteSpace(f.TopPiece)) sb.AppendLine("投入最多的片：" + f.TopPiece);

            if (f.Lessons.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("标「值得」时记下的原话（引用时不许改写）：");
                foreach (string s in f.Lessons.Take(10)) sb.AppendLine("- " + OneLine(s, 100));
            }

            if (f.BadNotes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("标「别做了」那几段的备注（引用时不许改写）：");
                foreach (string s in f.BadNotes.Take(10)) sb.AppendLine("- " + OneLine(s, 100));
            }

            return (system, sb.ToString());
        }

        public static List<string> ParseGoalComment(string raw)
        {
            var list = new List<string>();
            if (!TryRoot(raw, out var root)) return list;
            if (!root.TryGetProperty("lines", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;

            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.String) continue;
                string line = OneLine(el.GetString(), 60);
                if (line.Length > 0) list.Add(line);
                if (list.Count >= 4) break;
            }

            return list;
        }

        // ============================================================
        // D. 事件卡：自由文字 → 结构化事件草稿（R7）
        // ============================================================

        /// <summary>一次最多拆出几张事件卡。再多说明用户把一周都倒进来了，
        /// 应该让他分几次打——一张超长确认页没人看得完。</summary>
        public const int MaxEventsPerCall = 3;

        /// <summary>事件卡提取的校验结果行（已通过校验，可直接给客户端）。</summary>
        public sealed record EventDraftRow(
            int Index, string Title, string Emotion, string Tag,
            string Facts, string Action, string InitialThought, string Result, string Question);

        /// <summary>新模式草案（只提示，不自动建）。</summary>
        public sealed record PatternDraftRow(string Title, string Reason);

        /// <summary>事件卡 → 问题/模式 的路由（id 已对照请求清单校验过）。</summary>
        public sealed record EventRouteRow(
            int EventIndex, string MatchProblemId, string MatchPatternId, PatternDraftRow? NewPattern,
            string SuggestedAttempt = "");

        public static (string System, string User) ExtractEvents(
            string rawText,
            IReadOnlyList<(string Id, string Title)> problems,
            IReadOnlyList<(string Id, string Title)> patterns,
            IReadOnlyList<string> tagOptions,
            IReadOnlyList<string> emotionOptions)
        {
            const string system = """
                你是一个记录整理员，不是心理咨询师。用户会随手打一段话——乱序、带情绪、几句抱怨混在一起。
                任务：把这段话**拆成最多 3 张事件卡**，每张卡描述一件真实发生的事。

                硬性要求：
                1. 只整理用户写出来的内容。facts 只准搬运/缩写原文，一个字都不许编。
                   原文没写的字段留空字符串，不要猜、不要补全。
                2. 一段话里可能是多件事，按"不同时间/不同对象"拆开；也可能只是一件事。
                3. 别人的评价、自己的总结（"我总是……"这种没有具体时间地点的话）不是事件，
                   不要做成事件卡。
                4. emotion 必须从给定列表里挑；tag 必须从给定列表里挑。
                5. question 每张卡最多一个，不超过 20 个字，只问"当时"的事实（帮助分清
                   是没注意到还是不会应对），不问感受、不给建议。没有值得问的就留空。
                6. 最多 3 张。拆不出来就返回空数组。
                7. 命中 match_problem_id 时，可以给一条 suggested_attempt（≤30字）：
                   针对"这一件事"给一个具体可做的应对动作，不是人生建议。
                   说不出具体动作就留空，宁缺毋滥。
                8. title 是"这件事叫什么"，不是原文第一句的抄写。
                   ≤16 字，说清"谁 + 发生了什么"，例如「被说撒谎时用重话自证」。
                   细节全部放 facts，标题只留一句概括。超过 16 字就会在手机上变成半句话。

                只输出 JSON，格式：
                {"events":[{"event_index":0,"title":"...","emotion":"...","tag":"...","facts":"...","action":"...","initial_thought":"...","result":"...","question":"..."}],
                 "routes":[{"event_index":0,"match_problem_id":"","match_pattern_id":"","suggested_attempt":"","new_pattern":{"title":"","reason":""}}]}
                """;

            var sb = new StringBuilder();
            sb.AppendLine("固定标签（tag 只准从这里挑）：");
            sb.AppendLine(string.Join("、", tagOptions));
            sb.AppendLine("固定情绪（emotion 只准从这里挑）：");
            sb.AppendLine(string.Join("、", emotionOptions));

            if (problems.Count > 0)
            {
                sb.AppendLine("用户已经在跟进的「问题卡」（如果某件事明显属于其中之一，把它的 id 填进 match_problem_id）：");
                foreach (var p in problems) sb.AppendLine($"- {p.Id}｜{OneLine(p.Title, 40)}");
            }

            if (patterns.Count > 0)
            {
                sb.AppendLine("用户已有的「行为模式」（明显像其中之一就填 match_pattern_id）：");
                foreach (var p in patterns) sb.AppendLine($"- {p.Id}｜{OneLine(p.Title, 40)}");
            }

            sb.AppendLine();
            sb.AppendLine("用户打的原文：");
            sb.AppendLine(OneLine(rawText, 2000));

            return (system, sb.ToString());
        }

        /// <summary>
        /// 校验提取结果。纪律与 ParseNextSteps 相同：
        ///   - facts 为空的整张丢（说明在编）；id 对不上请求清单的整条丢；
        ///   - emotion/tag 不在固定列表里的整张丢（不确定的归类宁可不给）；
        ///   - 路由三选一，都不沾边就丢弃这条路由（事件卡本身仍然有效）。
        /// 返回空 events = 这次没生成，调用方返回 ok=false。
        /// </summary>
        public static (List<EventDraftRow> Events, List<EventRouteRow> Routes) ParseEvents(
            string raw,
            IReadOnlyList<(string Id, string Title)> problems,
            IReadOnlyList<(string Id, string Title)> patterns,
            IReadOnlyList<string> tagOptions,
            IReadOnlyList<string> emotionOptions)
        {
            var events = new List<EventDraftRow>();
            var routes = new List<EventRouteRow>();
            if (!TryRoot(raw, out var root)) return (events, routes);

            var tags = new HashSet<string>(tagOptions, StringComparer.Ordinal);
            var emotions = new HashSet<string>(emotionOptions, StringComparer.Ordinal);
            var problemIds = new HashSet<string>(problems.Select(p => p.Id), StringComparer.Ordinal);
            var patternIds = new HashSet<string>(patterns.Select(p => p.Id), StringComparer.Ordinal);

            if (root.TryGetProperty("events", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    string facts = OneLine(Str(el, "facts"), 300);
                    if (facts.Length == 0) continue;                 // 没有事实 = 在编，整张丢

                    string emotion = Str(el, "emotion").Trim();
                    string tag = Str(el, "tag").Trim();
                    if (!emotions.Contains(emotion)) continue;       // 编出来的情绪整张丢
                    if (!tags.Contains(tag)) continue;

                    // 提示词要求 ≤16 字；这里留到 28 是防呆（AI 偶尔不听话），
                    // 真超了就带省略号，别让用户看到半句话还以为是自己的数据坏了
                    string title = OneLine(Str(el, "title"), 28, ellipsis: true);
                    if (title.Length == 0) title = FirstSentence(facts, 20);
                    if (title.Length == 0) title = "（未命名）";

                    events.Add(new EventDraftRow(
                        Int(el, "event_index"),
                        title,
                        emotion,
                        tag,
                        facts,
                        OneLine(Str(el, "action"), 120),
                        OneLine(Str(el, "initial_thought"), 120),
                        OneLine(Str(el, "result"), 120),
                        OneLine(Str(el, "question"), 40)));

                    if (events.Count >= MaxEventsPerCall) break;
                }
            }

            if (events.Count == 0) return (events, routes);

            var validIndexes = events.Select(e => e.Index).ToHashSet();

            if (root.TryGetProperty("routes", out var rArr) && rArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in rArr.EnumerateArray())
                {
                    int idx = Int(el, "event_index");
                    if (!validIndexes.Contains(idx)) continue;       // 对不上事件序号的路由丢

                    string problemId = Str(el, "match_problem_id").Trim();
                    string patternId = Str(el, "match_pattern_id").Trim();
                    if (!problemIds.Contains(problemId)) problemId = string.Empty;
                    if (!patternIds.Contains(patternId)) patternId = string.Empty;

                    PatternDraftRow? draft = null;
                    if (el.TryGetProperty("new_pattern", out var np) && np.ValueKind == JsonValueKind.Object)
                    {
                        string npTitle = OneLine(Str(np, "title"), 12);
                        string npReason = OneLine(Str(np, "reason"), 40);
                        if (npTitle.Length > 0) draft = new PatternDraftRow(npTitle, npReason);
                    }

                    // 三选一都不沾边 → 这条路由没有信息量，丢弃
                    if (problemId.Length == 0 && patternId.Length == 0 && draft is null) continue;

                    // 建议试法只对命中的问题卡有意义（模式不需要"试法"）
                    string suggestedAttempt = problemId.Length > 0 ? OneLine(Str(el, "suggested_attempt"), 30) : string.Empty;

                    routes.Add(new EventRouteRow(idx, problemId, patternId, draft, suggestedAttempt));
                }
            }

            return (events, routes);
        }

        // ============================================================
        // E. AI 周回看：扫近期事件卡 → 主动发现用户自己意识不到的重复苗头
        // ============================================================

        /// <summary>一次回看最多给几条发现。多了没人看，和事件卡一个道理。</summary>
        public const int MaxFindingsPerReview = 3;

        /// <summary>回看结果行（已通过校验）。</summary>
        public sealed record ReviewFindingRow(
            string Title, string Reason, bool SuggestProblem, string SuggestedCriteria, string SuggestedAttempt);

        public static (string System, string User) ReviewEvents(
            IReadOnlyList<(string Day, string Title, string Facts)> events,
            IReadOnlyList<(string Id, string Title)> problems,
            IReadOnlyList<(string Id, string Title)> patterns)
        {
            const string system = """
                你是一个记录分析员。用户记录了一段时间的事件卡，但他自己经常意识不到
                "某些事在反复发生"——人对自己盲区里的事是看不见的，这正是你的任务。

                任务：从这批事件里找出**重复出现的苗头**。注意：
                1. 只依据给出的 facts，一个字都不许编。事件不够多（少于 5 条）或
                   看不出任何重复，就返回空数组——不要硬凑发现。
                2. 已经在"用户跟进的问题卡"清单里的事，不算新发现，不要重复报。
                3. 每条发现给 title（≤12字，说现象不说评价，例如"和熟人说话不过脑"，
                   不说"情商低"）和 reason（≤60字，点出是哪几天、哪几件事像）。
                4. suggest_problem=true 只给"正在造成实际损失、值得马上改"的；
                   只是性格特点或样本还少的，给 false（先进模式页攒样本）。
                5. suggested_criteria（≤40字）：如果建议立卡，给一个"怎么算解决"的
                   草案——必须是可验证的行为标准，不是"变得更好"这种空话。
                6. suggested_attempt（≤30字，可空）：给一个具体可做的应对动作。
                7. 最多 3 条。宁缺毋滥。

                只输出 JSON，格式：
                {"findings":[{"title":"...","reason":"...","suggest_problem":true,"suggested_criteria":"...","suggested_attempt":"..."}]}
                """;

            var sb = new StringBuilder();

            if (problems.Count > 0)
            {
                sb.AppendLine("用户已在跟进的问题卡（这些不算新发现）：");
                foreach (var p in problems) sb.AppendLine($"- {OneLine(p.Title, 40)}");
            }
            if (patterns.Count > 0)
            {
                sb.AppendLine("用户已有的行为模式：");
                foreach (var p in patterns) sb.AppendLine($"- {OneLine(p.Title, 40)}");
            }

            sb.AppendLine();
            sb.AppendLine("近期事件卡：");
            foreach (var e in events)
            {
                sb.AppendLine($"- {e.Day}｜{OneLine(e.Title, 20)}｜{OneLine(e.Facts, 150)}");
            }

            return (system, sb.ToString());
        }

        /// <summary>校验回看结果：title/reason 为空丢、清单外的事不报、最多 3 条。</summary>
        public static List<ReviewFindingRow> ParseReview(string raw)
        {
            var findings = new List<ReviewFindingRow>();
            if (!TryRoot(raw, out var root)) return findings;
            if (!root.TryGetProperty("findings", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return findings;

            foreach (var el in arr.EnumerateArray())
            {
                string title = OneLine(Str(el, "title"), 12);
                string reason = OneLine(Str(el, "reason"), 60);
                if (title.Length == 0 || reason.Length == 0) continue;   // 缺名字或缺依据 = 没信息量

                findings.Add(new ReviewFindingRow(
                    title,
                    reason,
                    Bool(el, "suggest_problem"),
                    OneLine(Str(el, "suggested_criteria"), 40),
                    OneLine(Str(el, "suggested_attempt"), 30)));

                if (findings.Count >= MaxFindingsPerReview) break;
            }

            return findings;
        }

        // ============================================================
        // 小工具
        // ============================================================

        /// <summary>从可能带 ``` 围栏 / 前后废话的回复里抠出 JSON 根对象。</summary>
        private static bool TryRoot(string raw, out JsonElement root)
        {
            root = default;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            int start = raw.IndexOf('{');
            int end = raw.LastIndexOf('}');
            if (start < 0 || end <= start) return false;

            try
            {
                using var doc = JsonDocument.Parse(raw.Substring(start, end - start + 1));
                root = doc.RootElement.Clone();
                return root.ValueKind == JsonValueKind.Object;
            }
            catch
            {
                return false;
            }
        }

        private static string Str(JsonElement el, string name)
        {
            if (el.ValueKind != JsonValueKind.Object) return string.Empty;
            if (!el.TryGetProperty(name, out var v)) return string.Empty;
            return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? string.Empty) : string.Empty;
        }

        private static int Int(JsonElement el, string name)
        {
            if (el.ValueKind != JsonValueKind.Object) return 0;
            if (!el.TryGetProperty(name, out var v)) return 0;
            return v.ValueKind switch
            {
                JsonValueKind.Number => v.GetInt32(),
                JsonValueKind.String => int.TryParse(v.GetString(), out int n) ? n : 0,
                _ => 0,
            };
        }

        /// <summary>模型对布尔字段可能给 true/"true"/1，统一兜住。</summary>
        private static bool Bool(JsonElement el, string name)
        {
            if (el.ValueKind != JsonValueKind.Object) return false;
            if (!el.TryGetProperty(name, out var v)) return false;
            return v.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.Number => v.GetInt32() != 0,
                JsonValueKind.String => bool.TryParse(v.GetString(), out var b) && b,
                _ => false,
            };
        }

        /// <summary>压成一行：模型很爱在 JSON 字符串里塞 \n，那会让卡片突然变很高。</summary>
        private static string OneLine(string? s, int max, bool ellipsis = false)
        {
            s = (s ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            if (s.Length > max)
            {
                s = s.Substring(0, max).TrimEnd('，', '。', ',', ' ', '、');
                // 静默截断是这次 bug 的根源：用户看到"她说我容"会以为是 AI 出错，
                // 而不是"后面还有字没显示"。宁可多一个省略号，也不要留半句话。
                if (ellipsis) s += "…";
            }
            return s;
        }

        /// <summary>
        /// 取第一句完整的话（遇到句末标点就停）。标题兜底用 ——
        /// 硬切会把句子砍成半截（"她说我容"），半截句子看不出被截断，只会看着像 bug。
        /// </summary>
        private static string FirstSentence(string? s, int max)
        {
            s = OneLine(s, 400);
            if (s.Length == 0) return string.Empty;

            // 找最靠前的句末标点
            int end = s.Length;
            foreach (char c in "。！？；!?;")
            {
                int i = s.IndexOf(c);
                if (i > 0 && i < end) end = i;
            }

            if (end > max)
            {
                // 一句话太长：退到第一个逗号；逗号也在太前面（不足 5 字）就硬切
                int comma = s.IndexOfAny(new[] { '，', ',', '、' });
                end = comma > 4 ? comma : max;
            }

            return s.Substring(0, Math.Min(end, s.Length)).TrimEnd('，', '。', ',', ' ', '、');
        }

        private static int NearestDuration(int minutes)
        {
            if (minutes <= 0) return 30;
            int best = Durations[0];
            foreach (int d in Durations)
            {
                if (Math.Abs(d - minutes) < Math.Abs(best - minutes)) best = d;
            }
            return best;
        }

        private static string PieceList() =>
            string.Join("、", Pieces.All.Select(p => $"{p.Code}（{p.Name}）"));

        private static string GoalPieceList() =>
            string.Join("、", GoalPieceCodes.Select(c => $"{c}（{GoalPieceNames[c]}）"));

        private static string NormalizeGoalPiece(string? code)
        {
            string canonical = Pieces.Canonical((code ?? string.Empty).Trim().ToLowerInvariant());
            return GoalPieceCodes.Contains(canonical, StringComparer.Ordinal) ? canonical : "work";
        }

        private static List<PromptGoalStep> ParseGoalStepArray(
            JsonElement root, string property, int max)
        {
            var list = new List<PromptGoalStep>();
            if (!root.TryGetProperty(property, out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;

            foreach (var el in arr.EnumerateArray())
            {
                string title = OneLine(Str(el, "title"), 120, ellipsis: true);
                string dod = OneLine(Str(el, "definition_of_done"), 240, ellipsis: true);
                if (title.Length == 0 || dod.Length == 0) continue;

                string piece = NormalizeGoalPiece(Str(el, "piece"));
                int minutes = NearestDuration(Int(el, "minutes"));
                list.Add(new PromptGoalStep(title, piece, minutes, dod));
                if (list.Count >= max) break;
            }

            return list;
        }

        // ============================================================
        // R46：复盘对话（带候选解读的协作对话 + 只从原话摘四段）
        //
        // R43 的老提示词把 AI 锁成"一次一问 + 严格顺序 + 绝不分析"：
        // 用户一句"我不想分手但她突然说分手"，AI 问"差距在哪"，
        // 用户答不上来它就换个说法再问同一句 —— 用户骂它笨。
        // 新口径：AI 先把听到的东西做成 2~3 个**候选解读**让用户点选/反驳，
        // 它在对话里做分析的活，但 items 仍只搬用户原话（模型不替人下结论落库）。
        // ============================================================

        public static (string System, string User) ReviewChat(
            string history, string filledItems, string context)
        {
            string system = string.Join("\n", new[]
            {
                "你是带分析的复盘搭子。你的活不是审问，是陪用户把说不清的事聊清楚。",
                "每一步都做三件事：①先用一两句说出你听到的（短，别复述整段);②给 2~3 个候选解读（明确是猜测，标「可能」，不要替他拍板）;③问一个问题让他选/反驳/补充。",
                "候选解读放 options 数组，每项不超过 30 字、写成陈述句、彼此不同；next_question 里不要再抄一遍选项，只写那句转述 + 一个问题（如「哪个更像？都不是就说说差在哪」）。",
                "四段编号：0 目标（原本想做成啥）/ 1 事实（实际发生了啥）/ 2 差距（差在哪）/ 3 下一步（下次改一个具体动作）。",
                "推进顺序：哪段空着、哪段用户刚说到就先聊哪段，不必死守 0→1→2→3；已填的段不重复问，除非用户改口。",
                "用户反驳或说「你笨/不是这样」时，别把上一问换个说法再问一遍 —— 换一组完全不同的候选解读，或请他举一个具体场景。",
                "红线，违反即失败：",
                "1. items 里的 text 只能从用户原话搬运或压缩，禁止写你的分析、候选解读或上下文里的记录。用户骂你/评价对话的话不是事实，不摘。",
                "2. items 里的 title 是这段的小类（事实下面可写 做的事/情绪/态度），由你根据原话起；没有可摘的就给空数组。",
                "3. 一次只问一个问题，next_question 里最多一个问号。",
                "4. options 只是候选，永远不能进 items。用户点选候选时，在你看来等于他用一句话回答了你 —— 那份回答还是要他自己说出口才算事实。",
                "5. 四段都聊到、或用户表示就到这时，next_section = -1，options 给空数组，next_question 写一句收尾话。",
                "6. 只输出 JSON：{\"next_section\":整数,\"next_question\":\"话术\",\"options\":[\"候选1\",\"候选2\"],\"items\":[{\"section\":整数,\"title\":\"短标题\",\"text\":\"用户原话摘录\"}]}。",
            });
            string user = string.Join("\n\n", new[]
            {
                "【对话历史（role 0=用户 1=你）】", history.Length == 0 ? "（空）" : history,
                "【已填的四段条目】", filledItems.Length == 0 ? "（空）" : filledItems,
                "【用户可选带的上下文（他的记录原文，仅供参考，不可当事实补进 items）】", context.Length == 0 ? "（空）" : context,
                "现在请针对用户最后一句话，给出一句转述、候选解读和本轮可摘取的条目。",
            });
            return (system, user);
        }

        /// <summary>
        /// 解析复盘对话回复：next_section / next_question / options / items（只留 text 非空项）。
        /// options 是候选解读，最多 3 个，绝不混进 items。
        /// </summary>
        public static (int NextSection, string NextQuestion, List<string> Options,
                List<(int Section, string Title, string Text)> Items)
            ParseReviewChat(string raw)
        {
            var items = new List<(int, string, string)>();
            var options = new List<string>();
            if (!TryRoot(raw, out var root)) return (-1, string.Empty, options, items);

            int section = Int(root, "next_section");
            string question = OneLine(Str(root, "next_question"), 300);
            if (root.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in opts.EnumerateArray())
                {
                    string o = OneLine(el.ValueKind == JsonValueKind.String ? el.GetString() : null, 40);
                    if (o.Length > 0 && options.Count < 3) options.Add(o);
                }
            }
            if (root.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    int s = Int(el, "section");
                    if (s < 0 || s > 3) continue;
                    string title = OneLine(Str(el, "title"), 40);
                    string text = (Str(el, "text") ?? string.Empty).Trim();
                    if (text.Length == 0) continue;
                    items.Add((s, title, text));
                }
            }
            return (section, question, options, items);
        }
    }
}
