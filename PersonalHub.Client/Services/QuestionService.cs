using PersonalHub.Client.Data;

namespace PersonalHub.Client.Services
{
    /// <summary>问题本列表里的一行：问题 + 查出来的回答数 / 最近回答时刻。</summary>
    public sealed record QuestionRow(
        LocalQuestion Question,
        int AnswerCount,
        long LastAnsweredAt);

    /// <summary>
    /// 问题本服务（R41）：问题的增删改 + 回答的增删改 + 摘要查询。
    ///
    /// 回答数 / 最近回答时刻一律现查，不落库 —— 删一条回答之后存下来的计数会永久错掉。
    /// 图片本体在 answer_images 表，这里只负责读写，列表页靠 ArtifactKind 判断"有没有图"，不读 BLOB。
    /// </summary>
    public sealed class QuestionService
    {
        private readonly LocalRecordStore<LocalQuestion> _questions;
        private readonly LocalRecordStore<LocalAnswer> _answers;
        private readonly AnswerImageStore _images;
        private readonly AnswerVoiceStore _voices;

        public QuestionService(
            LocalRecordStore<LocalQuestion> questions,
            LocalRecordStore<LocalAnswer> answers,
            AnswerImageStore images,
            AnswerVoiceStore voices)
        {
            _questions = questions;
            _answers = answers;
            _images = images;
            _voices = voices;
        }

        // ---- 问题 ----

        private async Task<LocalQuestion?> FindQuestionAsync(string id)
            => (await _questions.GetAllAsync().ConfigureAwait(false)).FirstOrDefault(q => q.Id == id);

        private async Task<LocalAnswer?> FindAnswerAsync(string id)
            => (await _answers.GetAllAsync().ConfigureAwait(false)).FirstOrDefault(a => a.Id == id);

        /// <summary>问题列表，按最近回答时间倒序（刚答过的冒上面），从没答过的按创建时间排后面。</summary>
        public async Task<List<QuestionRow>> ListAsync(CancellationToken ct = default)
        {
            var all = await _questions.GetAllAsync().ConfigureAwait(false);
            var answers = await _answers.GetAllAsync().ConfigureAwait(false);
            var live = answers.Where(a => !a.Deleted).ToList();

            var rows = all
                .Where(q => !q.Deleted)
                .Select(q =>
                {
                    var mine = live.Where(a => a.QuestionId == q.Id).ToList();
                    long last = mine.Count == 0 ? 0 : mine.Max(a => a.CreatedAt);
                    return new QuestionRow(q, mine.Count, last);
                })
                .OrderByDescending(r => r.LastAnsweredAt)
                .ThenByDescending(r => r.Question.CreatedAt)
                .ToList();
            ct.ThrowIfCancellationRequested();
            return rows;
        }

        public async Task<LocalQuestion> AddQuestionAsync(string title, CancellationToken ct = default)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var q = new LocalQuestion
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = (title ?? string.Empty).Trim(),
                CreatedAt = now,
                UpdatedAt = now,
            };
            await _questions.InsertAsync(q).ConfigureAwait(false);
            return q;
        }

        /// <summary>软删问题 + 它下面所有回答（墓碑同步到服务端，换机不再出现）。</summary>
        public async Task DeleteQuestionAsync(string questionId, CancellationToken ct = default)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var q = await FindQuestionAsync(questionId).ConfigureAwait(false);
            if (q is not null)
            {
                q.Deleted = true;
                q.UpdatedAt = now;
                await _questions.UpdateAsync(q).ConfigureAwait(false);
            }
            foreach (var a in await _answers.GetAllAsync().ConfigureAwait(false))
            {
                if (a.QuestionId != questionId || a.Deleted) continue;
                a.Deleted = true;
                a.UpdatedAt = now;
                await _answers.UpdateAsync(a).ConfigureAwait(false);
            }
        }

        public async Task RenameQuestionAsync(string questionId, string title, CancellationToken ct = default)
        {
            var q = await FindQuestionAsync(questionId).ConfigureAwait(false);
            if (q is null) return;
            q.Title = (title ?? string.Empty).Trim();
            q.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await _questions.UpdateAsync(q).ConfigureAwait(false);
        }

        // ---- 回答 ----

        public async Task<List<LocalAnswer>> AnswersAsync(string questionId, CancellationToken ct = default)
        {
            var all = await _answers.GetAllAsync().ConfigureAwait(false);
            return all
                .Where(a => a.QuestionId == questionId && !a.Deleted)
                .OrderBy(a => a.CreatedAt)
                .ToList();
        }

        /// <summary>新增回答；图片本体写 answer_images，语音本体写 answer_voices（都不是一种就忽略）。</summary>
        public async Task<LocalAnswer> AddAnswerAsync(
            string questionId, string text, int artifactKind, string artifactText,
            byte[] imageBytes, int width, int height,
            byte[] audioBytes = null!, long voiceDurationMs = 0, CancellationToken ct = default)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var a = new LocalAnswer
            {
                Id = Guid.NewGuid().ToString("N"),
                QuestionId = questionId,
                Text = (text ?? string.Empty).Trim(),
                ArtifactKind = artifactKind,
                ArtifactText = (artifactText ?? string.Empty).Trim(),
                VoiceDurationMs = artifactKind == 2 ? voiceDurationMs : 0,
                CreatedAt = now,
                UpdatedAt = now,
            };
            await _answers.InsertAsync(a).ConfigureAwait(false);
            if (artifactKind == 1 && imageBytes.Length > 0)
            {
                await _images.SaveAsync(new AnswerImage
                {
                    AnswerId = a.Id,
                    Jpeg = imageBytes,
                    Width = width,
                    Height = height,
                    UpdatedAt = now,
                }).ConfigureAwait(false);
            }
            if (artifactKind == 2 && audioBytes is { Length: > 0 })
            {
                await _voices.SaveAsync(new AnswerVoice
                {
                    AnswerId = a.Id,
                    Audio = audioBytes,
                    DurationMs = voiceDurationMs,
                    UpdatedAt = now,
                }).ConfigureAwait(false);
            }
            return a;
        }

        public async Task DeleteAnswerAsync(string answerId, CancellationToken ct = default)
        {
            var a = await FindAnswerAsync(answerId).ConfigureAwait(false);
            if (a is null) return;
            a.Deleted = true;
            a.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await _answers.UpdateAsync(a).ConfigureAwait(false);
            await _images.DeleteAsync(a.Id).ConfigureAwait(false);
            await _voices.DeleteAsync(a.Id).ConfigureAwait(false);
        }

        public Task<AnswerImage?> ImageAsync(string answerId) => _images.GetAsync(answerId);

        public Task<AnswerVoice?> VoiceAsync(string answerId) => _voices.GetAsync(answerId);
    }
}
