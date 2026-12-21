using PersonalHub.Client.Data;

namespace PersonalHub.Client.Services
{
    /// <summary>复盘列表的一行 + 它的四段条目（一次查出来，卡片内嵌展开用）。</summary>
    public sealed record ReviewBundle(
        LocalReview Review,
        Dictionary<int, List<LocalReviewItem>> Sections,
        List<LocalChatTurn> Turns);

    /// <summary>
    /// 复盘服务（R43）：复盘增删改 + 四段条目 + 对话轮次。
    /// 四段固定 Section=0目标/1事实/2差距/3下一步；每段下多条，按 SortOrder。
    /// </summary>
    public sealed class ReviewService
    {
        public const int SecGoal = 0;
        public const int SecFact = 1;
        public const int SecGap = 2;
        public const int SecNext = 3;

        public static readonly string[] SectionNames = { "目标", "事实", "差距", "下一步" };

        private readonly LocalRecordStore<LocalReview> _reviews;
        private readonly LocalRecordStore<LocalReviewItem> _items;
        private readonly LocalRecordStore<LocalChatTurn> _turns;
        private readonly ReviewChatImageStore _images;
        private readonly ReviewChatVoiceStore _voices;
        private readonly LocalRecordStore<LocalIdea> _ideas;

        public ReviewService(
            LocalRecordStore<LocalReview> reviews,
            LocalRecordStore<LocalReviewItem> items,
            LocalRecordStore<LocalChatTurn> turns,
            ReviewChatImageStore images,
            ReviewChatVoiceStore voices,
            LocalRecordStore<LocalIdea> ideas)
        {
            _reviews = reviews;
            _items = items;
            _turns = turns;
            _images = images;
            _voices = voices;
            _ideas = ideas;
        }

        public async Task<List<LocalReview>> ListAsync(CancellationToken ct = default)
        {
            var all = await _reviews.GetAllAsync().ConfigureAwait(false);
            return all.Where(r => !r.Deleted)
                .OrderByDescending(r => r.CreatedAt).ToList();
        }

        public async Task<ReviewBundle?> BundleAsync(string reviewId, CancellationToken ct = default)
        {
            var all = await _reviews.GetAllAsync().ConfigureAwait(false);
            var review = all.FirstOrDefault(r => r.Id == reviewId && !r.Deleted);
            if (review is null) return null;

            var items = await _items.GetAllAsync().ConfigureAwait(false);
            var sections = items.Where(i => i.ReviewId == reviewId && !i.Deleted)
                .GroupBy(i => i.Section)
                .ToDictionary(g => g.Key,
                    g => g.OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt).ToList());

            var turns = await _turns.GetAllAsync().ConfigureAwait(false);
            var chat = turns.Where(t => t.ReviewId == reviewId && !t.Deleted)
                .OrderBy(t => t.CreatedAt).ToList();

            return new ReviewBundle(review, sections, chat);
        }

