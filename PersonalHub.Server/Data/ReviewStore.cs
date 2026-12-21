using System;
using System.Collections.Generic;
using System.Linq;
using Google.Protobuf;
using Personalhub;

namespace personalHub.Server.Data
{
    /// <summary>复盘三张表的存储（R43）。校验结构性：标题/正文非空；版本冲突挡老端覆盖。</summary>
    public sealed class ReviewSaveResult
    {
        public bool Ok { get; private init; }
        public string? Error { get; private init; }
        public static ReviewSaveResult Success() => new() { Ok = true };
        public static ReviewSaveResult Fail(string e) => new() { Error = e };
    }

    public sealed class ReviewStore
    {
        private readonly Db _db;
        public ReviewStore(Db db) => _db = db;

        public ReviewSaveResult SaveReview(Review r)
        {
            if (r is null) return ReviewSaveResult.Fail("空复盘");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            r.Id ??= string.Empty;
            if (r.Deleted) return SoftDeleteReview(r.Id, r.UpdatedAt);
            if (r.Id.Length == 0) r.Id = Guid.NewGuid().ToString("N");
            if (r.CreatedAt == 0) r.CreatedAt = now;
            r.Title = (r.Title ?? string.Empty).Trim();
            if (r.Title.Length == 0) return ReviewSaveResult.Fail("复盘标题不能为空");
            lock (_db.Sync)
            {
                var old = _db.Conn.Find<ReviewRow>(r.Id);
                if (old is not null && r.UpdatedAt != 0 && old.UpdatedAt != 0 && r.UpdatedAt < old.UpdatedAt)
                    return ReviewSaveResult.Fail("版本冲突：服务端已有更新的数据");
                if (r.UpdatedAt == 0) r.UpdatedAt = now;
                var row = new ReviewRow
                {
                    Id = r.Id, Title = r.Title, Status = r.Status,
                    CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt, Deleted = 0,
                };
                if (old is not null) row.Deleted = old.Deleted;
                _db.Conn.InsertOrReplace(row);
            }
            return ReviewSaveResult.Success();
        }

        public ReviewSaveResult SoftDeleteReview(string id, long updatedAt = 0)
            => SoftDelete<ReviewRow>(id, updatedAt);

        public ReviewSaveResult SaveItem(ReviewItem i)
        {
            if (i is null) return ReviewSaveResult.Fail("空条目");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            i.Id ??= string.Empty;
            if (i.Deleted) return SoftDeleteItem(i.Id, i.UpdatedAt);
            if (i.Id.Length == 0) i.Id = Guid.NewGuid().ToString("N");
            if (i.CreatedAt == 0) i.CreatedAt = now;
            i.Text = (i.Text ?? string.Empty).Trim();
            if (i.Text.Length == 0) return ReviewSaveResult.Fail("条目文字不能为空");
            i.ReviewId ??= string.Empty;
            lock (_db.Sync)
            {
                var old = _db.Conn.Find<ReviewItemRow>(i.Id);
                if (old is not null && i.UpdatedAt != 0 && old.UpdatedAt != 0 && i.UpdatedAt < old.UpdatedAt)
                    return ReviewSaveResult.Fail("版本冲突：服务端已有更新的数据");
                if (i.UpdatedAt == 0) i.UpdatedAt = now;
                var row = new ReviewItemRow
                {
                    Id = i.Id, ReviewId = i.ReviewId, Section = i.Section,
                    SortOrder = i.SortOrder, Title = i.Title ?? string.Empty, Text = i.Text,
                    CreatedAt = i.CreatedAt, UpdatedAt = i.UpdatedAt, Deleted = 0,
                };
                if (old is not null) row.Deleted = old.Deleted;
                _db.Conn.InsertOrReplace(row);
            }
            return ReviewSaveResult.Success();
        }

        public ReviewSaveResult SoftDeleteItem(string id, long updatedAt = 0)
            => SoftDelete<ReviewItemRow>(id, updatedAt);

        public ReviewSaveResult SaveTurn(ChatTurn t)
        {
            if (t is null) return ReviewSaveResult.Fail("空对话轮次");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            t.Id ??= string.Empty;
            if (t.Deleted) return SoftDeleteTurn(t.Id, t.UpdatedAt);
            if (t.Id.Length == 0) t.Id = Guid.NewGuid().ToString("N");
            if (t.CreatedAt == 0) t.CreatedAt = now;
            t.ReviewId ??= string.Empty;
            lock (_db.Sync)
            {
                var old = _db.Conn.Find<ChatTurnRow>(t.Id);
                if (old is not null && t.UpdatedAt != 0 && old.UpdatedAt != 0 && t.UpdatedAt < old.UpdatedAt)
                    return ReviewSaveResult.Fail("版本冲突：服务端已有更新的数据");
                if (t.UpdatedAt == 0) t.UpdatedAt = now;
                var row = new ChatTurnRow
                {
                    Id = t.Id, ReviewId = t.ReviewId, Role = t.Role,
                    Text = t.Text ?? string.Empty, HasImage = t.ImageMark,
                    Image = t.Image?.ToByteArray() ?? Array.Empty<byte>(),
                    HasVoice = t.VoiceMark,
                    Audio = t.Audio?.ToByteArray() ?? Array.Empty<byte>(),
                    VoiceDurationMs = t.VoiceDurationMs,
                    CreatedAt = t.CreatedAt, UpdatedAt = t.UpdatedAt, Deleted = 0,
                };
                if (old is not null) row.Deleted = old.Deleted;
                _db.Conn.InsertOrReplace(row);
            }
            return ReviewSaveResult.Success();
        }

