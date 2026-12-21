using System;
using System.Collections.Generic;
using System.Linq;
using Google.Protobuf;
using Personalhub;

namespace personalHub.Server.Data
{
    /// <summary>单条写入结果（与其它 Store 同一套路）。</summary>
    public sealed class QuestionSaveResult
    {
        public bool Ok { get; private init; }
        public string? Error { get; private init; }

        public static QuestionSaveResult Success() => new() { Ok = true };
        public static QuestionSaveResult Fail(string error) => new() { Error = error };
    }

    /// <summary>
    /// 问题本存储（R41）：母表 questions + 子表 answers。
    /// 校验只有结构性两条：标题/正文非空。没有判据/试法那套控制环 —— 那是问题卡的事。
    /// 版本冲突按 updated_at 比（老端回写覆盖新数据 = 丢回答，必须挡）。
    /// </summary>
    public sealed class QuestionStore
    {
        private readonly Db _db;

        public QuestionStore(Db db) => _db = db;

        public QuestionSaveResult SaveQuestion(Question q)
        {
            if (q is null) return QuestionSaveResult.Fail("空问题");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            q.Id ??= string.Empty;
            if (q.Deleted) return SoftdeleteQuestion(q.Id, q.UpdatedAt);
            if (q.Id.Length == 0) q.Id = Guid.NewGuid().ToString("N");
            if (q.CreatedAt == 0) q.CreatedAt = now;
            q.Title = (q.Title ?? string.Empty).Trim();
            if (q.Title.Length == 0) return QuestionSaveResult.Fail("问题标题不能为空");

            lock (_db.Sync)
            {
                var old = _db.Conn.Find<QuestionRow>(q.Id);
                if (old is not null && q.UpdatedAt != 0 && old.UpdatedAt != 0 && q.UpdatedAt < old.UpdatedAt)
                    return QuestionSaveResult.Fail("版本冲突：服务端已有更新的数据");
                if (q.UpdatedAt == 0) q.UpdatedAt = now;
                var row = new QuestionRow
                {
                    Id = q.Id, Title = q.Title, CreatedAt = q.CreatedAt,
                    UpdatedAt = q.UpdatedAt, Deleted = 0,
                };
                if (old is not null) row.Deleted = old.Deleted;
                _db.Conn.InsertOrReplace(row);
            }
            return QuestionSaveResult.Success();
        }

        public QuestionSaveResult SoftdeleteQuestion(string id, long updatedAt = 0)
        {
            if (string.IsNullOrEmpty(id)) return QuestionSaveResult.Fail("缺少问题 id");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lock (_db.Sync)
            {
                var old = _db.Conn.Find<QuestionRow>(id);
                if (old is null) return QuestionSaveResult.Success();
                old.Deleted = 1;
                old.UpdatedAt = updatedAt != 0 ? updatedAt : now;
                _db.Conn.InsertOrReplace(old);
            }
            return QuestionSaveResult.Success();
        }

        public QuestionSaveResult SaveAnswer(Answer a)
        {
            if (a is null) return QuestionSaveResult.Fail("空回答");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            a.Id ??= string.Empty;
            if (a.Deleted) return SoftdeleteAnswer(a.Id, a.UpdatedAt);
            if (a.Id.Length == 0) a.Id = Guid.NewGuid().ToString("N");
            if (a.CreatedAt == 0) a.CreatedAt = now;
            a.Text = (a.Text ?? string.Empty).Trim();
            bool hasAudio = a.VoiceMark == 1 || (a.Audio?.Length ?? 0) > 0;
            if (a.Text.Length == 0 && a.ArtifactImage is null && !hasAudio)
                return QuestionSaveResult.Fail("回答正文不能为空");
            a.QuestionId ??= string.Empty;

            lock (_db.Sync)
            {
                var old = _db.Conn.Find<AnswerRow>(a.Id);
                if (old is not null && a.UpdatedAt != 0 && old.UpdatedAt != 0 && a.UpdatedAt < old.UpdatedAt)
                    return QuestionSaveResult.Fail("版本冲突：服务端已有更新的数据");
                if (a.UpdatedAt == 0) a.UpdatedAt = now;
                var row = new AnswerRow
                {
                    Id = a.Id, QuestionId = a.QuestionId, Text = a.Text,
                    ArtifactKind = a.ArtifactKind, ArtifactText = a.ArtifactText ?? string.Empty,
                    ArtifactImage = a.ArtifactImage?.ToByteArray() ?? Array.Empty<byte>(),
                    VoiceMark = hasAudio ? 1 : 0,
                    Audio = a.Audio?.ToByteArray() ?? Array.Empty<byte>(),
                    VoiceDurationMs = a.VoiceDurationMs,
                    CreatedAt = a.CreatedAt, UpdatedAt = a.UpdatedAt, Deleted = 0,
                };
                if (old is not null) row.Deleted = old.Deleted;
                _db.Conn.InsertOrReplace(row);
            }
            return QuestionSaveResult.Success();
        }

