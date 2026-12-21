using System.Linq;
using System.Text;
using Grpc.Core;
using Personalhub;
using personalHub.Server.Ai;
using personalHub.Server.Data;

namespace personalHub.Server.Services
{
    /// <summary>
    /// 复盘接口（R43）：三张表的上传/查询 + AI 对话。
    /// 对话是用户主动触发；服务端无状态，对话历史和上下文都由客户端带来，不落库。
    /// </summary>
    public sealed class ReviewServiceImpl : ReviewService.ReviewServiceBase
    {
        private readonly ReviewStore _store;
        private readonly AiConfig _config;
        private readonly DeepSeekClient _llm;

        public ReviewServiceImpl(ReviewStore store, AiConfig config, DeepSeekClient llm)
        {
            _store = store;
            _config = config;
            _llm = llm;
        }

        public override Task<UploadReviewsResponse> UploadReviews(
            UploadReviewsRequest request, ServerCallContext context)
        {
            var resp = new UploadReviewsResponse();
            foreach (var r in request.Reviews)
            {
                var x = _store.SaveReview(r);
                if (x.Ok) resp.AcceptedCount++;
                else { resp.FailedIds.Add(r.Id ?? string.Empty); if (string.IsNullOrEmpty(resp.ErrorMsg)) resp.ErrorMsg = x.Error; }
            }
            return Task.FromResult(resp);
        }

        public override Task<ReviewList> ListReviews(ListReviewsRequest request, ServerCallContext context)
        {
            var list = new ReviewList();
            list.Reviews.AddRange(_store.ListReviews(request.From, request.To, request.IncludeDeleted));
            return Task.FromResult(list);
        }

        public override Task<UploadReviewItemsResponse> UploadReviewItems(
            UploadReviewItemsRequest request, ServerCallContext context)
        {
            var resp = new UploadReviewItemsResponse();
            foreach (var i in request.Items)
            {
                var x = _store.SaveItem(i);
                if (x.Ok) resp.AcceptedCount++;
                else { resp.FailedIds.Add(i.Id ?? string.Empty); if (string.IsNullOrEmpty(resp.ErrorMsg)) resp.ErrorMsg = x.Error; }
            }
            return Task.FromResult(resp);
        }

        public override Task<ReviewItemList> ListReviewItems(ListReviewItemsRequest request, ServerCallContext context)
        {
            var list = new ReviewItemList();
            list.Items.AddRange(_store.ListItems(request.ReviewId, request.From, request.To, request.IncludeDeleted));
            return Task.FromResult(list);
        }

        public override Task<UploadChatTurnsResponse> UploadChatTurns(
            UploadChatTurnsRequest request, ServerCallContext context)
        {
            var resp = new UploadChatTurnsResponse();
            foreach (var t in request.Turns)
            {
                var x = _store.SaveTurn(t);
                if (x.Ok) resp.AcceptedCount++;
                else { resp.FailedIds.Add(t.Id ?? string.Empty); if (string.IsNullOrEmpty(resp.ErrorMsg)) resp.ErrorMsg = x.Error; }
            }
            return Task.FromResult(resp);
        }

        public override Task<ChatTurnList> ListChatTurns(ListChatTurnsRequest request, ServerCallContext context)
        {
            var list = new ChatTurnList();
            list.Turns.AddRange(_store.ListTurns(request.ReviewId, request.From, request.To, request.IncludeDeleted));
            return Task.FromResult(list);
        }

        /// <summary>AI 复盘对话：一次一问 + 分拣。失败返回 ok=false，客户端降级为"这句没整理出来"。</summary>
        public override async Task<ChatReviewReply> ChatReview(
            ChatReviewRequest request, ServerCallContext context)
        {
            var resp = new ChatReviewReply();
            var cfg = _config.Current;
            if (!cfg.Configured)
            {
                resp.ErrorMsg = cfg.Hint;
                return resp;
            }

            var history = new StringBuilder();
            foreach (var t in request.History)
            {
                history.AppendLine(t.Role == 0 ? $"用户：{t.Text}" : $"搭子：{t.Text}");
            }

            var filled = new StringBuilder();
            foreach (var i in request.FilledItems)
            {
                filled.AppendLine($"段{i.Section}｜{i.Title}｜{i.Text}");
            }

            var contextLines = new StringBuilder();
            foreach (var line in request.ContextLines)
            {
                if (!string.IsNullOrWhiteSpace(line)) contextLines.AppendLine("- " + line);
            }

            var (system, user) = AiPrompts.ReviewChat(
                history.ToString(), filled.ToString(), contextLines.ToString());
            var reply = await _llm.ChatJsonAsync(cfg, system, user, context.CancellationToken)
                .ConfigureAwait(false);
            if (!reply.Ok)
            {
                resp.ErrorMsg = reply.Error;
                return resp;
            }

            var (nextSection, question, options, items) = AiPrompts.ParseReviewChat(reply.Content);
            resp.Ok = true;
            resp.NextSection = nextSection;
            resp.NextQuestion = question;
            // R46：候选解读只作点选用，绝不进 items（四段只搬用户原话）。
            resp.Options.AddRange(options);
            foreach (var (s, title, text) in items)
            {
                resp.Items.Add(new AiItemDraft { Section = s, Title = title, Text = text });
            }
            return resp;
        }
    }
}
