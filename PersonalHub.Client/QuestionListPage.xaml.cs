using PersonalHub.Client.Controls;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 问题本列表（R41）：一个问题一行，按最近回答时间排（刚答过的冒上面）。
    /// 右上角 ＋ 提新问题；点行进详情回答流。
    /// </summary>
    public partial class QuestionListPage : ContentPage
    {
        private readonly QuestionService _svc;

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Blue = Color.FromArgb("#185FA5");
        private static readonly Color CardBorder = Color.FromArgb("#E3E0D8");

        public QuestionListPage(QuestionService svc)
        {
            InitializeComponent();
            _svc = svc;

            ToolbarItems.Add(new ToolbarItem
            {
                Text = "＋",
                Order = ToolbarItemOrder.Primary,
                Priority = 1,
                Command = new Command(async () => await OnAddAsync()),
            });
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await LoadAsync();
        }

        private async Task LoadAsync()
        {
            var rows = await _svc.ListAsync();
            Rows.Children.Clear();
            EmptyLabel.IsVisible = rows.Count == 0;

            foreach (var row in rows)
                Rows.Children.Add(BuildRow(row));
        }

        private View BuildRow(QuestionRow row)
        {
            string when = RelativeDay(row.LastAnsweredAt);
            string count = row.AnswerCount == 0 ? "还没回答" : $"{row.AnswerCount} 条回答 · 最近 {when}";

            var title = new Label
            {
                Text = row.Question.Title,
                FontSize = 15, TextColor = Ink, FontAttributes = FontAttributes.Bold,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            var meta = new Label { Text = count, FontSize = 12, TextColor = Muted };

            var stack = new VerticalStackLayout { Spacing = 5 };
            stack.Children.Add(title);
            stack.Children.Add(meta);

            var card = new Border
            {
                Stroke = CardBorder,
                StrokeThickness = 1,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
                BackgroundColor = Colors.White,
                Padding = new Thickness(14, 12),
                Content = stack,
            };
            string id = row.Question.Id;
            card.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await Shell.Current.GoToAsync(
                    $"{RecordCatalog.QuestionDetailRoute}?id={Uri.EscapeDataString(id)}")),
            });
            return card;
        }

        private async Task OnAddAsync()
        {
            string? title = await TextEditorPage.ShowAsync(
                "提一个问题", placeholder: "比如：我到底适合做什么方向？");
            if (string.IsNullOrWhiteSpace(title)) return;
            await _svc.AddQuestionAsync(title!);
            await LoadAsync();
        }

        private static string RelativeDay(long ts)
        {
            if (ts == 0) return "从未";
            int days = (int)Math.Max(0,
                (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ts) / 86400000L);
            if (days == 0) return "今天";
            if (days == 1) return "昨天";
            if (days < 30) return $"{days} 天前";
            if (days < 365) return $"{days / 30} 个月前";
            return $"{days / 365} 年前";
        }
    }
}