        public async Task<LocalReview> CreateAsync(string title, CancellationToken ct = default)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var r = new LocalReview
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = (title ?? string.Empty).Trim(),
                Status = 0,
                CreatedAt = now,
                UpdatedAt = now,
            };
            await _reviews.InsertAsync(r).ConfigureAwait(false);
            return r;
        }

        public async Task FinishAsync(string reviewId, string title, CancellationToken ct = default)
        {
            var all = await _reviews.GetAllAsync().ConfigureAwait(false);
            var r = all.FirstOrDefault(x => x.Id == reviewId);
            if (r is null) return;
            if (!string.IsNullOrWhiteSpace(title)) r.Title = title.Trim();
            r.Status = 1;
            r.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await _reviews.UpdateAsync(r).ConfigureAwait(false);
        }

        public async Task RenameAsync(string reviewId, string title, CancellationToken ct = default)
        {
            var all = await _reviews.GetAllAsync().ConfigureAwait(false);
            var r = all.FirstOrDefault(x => x.Id == reviewId);
            if (r is null) return;
            r.Title = (title ?? string.Empty).Trim();
            r.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await _reviews.UpdateAsync(r).ConfigureAwait(false);
        }

        public async Task DeleteAsync(string reviewId, CancellationToken ct = default)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var all = await _reviews.GetAllAsync().ConfigureAwait(false);
            var r = all.FirstOrDefault(x => x.Id == reviewId);
            if (r is not null)
            {
                r.Deleted = true;
                r.UpdatedAt = now;
                await _reviews.UpdateAsync(r).ConfigureAwait(false);
            }
            foreach (var i in await _items.GetAllAsync().ConfigureAwait(false))
            {
                if (i.ReviewId != reviewId || i.Deleted) continue;
                i.Deleted = true; i.UpdatedAt = now;
                await _items.UpdateAsync(i).ConfigureAwait(false);
            }
            foreach (var t in await _turns.GetAllAsync().ConfigureAwait(false))
            {
                if (t.ReviewId != reviewId || t.Deleted) continue;
                t.Deleted = true; t.UpdatedAt = now;
                await _turns.UpdateAsync(t).ConfigureAwait(false);
            }
        }

        // ---- 四段条目 ----

        public async Task ClearItemsAsync(string reviewId, CancellationToken ct = default)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var i in await _items.GetAllAsync().ConfigureAwait(false))
            {
                if (i.ReviewId != reviewId || i.Deleted) continue;
                i.Deleted = true; i.UpdatedAt = now;
                await _items.UpdateAsync(i).ConfigureAwait(false);
            }
        }

        /// <summary>批量写入一个段的分拣结果。每条独立记录，可单独编辑/同步。</summary>
        public async Task AddItemsAsync(string reviewId, int section,
            IEnumerable<(string Title, string Text)> items, CancellationToken ct = default)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            int order = 0;
            foreach (var (title, text) in items)
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                await _items.InsertAsync(new LocalReviewItem
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ReviewId = reviewId,
                    Section = section,
                    SortOrder = order++,
                    Title = (title ?? string.Empty).Trim(),
                    Text = text.Trim(),
                    CreatedAt = now,
                    UpdatedAt = now,
                }).ConfigureAwait(false);
            }
        }

        public async Task UpdateItemAsync(LocalReviewItem item, CancellationToken ct = default)
        {
            item.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await _items.UpdateAsync(item).ConfigureAwait(false);
        }

        public async Task DeleteItemAsync(LocalReviewItem item, CancellationToken ct = default)
        {
            item.Deleted = true;
            item.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await _items.UpdateAsync(item).ConfigureAwait(false);
        }

        // ---- 对话轮次 ----

        public async Task<LocalChatTurn> AddTurnAsync(string reviewId, int role, string text, CancellationToken ct = default)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var t = new LocalChatTurn
            {
                Id = Guid.NewGuid().ToString("N"),
                ReviewId = reviewId,
                Role = role,
                Text = text ?? string.Empty,
                CreatedAt = now,
                UpdatedAt = now,
            };
            await _turns.InsertAsync(t).ConfigureAwait(false);
            return t;
        }

        public Task<ChatImage?> ImageAsync(string turnId) => _images.GetAsync(turnId);

        public async Task AttachImageAsync(string turnId, byte[] jpeg, CancellationToken ct = default)
        {
            var all = await _turns.GetAllAsync().ConfigureAwait(false);
            var t = all.FirstOrDefault(x => x.Id == turnId);
            if (t is null) return;
            t.HasImage = 1;
            t.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await _turns.UpdateAsync(t).ConfigureAwait(false);
            await _images.SaveAsync(new ChatImage { TurnId = turnId, Jpeg = jpeg, UpdatedAt = t.UpdatedAt })
                .ConfigureAwait(false);
        }

        public Task<ChatVoice?> VoiceAsync(string turnId) => _voices.GetAsync(turnId);

        /// <summary>给一轮对话挂上语音本体（R45）。转写文字已在 AddTurnAsync 的 text 里。</summary>
        public async Task AttachVoiceAsync(string turnId, byte[] audio, long durationMs, CancellationToken ct = default)
        {
            var all = await _turns.GetAllAsync().ConfigureAwait(false);
            var t = all.FirstOrDefault(x => x.Id == turnId);
            if (t is null) return;
            t.HasVoice = 1;
            t.VoiceDurationMs = durationMs;
            t.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await _turns.UpdateAsync(t).ConfigureAwait(false);
            await _voices.SaveAsync(new ChatVoice
            {
                TurnId = turnId, Audio = audio, DurationMs = durationMs, UpdatedAt = t.UpdatedAt,
            }).ConfigureAwait(false);
        }

        /// <summary>清掉这次复盘已有的对话轮次（软删）。重写对话前调用，避免重复。</summary>
        public async Task ClearTurnsAsync(string reviewId, CancellationToken ct = default)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var t in await _turns.GetAllAsync().ConfigureAwait(false))
            {
                if (t.ReviewId != reviewId || t.Deleted) continue;
                t.Deleted = true; t.UpdatedAt = now;
                await _turns.UpdateAsync(t).ConfigureAwait(false);
            }
        }

        // ---- 给 AI 的上下文（设计稿批注 L29：给 AI 权限看我的记录）----

        private static readonly string[] KindNames = { "未分类", "事实", "评价", "计划行动", "脑补" };

        private static string Clip(string? s, int max)
        {
            s = (s ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        /// <summary>
        /// 拼给 AI 的上下文行（纯文本、只读、不外传敏感字段）：
        /// ① 其它复盘里的「差距 / 下一步」（最有参考价值）② 最近的想法（计划行动优先）。
        /// 用户当前这句话里的字能对上的排前面，其余按时间补满 maxLines 条。
        /// 服务端无状态——这些行随请求带过去，用完即弃。
        /// </summary>
        public async Task<List<string>> BuildContextAsync(string reviewId, string query, int maxLines = 10)
        {
            var candidates = new List<(string Line, bool Hot)>();

            // ① 其它复盘的结论
            var reviews = await _reviews.GetAllAsync().ConfigureAwait(false);
            var items = await _items.GetAllAsync().ConfigureAwait(false);
            foreach (var r in reviews.Where(x => !x.Deleted && x.Id != reviewId)
                         .OrderByDescending(x => x.UpdatedAt).Take(3))
            {
                string title = Clip(r.Title, 16);
                foreach (var it in items
                             .Where(i => !i.Deleted && i.ReviewId == r.Id
                                         && (i.Section == SecNext || i.Section == SecGap))
                             .OrderBy(i => i.Section).ThenBy(i => i.SortOrder).Take(3))
                    candidates.Add(($"上次复盘「{title}」·{SectionNames[it.Section]}：{Clip(it.Text, 60)}", false));
            }

            // ② 最近的想法（计划行动/评价优先，最靠前）
            var ideas = (await _ideas.GetAllAsync().ConfigureAwait(false))
                .Where(i => !i.Deleted && !i.IsVoided && !string.IsNullOrWhiteSpace(i.Text))
                .OrderByDescending(i => i.Kind == 3 ? 1 : 0)
                .ThenByDescending(i => i.UpdatedAt).Take(40);
            foreach (var i in ideas)
            {
                string kind = i.Kind >= 0 && i.Kind < KindNames.Length ? KindNames[i.Kind] : "想法";
                candidates.Add(($"我的想法[{kind}]：{Clip(i.Text, 60)}", i.Kind == 3));
            }

            if (candidates.Count == 0) return new List<string>();

            // 关键词命中：query 里每个汉字当 1 分，命中候选行就算（中文不分词，按单字打分足够用）
            var chars = (query ?? string.Empty).Where(c => c >= 0x4E00 && c <= 0x9FFF)
                .Distinct().Take(24).ToList();

            int Score(string line)
            {
                int s = 0;
                foreach (char c in chars) if (line.Contains(c)) s++;
                return s;
            }

            return candidates
                .Select(c => (c.Line, Score: Score(c.Line), c.Hot))
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Hot)
                .Select(x => x.Line)
                .Distinct()
                .Take(maxLines)
                .ToList();
        }
    }
}
