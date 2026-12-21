using SQLite;

namespace personalHub.Server.Data
{
    /// <summary>
    /// ideas 表的行模型（想法），对应 proto 的 <see cref="Personalhub.Idea"/>。
    ///
    /// 只有五个业务字段：text / kind / goal_id / 时间戳 / 墓碑。
    ///
    /// **没有 title 字段**：想法只有一段正文，不拆标题和内容。
    /// 拆开的那一刻就要求用户先概括再记录，而"先概括"正是想法流失的主要原因。
    ///
    /// **没有处理状态**：不做"未处理 / 已处理 / 已归档"。
    /// 想法库是原材料仓库，不是待办清单；一旦有未处理计数，它就会变成第二个待办，
    /// 然后开始有过期感、然后就不想打开它了。
    ///
    /// kind 允许 0（未分类）：分类是事后整理的动作，不该挡在记录前面。
    /// </summary>
    [Table("ideas")]
    public class IdeaRow
    {
        [PrimaryKey, Column("id")]
        public string Id { get; set; } = string.Empty;

        [Column("text")]
        public string? Text { get; set; }

        /// <summary>0 未分类 / 1 事实 / 2 评价 / 3 计划行动 / 4 想象脑补。</summary>
        [Column("kind")]
        public int Kind { get; set; }

        /// <summary>「转成目标」之后回填的目标 id；空 = 还没转化。</summary>
        [Column("goal_id")]
        public string? GoalId { get; set; }

        [Column("created_at")]
        public long CreatedAt { get; set; }

        [Column("updated_at")]
        public long UpdatedAt { get; set; }

        [Column("deleted")]
        public int Deleted { get; set; }

        /// <summary>0 未落实 / 1 已落实。</summary>
        [Column("done")]
        public int Done { get; set; }

        /// <summary>
        /// 标记落实的时刻（Unix 毫秒）；0 = 没标过。
        ///
        /// 与 done 分开存而不是"用 updated_at 代替"：updated_at 是版本比较字段，
        /// 改一次类型它就变一次，拿它当落实时间会得到"最后一次改动的时间"，答案是错的。
        /// </summary>
        [Column("done_at")]
        public long DoneAt { get; set; }

        /// <summary>0 普通 / 1 信念（R8）。信念 = 这句要一遍一遍往脑子里刻。</summary>
        [Column("is_belief")]
        public int IsBelief { get; set; }

        /// <summary>拼词拼对次数（R8）。只增不减。</summary>
        [Column("practice_count")]
        public int PracticeCount { get; set; }

        /// <summary>最后一次拼对的时刻（Unix 毫秒）；0 = 没练过。</summary>
        [Column("last_practiced_at")]
        public long LastPracticedAt { get; set; }

        /// <summary>0 普通 / 1 作废（R8.2）。作废 = 不认这条了，但不删。</summary>
        [Column("is_voided")]
        public int IsVoided { get; set; }

        /// <summary>作废时刻（Unix 毫秒）；0 = 没作废过（恢复时清零）。</summary>
        [Column("voided_at")]
        public long VoidedAt { get; set; }

        /// <summary>
        /// 落实成果的链接（R9）：obsidian:// URI 或普通路径；空 = 没留。
        /// 软引用 —— 系统不校验文件是否存在，跳转交给操作系统 / 对应 app。
        /// </summary>
        [Column("artifact_uri")]
        public string? ArtifactUri { get; set; }

        /// <summary>R39：成果类型 0 文字/链接 / 1 图片 / 2 语音（占位）。</summary>
        [Column("artifact_kind")]
        public int ArtifactKind { get; set; }

        /// <summary>R39：成果文字。文字类=链接/内容；图片/语音类=说明。</summary>
        [Column("artifact_text")]
        public string? ArtifactText { get; set; }

        /// <summary>R39：压缩后的 JPEG 本体。BLOB 单独一列，不跟文字混读。</summary>
        [Column("artifact_image")]
        public byte[]? ArtifactImage { get; set; }

        /// <summary>
        /// 计划行动的二次分类，只对 kind = 3 有意义：0 能干的（默认）/ 1 计划。
        ///
        /// 这两个值回答的是**形状**（现在能不能动手），不是意图。
        /// 「打算做」可以打上 kind=3，但「打算做 ≠ 现在能做」——
        /// 混在一起的后果是想法库里一半的条目永远不会有"做完"的一天。
        /// </summary>
        [Column("plan_kind")]
        public int PlanKind { get; set; }

        /// <summary>紧急：**过了这周就不值钱了**，不是"今天必须做"。</summary>
        [Column("urgent")]
        public int Urgent { get; set; }

        /// <summary>重要：没它也行，但有它别的事会更顺。</summary>
        [Column("important")]
        public int Important { get; set; }

        /// <summary>R45：拖进Ⅰ写下的「今天做」日期（yyyy-MM-dd），空 = 没标。</summary>
        [Column("today_pick")]
        public string? TodayPick { get; set; }
    }
}
