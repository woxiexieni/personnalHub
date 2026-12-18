using Grpc.Core;
using Personalhub;
using personalHub.Server.Data;

namespace personalHub.Server.Services
{
    /// <summary>
    /// 问题本接口（R41）：问题与回答各自的上传 + 查询。
    /// 一条坏记录（标题/正文空）单条失败，不影响整批；客户端保持 Synced=false 下次重试。
    /// </summary>
    public sealed class QuestionServiceImpl : QuestionService.QuestionServiceBase
    {
        private readonly QuestionStore _store;

        public QuestionServiceImpl(QuestionStore store) => _store = store;

        public override Task<UploadQuestionsResponse> UploadQuestions(
            UploadQuestionsRequest request, ServerCallContext context)
        {
            var resp = new UploadQuestionsResponse();
            foreach (var q in request.Questions)
            {
                var r = _store.SaveQuestion(q);
                if (r.Ok) resp.AcceptedCount++;
                else
                {
                    resp.FailedIds.Add(q.Id ?? string.Empty);
                    if (string.IsNullOrEmpty(resp.ErrorMsg)) resp.ErrorMsg = r.Error;
                }
            }
            return Task.FromResult(resp);
        }

        public override Task<QuestionList> ListQuestions(
            ListQuestionsRequest request, ServerCallContext context)
        {
            var list = new QuestionList();
            list.Questions.AddRange(_store.ListQuestions(request.From, request.To, request.IncludeDeleted));
            return Task.FromResult(list);
        }

        public override Task<UploadAnswersResponse> UploadAnswers(
            UploadAnswersRequest request, ServerCallContext context)
        {
            var resp = new UploadAnswersResponse();
            foreach (var a in request.Answers)
            {
                var r = _store.SaveAnswer(a);
                if (r.Ok) resp.AcceptedCount++;
                else
                {
                    resp.FailedIds.Add(a.Id ?? string.Empty);
                    if (string.IsNullOrEmpty(resp.ErrorMsg)) resp.ErrorMsg = r.Error;
                }
            }
            return Task.FromResult(resp);
        }

        public override Task<AnswerList> ListAnswers(
            ListAnswersRequest request, ServerCallContext context)
        {
            var list = new AnswerList();
            list.Answers.AddRange(_store.ListAnswers(
                request.QuestionId, request.From, request.To, request.IncludeDeleted));
            return Task.FromResult(list);
        }
    }
}
