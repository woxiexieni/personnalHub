using PersonalHub.Client.Controls;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 问题详情（R41）：一个问题下的回答流。
    /// - 默认倒序（最新在上，可点"顺序"切正序）—— 用户拍板：倒序或给切换按钮，做了切换。
    /// - 每条回答只显示"有图"标志，点标志才展开全图（不直接铺缩略图，省地方）。
    /// - 不常驻录入框；右上角 ＋ 点了才从底部弹 AnswerComposeSheet。
    /// </summary>
    [QueryProperty(nameof(QuestionId), "id")]
    public partial class QuestionDetailPage : ContentPage
    {
        private readonly QuestionService _service;
        private readonly VoiceService _voice;

        private string _questionId = string.Empty;
        public string QuestionId
        {
            get => _questionId;
            set
            {
                _questionId = value ?? string.Empty;
                _ = LoadAsync();
            }
        }

        private bool _ascending; // false = 默认倒序（最新在上）
        private LocalQuestion? _question;
        private List<LocalAnswer> _answers = new();

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Blue = Color.FromArgb("#185FA5");
        private static readonly Color CardBorder = Color.FromArgb("#E3E0D8");

        public QuestionDetailPage(QuestionService service, VoiceService voice)
        {
            InitializeComponent();
            _service = service;
            _voice = voice;

            ToolbarItems.Add(new ToolbarItem
            {
                Text = "＋",
                Order = ToolbarItemOrder.Primary,
                Priority = 1,
                Command = new Command(async () => await OnAddAnswerAsync()),
            });
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (!string.IsNullOrEmpty(_questionId)) await LoadAsync();
        }

        private async Task LoadAsync()
        {
            if (string.IsNullOrEmpty(_questionId)) return;
            var rows = await _service.ListAsync();
            _question = rows.FirstOrDefault(r => r.Question.Id == _questionId)?.Question;
            if (_question is not null)
            {
                TitleLabel.Text = _question.Title;
                // 列表里的 rename 不在本页做（右上角只放 ＋），标题只读。
            }
            _answers = await _service.AnswersAsync(_questionId);
            Render();
        }

        private void Render()
        {
            Answers.Children.Clear();
            var list = _ascending ? _answers.OrderBy(a => a.CreatedAt) : _answers.OrderByDescending(a => a.CreatedAt);
            var ordered = list.ToList();
            CountLabel.Text = $"共 {ordered.Count} 条回答 · {(_ascending ? "正序（早→晚）" : "倒序（新→旧）")}";
            EmptyLabel.IsVisible = ordered.Count == 0;

            foreach (var a in ordered)
                Answers.Children.Add(BuildAnswer(a));
        }

        private View BuildAnswer(LocalAnswer a)
        {
            var stack = new VerticalStackLayout { Spacing = 6 };

            var date = new Label
            {
                Text = Period.ToLocalTime(a.CreatedAt).ToString("MM-dd HH:mm"),
                FontSize = 11, TextColor = Blue, FontAttributes = FontAttributes.Bold,
            };
            stack.Children.Add(date);

            if (!string.IsNullOrWhiteSpace(a.Text))
                stack.Children.Add(new Label
                {
                    Text = a.Text, FontSize = 14, TextColor = Ink, LineBreakMode = LineBreakMode.WordWrap,
                });

            if (a.ArtifactKind == 1)
            {
                string note = string.IsNullOrWhiteSpace(a.ArtifactText) ? "点开看图片" : a.ArtifactText;
                var badge = new Label
                {
                    Text = $"🖼 有图片 · {note}",
                    FontSize = 12, TextColor = Blue, Padding = new Thickness(0, 2),
                };
                string id = a.Id;
                badge.GestureRecognizers.Add(new TapGestureRecognizer
                {
                    Command = new Command(async () => await OpenImageAsync(id)),
                });
                stack.Children.Add(badge);
            }
            else if (a.ArtifactKind == 2)
            {
                string note = string.IsNullOrWhiteSpace(a.ArtifactText) ? "" : " · " + a.ArtifactText;
                var badge = new Label
                {
                    Text = $"▶ 语音 {FormatDuration(a.VoiceDurationMs)}{note}",
                    FontSize = 12, TextColor = Blue, Padding = new Thickness(0, 2),
                };
                string id = a.Id;
                badge.GestureRecognizers.Add(new TapGestureRecognizer
                {
                    Command = new Command(async () => await PlayVoiceAsync(id)),
                });
                stack.Children.Add(badge);
            }

            var card = new Border
            {
                Stroke = CardBorder, StrokeThickness = 1,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
                BackgroundColor = Colors.White, Padding = new Thickness(14, 12), Content = stack,
            };

            // 长按删回答（自己的记录，就地清理，无需二次弹层）
            card.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await OnAnswerTappedAsync(a)),
            });
            return card;
        }

        private async Task OnAnswerTappedAsync(LocalAnswer a)
        {
            string choice = await DisplayActionSheet("这条回答", "取消", null, "删除这条回答");
            if (choice != "删除这条回答") return;
            await _service.DeleteAnswerAsync(a.Id);
            await LoadAsync();
        }

        private async Task OpenImageAsync(string answerId)
        {
            var img = await _service.ImageAsync(answerId);
            if (img is null || img.Jpeg.Length == 0)
            {
                await DisplayAlert("图片没在本地", "这台设备还没有这张图，联网恢复一次就能看到。", "好");
                return;
            }
            string note = _answers.FirstOrDefault(x => x.Id == answerId)?.ArtifactText ?? string.Empty;
            await ArtifactViewPage.ShowAsync(img.Jpeg, note);
        }

        private async Task PlayVoiceAsync(string answerId)
        {
            var v = await _service.VoiceAsync(answerId);
            if (v is null || v.Audio.Length == 0)
            {
                await DisplayAlert("语音没在本地", "这台设备还没有这段声音，联网恢复一次就能听到。", "好");
                return;
            }
            await _voice.PlayAsync(v.Audio);
        }

        private static string FormatDuration(long ms)
        {
            int sec = (int)Math.Round(ms / 1000d);
            return $"{sec / 60}:{sec % 60:00}";
        }

        private void OnToggleSort(object? sender, EventArgs e)
        {
            _ascending = !_ascending;
            SortButton.Text = _ascending ? "倒序 ↑" : "顺序 ↓";
            Render();
        }

        private async Task OnAddAnswerAsync()
        {
            if (string.IsNullOrEmpty(_questionId)) return;
            var draft = await AnswerComposeSheet.ShowAsync(_voice);
            if (draft is null) return;
            await _service.AddAnswerAsync(
                _questionId, draft.Text, draft.Kind,
                draft.Kind == 2 ? draft.Text : string.Empty,
                draft.ImageBytes, draft.Width, draft.Height,
                draft.AudioBytes, draft.VoiceDurationMs);
            await LoadAsync();
        }
    }
}
