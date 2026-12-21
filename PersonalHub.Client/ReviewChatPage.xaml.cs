using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;   // FlexWrap / FlexJustify（MAUI 的枚举不放在 Controls 里）
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 和 AI 复盘对话（R46）：创建复盘小项的前置步骤。
    /// AI 先说它听到的，再给 2~3 个候选解读让你点选/反驳 —— 你不用在几轮里自己把话讲清；
    /// 点选只是"回答方式"，送出去的是你认下的那句话，四段仍只搬你自己的原话。
    /// 聊完（AI 返回 next_section=-1）点"完成"，生成复盘小项回列表，四段和对话都存档。
    /// 语音按钮留接口（点了提示未实现）；图片能发能存能显示，AI 不读内容。
    /// </summary>
    [QueryProperty(nameof(ReviewId), "reviewId")]
    public partial class ReviewChatPage : ContentPage
    {
        private readonly ReviewService _svc;
        private readonly AiAssistService _ai;

        private string _reviewId = string.Empty;
        public string ReviewId
        {
            get => _reviewId;
            set => _reviewId = value ?? string.Empty;
        }

        // 本轮对话 (role 0我/1AI, text, image)；本轮分拣条目 (section, title, text)
        private readonly List<(int Role, string Text, byte[]? Image)> _turns = new();
        private readonly List<(int Section, string Title, string Text)> _items = new();
        private int _nextSection = 0;
        private bool _busy;

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Blue = Color.FromArgb("#185FA5");
        private static readonly Color MeBg = Color.FromArgb("#F1EFE8");
        private static readonly Color AiBg = Color.FromArgb("#E6F1FB");

        public ReviewChatPage(ReviewService svc, AiAssistService ai)
        {
            InitializeComponent();
            _svc = svc;
            _ai = ai;

            ToolbarItems.Add(new ToolbarItem
            {
                Text = "完成", Order = ToolbarItemOrder.Primary, Priority = 1,
                Command = new Command(async () => await OnFinishAsync()),
            });

            // 首次进入（reviewId 为空）：先来一问
            _ = AskFirstAsync();
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (!string.IsNullOrEmpty(_reviewId))
            {
                var bundle = await _svc.BundleAsync(_reviewId);
                if (bundle is null) return;
                TitleEntry.Text = bundle.Review.Title;
                _turns.Clear();
                _items.Clear();
                foreach (var t in bundle.Turns)
                {
                    _turns.Add((t.Role, t.Text, (byte[]?)null));
                    AddBubble(t.Role == 0 ? "我" : "AI", t.Text, t.Role == 0);
                }
                foreach (var kv in bundle.Sections)
                    foreach (var i in kv.Value)
                        _items.Add((i.Section, i.Title, i.Text));
            }
        }

        private async Task AskFirstAsync()
        {
            await Task.Delay(80);
            if (_turns.Count > 0) return;
            AppendAi("想到啥说啥，不用整理完整。先说说这件事到底怎么回事？");
        }

        private void AddBubble(string who, string text, bool isMe, byte[]? image = null)
        {
            var body = new VerticalStackLayout { Spacing = 3, Padding = new Thickness(10, 8) };
            body.Children.Add(new Label { Text = who, FontSize = 10, TextColor = Muted });
            if (!string.IsNullOrWhiteSpace(text))
                body.Children.Add(new Label
                {
                    Text = text, FontSize = 14, TextColor = Ink, LineBreakMode = LineBreakMode.WordWrap,
                });
            if (image is { Length: > 0 })
                body.Children.Add(new Image
                {
                    Source = ImageSource.FromStream(() => new MemoryStream(image)),
                    HeightRequest = 160, Aspect = Aspect.AspectFit,
                });

            var bubble = new Border
            {
                BackgroundColor = isMe ? MeBg : AiBg, StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
                Padding = new Thickness(4), Content = body,
                HorizontalOptions = isMe ? LayoutOptions.End : LayoutOptions.Start,
                MaximumWidthRequest = 320,
            };
            ChatList.Children.Add(bubble);
            _ = ScrollToBottomAsync();
        }

        private async Task ScrollToBottomAsync()
        {
            await Task.Delay(30);
            await ChatScroll.ScrollToAsync(0, ChatScroll.Content.Height, false);
        }

        private void AppendAi(string text, IReadOnlyList<string>? options = null)
        {
            AddBubble("AI", text, isMe: false);

            // R46：候选解读做成可点的胶囊。点一下 = 把这句话当成"我认的说法"发出去，
            // 不是把 AI 的分析直接存进四段 —— 服务端仍只从用户这一句里摘。
            if (options is { Count: > 0 })
            {
                var chips = new FlexLayout
                {
                    Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Start,
                    Margin = new Thickness(0, 2, 0, 2),
                };
                foreach (var option in options.Take(3))
                {
                    var captured = option;
                    var chip = new Button
                    {
                        Text = captured, FontSize = 12,
                        Padding = new Thickness(10, 4),
                        Margin = new Thickness(0, 3, 6, 0),
                        BackgroundColor = Color.FromArgb("#F2F6FB"),
                        TextColor = Blue,
                    };
                    chip.Clicked += (_, _) => SendChoice(captured);
                    chips.Children.Add(chip);
                }
                ChatList.Children.Add(chips);
            }

            _turns.Add((1, text, null));
        }

        private async void SendChoice(string choice)
        {
            if (_busy) return;
            _busy = true;
            SendBtn.IsEnabled = false;

            // 关键：候选是 AI 说的，但点选后轮到"我"认领它 —— 作为用户这句话进历史，
            // 四段分拣才会把它当用户原话，而且他能继续补一句"但不是因为…"。
            string line = "我觉得是：" + choice;
            AddBubble("我", line, isMe: true);
            _turns.Add((0, line, null));

            try
            {
                await TalkToAiAsync("（我点选了一个候选解读，把它当作我的回答。别把候选本身当成事实——只摘我真正说过的话。）");
            }
            finally
            {
                _busy = false;
                SendBtn.IsEnabled = true;
            }
        }

        private async void OnInputCompleted(object? sender, EventArgs e) => await SendAsync();

        private async void OnSendClicked(object? sender, EventArgs e) => await SendAsync();

        private async void OnVoiceClicked(object? sender, EventArgs e)
        {
            await DisplayAlert("还没实现", "语音输入先留个接口，用输入法的小麦克风就行。", "好");
        }

        private byte[]? _pendingImage;
        private async void OnImageClicked(object? sender, EventArgs e)
        {
            try
            {
                var result = await MediaPicker.PickPhotoAsync(new MediaPickerOptions { Title = "发一张图给复盘" });
                if (result is null) return;
                using var stream = await result.OpenReadAsync();
                var (bytes, _, _) = await ArtifactImageCompressor.CompressAsync(stream);
                _pendingImage = bytes;
                StatusLabel.Text = "图片已选，点「发送」一起发出（AI 暂不看图内容）";
                StatusLabel.IsVisible = true;
                ImageBtn.BackgroundColor = Color.FromArgb("#E8F1EA");
            }
            catch (Exception ex)
            {
                await DisplayAlert("没选成", ex.Message, "好");
            }
        }

        private async Task SendAsync()
        {
            if (_busy) return;
            string text = (Input.Text ?? string.Empty).Trim();
            var image = _pendingImage;
            if (text.Length == 0 && image is null) return;

            _busy = true;
            SendBtn.IsEnabled = false;
            Input.Text = string.Empty;
            StatusLabel.IsVisible = false;
            ImageBtn.BackgroundColor = Color.FromArgb("#F1EFE8");
            _pendingImage = null;

            string showText = text.Length == 0 ? "（发了一张图）" : text;
            AddBubble("我", showText, isMe: true, image);
            _turns.Add((0, text.Length == 0 ? "（图片）" : text, image));

            try
            {
                await TalkToAiAsync(text);
            }
            finally
            {
                _busy = false;
                SendBtn.IsEnabled = true;
            }
        }

        /// <summary>共同的 AI 往返：打字发送与点选候选都走这里。</summary>
        private async Task TalkToAiAsync(string query)
        {
            var history = _turns.Select(t => (t.Role, t.Text)).ToList();

            // 设计稿批注 L29：让 AI 参考我的记录（想法 / 上次复盘结论）。
            // 纯本地读、随请求带过去、服务端不留——开关关掉就一条不带。
            IEnumerable<string> ctx = Array.Empty<string>();
            if (ContextSwitch.IsToggled)
            {
                try { ctx = await _svc.BuildContextAsync(_reviewId, query); }
                catch { /* 上下文拿不到不该挡住聊天 */ }
            }

            var result = await _ai.ChatReviewAsync(history, _items, ctx);
            if (result.Ok)
            {
                foreach (var it in result.Items)
                {
                    _items.Add((it.Section, it.Title, it.Text));
                    if (it.Text.Length > 0 && it.Section >= 0 && it.Section <= 3)
                        StatusLabel.Text = $"已归入「{ReviewService.SectionNames[it.Section]}」";
                }
                _nextSection = result.NextSection;
                if (_nextSection >= 0 && !string.IsNullOrWhiteSpace(result.NextQuestion))
                    AppendAi(result.NextQuestion, result.Options);
                else
                    AppendAi("四段都聊到了。点右上角「完成」保存这次复盘。");
                StatusLabel.IsVisible = !string.IsNullOrEmpty(StatusLabel.Text);
            }
            else
            {
                AppendAi("连接错误，原话先留着，你可以继续说。");
                StatusLabel.Text = result.Message;
                StatusLabel.IsVisible = true;
            }
        }

        private async Task OnFinishAsync()
        {
            if (_busy) return;
            string title = (TitleEntry.Text ?? string.Empty).Trim();
            if (title.Length == 0 && _turns.Count > 0)
            {
                string first = _turns.FirstOrDefault(t => t.Role == 0).Text ?? string.Empty;
                title = first.Length > 20 ? first.Substring(0, 20) + "…" : first;
            }
            if (title.Length == 0) title = $"复盘 {Period.ToLocalTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()):MM-dd HH:mm}";

            LocalReview review;
            if (string.IsNullOrEmpty(_reviewId))
                review = await _svc.CreateAsync(title);
            else
            {
                var bundle = await _svc.BundleAsync(_reviewId);
                review = bundle!.Review;
                await _svc.RenameAsync(review.Id, title);
            }

            // 四段条目：清掉旧的再写（本次对话的分拣结果为准）
            await _svc.ClearItemsAsync(review.Id);
            foreach (int s in new[] { 0, 1, 2, 3 })
            {
                var group = _items.Where(i => i.Section == s)
                    .Select(i => (i.Title, i.Text)).ToList();
                await _svc.AddItemsAsync(review.Id, s, group);
            }

            // 对话轮次落库（含图片）：先清旧的，重开会话再「完成」不会重复
            await _svc.ClearTurnsAsync(review.Id);
            foreach (var (role, text, image) in _turns)
            {
                var turn = await _svc.AddTurnAsync(review.Id, role, text);
                if (image is { Length: > 0 })
                    await _svc.AttachImageAsync(turn.Id, image);
            }

            await _svc.FinishAsync(review.Id, title);

            if (Shell.Current.Navigation.NavigationStack.Count > 1)
                await Shell.Current.GoToAsync("..");
        }
    }
}