        public QuestionSaveResult SoftdeleteAnswer(string id, long updatedAt = 0)
        {
            if (string.IsNullOrEmpty(id)) return QuestionSaveResult.Fail("缺少回答 id");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lock (_db.Sync)
            {
                var old = _db.Conn.Find<AnswerRow>(id);
                if (old is null) return QuestionSaveResult.Success();
                old.Deleted = 1;
                old.UpdatedAt = updatedAt != 0 ? updatedAt : now;
                _db.Conn.InsertOrReplace(old);
            }
            return QuestionSaveResult.Success();
        }

        public IReadOnlyList<Question> ListQuestions(long from, long to, bool includeDeleted)
        {
            var where = new List<string>();
            var args = new List<object>();
            if (!includeDeleted) where.Add("deleted = 0");
            if (from > 0) { where.Add("created_at >= ?"); args.Add(from); }
            if (to > 0) { where.Add("created_at < ?"); args.Add(to); }
            string sql = "SELECT * FROM questions";
            if (where.Count > 0) sql += " WHERE " + string.Join(" AND ", where);
            sql += " ORDER BY updated_at DESC";
            lock (_db.Sync)
            {
                return _db.Conn.Query<QuestionRow>(sql, args.ToArray()).Select(ToProto).ToList();
            }
        }

        public IReadOnlyList<Answer> ListAnswers(string questionId, long from, long to, bool includeDeleted)
        {
            var where = new List<string>();
            var args = new List<object>();
            if (!includeDeleted) where.Add("deleted = 0");
            if (!string.IsNullOrEmpty(questionId)) { where.Add("question_id = ?"); args.Add(questionId); }
            if (from > 0) { where.Add("created_at >= ?"); args.Add(from); }
            if (to > 0) { where.Add("created_at < ?"); args.Add(to); }
            string sql = "SELECT * FROM answers";
            if (where.Count > 0) sql += " WHERE " + string.Join(" AND ", where);
            sql += " ORDER BY created_at ASC";
            lock (_db.Sync)
            {
                return _db.Conn.Query<AnswerRow>(sql, args.ToArray()).Select(ToProto).ToList();
            }
        }

        private static Question ToProto(QuestionRow r) => new()
        {
            Id = r.Id, Title = r.Title ?? string.Empty,
            CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt, Deleted = r.Deleted != 0,
        };

        private static Answer ToProto(AnswerRow r) => new()
        {
            Id = r.Id, QuestionId = r.QuestionId ?? string.Empty, Text = r.Text ?? string.Empty,
            ArtifactKind = r.ArtifactKind, ArtifactText = r.ArtifactText ?? string.Empty,
            ArtifactImage = r.ArtifactImage is { Length: > 0 }
                ? ByteString.CopyFrom(r.ArtifactImage) : ByteString.Empty,
            VoiceMark = r.VoiceMark,
            Audio = r.Audio is { Length: > 0 } ? ByteString.CopyFrom(r.Audio) : ByteString.Empty,
            VoiceDurationMs = r.VoiceDurationMs,
            CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt, Deleted = r.Deleted != 0,
        };
    }
}