        public ReviewSaveResult SoftDeleteTurn(string id, long updatedAt = 0)
            => SoftDelete<ChatTurnRow>(id, updatedAt);

        private ReviewSaveResult SoftDelete<T>(string id, long updatedAt) where T : class, new()
        {
            if (string.IsNullOrEmpty(id)) return ReviewSaveResult.Fail("缺少 id");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lock (_db.Sync)
            {
                var old = _db.Conn.Find<T>(id);
                if (old is null) return ReviewSaveResult.Success();
                if (old is ReviewRow rr) { rr.Deleted = 1; rr.UpdatedAt = updatedAt != 0 ? updatedAt : now; _db.Conn.InsertOrReplace(rr); }
                else if (old is ReviewItemRow ri) { ri.Deleted = 1; ri.UpdatedAt = updatedAt != 0 ? updatedAt : now; _db.Conn.InsertOrReplace(ri); }
                else if (old is ChatTurnRow ct) { ct.Deleted = 1; ct.UpdatedAt = updatedAt != 0 ? updatedAt : now; _db.Conn.InsertOrReplace(ct); }
            }
            return ReviewSaveResult.Success();
        }

        public IReadOnlyList<Review> ListReviews(long from, long to, bool includeDeleted)
        {
            var where = new List<string>();
            var args = new List<object>();
            if (!includeDeleted) where.Add("deleted = 0");
            if (from > 0) { where.Add("created_at >= ?"); args.Add(from); }
            if (to > 0) { where.Add("created_at < ?"); args.Add(to); }
            string sql = "SELECT * FROM reviews";
            if (where.Count > 0) sql += " WHERE " + string.Join(" AND ", where);
            sql += " ORDER BY updated_at DESC";
            lock (_db.Sync) return _db.Conn.Query<ReviewRow>(sql, args.ToArray()).Select(ToProto).ToList();
        }

        public IReadOnlyList<ReviewItem> ListItems(string reviewId, long from, long to, bool includeDeleted)
        {
            var where = new List<string>();
            var args = new List<object>();
            if (!includeDeleted) where.Add("deleted = 0");
            if (!string.IsNullOrEmpty(reviewId)) { where.Add("review_id = ?"); args.Add(reviewId); }
            if (from > 0) { where.Add("created_at >= ?"); args.Add(from); }
            if (to > 0) { where.Add("created_at < ?"); args.Add(to); }
            string sql = "SELECT * FROM review_items";
            if (where.Count > 0) sql += " WHERE " + string.Join(" AND ", where);
            sql += " ORDER BY sort_order ASC, created_at ASC";
            lock (_db.Sync) return _db.Conn.Query<ReviewItemRow>(sql, args.ToArray()).Select(ToProto).ToList();
        }

        public IReadOnlyList<ChatTurn> ListTurns(string reviewId, long from, long to, bool includeDeleted)
        {
            var where = new List<string>();
            var args = new List<object>();
            if (!includeDeleted) where.Add("deleted = 0");
            if (!string.IsNullOrEmpty(reviewId)) { where.Add("review_id = ?"); args.Add(reviewId); }
            if (from > 0) { where.Add("created_at >= ?"); args.Add(from); }
            if (to > 0) { where.Add("created_at < ?"); args.Add(to); }
            string sql = "SELECT * FROM chat_turns";
            if (where.Count > 0) sql += " WHERE " + string.Join(" AND ", where);
            sql += " ORDER BY created_at ASC";
            lock (_db.Sync) return _db.Conn.Query<ChatTurnRow>(sql, args.ToArray()).Select(ToProto).ToList();
        }

        private static Review ToProto(ReviewRow r) => new()
        {
            Id = r.Id, Title = r.Title ?? string.Empty, Status = r.Status,
            CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt, Deleted = r.Deleted != 0,
        };
        private static ReviewItem ToProto(ReviewItemRow r) => new()
        {
            Id = r.Id, ReviewId = r.ReviewId ?? string.Empty, Section = r.Section,
            SortOrder = r.SortOrder, Title = r.Title ?? string.Empty, Text = r.Text ?? string.Empty,
            CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt, Deleted = r.Deleted != 0,
        };
        private static ChatTurn ToProto(ChatTurnRow r) => new()
        {
            Id = r.Id, ReviewId = r.ReviewId ?? string.Empty, Role = r.Role,
            Text = r.Text ?? string.Empty, ImageMark = r.HasImage,
            Image = r.Image is { Length: > 0 } ? ByteString.CopyFrom(r.Image) : ByteString.Empty,
            VoiceMark = r.HasVoice,
            Audio = r.Audio is { Length: > 0 } ? ByteString.CopyFrom(r.Audio) : ByteString.Empty,
            VoiceDurationMs = r.VoiceDurationMs,
            CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt, Deleted = r.Deleted != 0,
        };
    }
}
