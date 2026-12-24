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
    /// 图片能发能存能显示，AI 不读内容；语音能录能放能存档（R45），配文字交给输入法语音转文字。
    /// </summary>
    [QueryProperty(nameof(ReviewId), "reviewId")]
    public partial class ReviewChatPage : ContentPage
    {
        private readonly ReviewService _svc;
        private readonly AiAssistService _ai;
        private readonly VoiceService _voice;

        // 一轮对话（R45 起带语音）：Role 0我/1AI；Text 是给 AI 的话（语音=转写文字）；
        // Image/Voice 是本体字节；HasVoice 标记语音；DurationMs 时长。
        private sealed record Turn(
            int Role, string Text, byte[]? Image,
            bool HasVoice = false, byte[]? Voice = null, long DurationMs = 0);

        private string _reviewId = string.Empty;
        public string ReviewId
        {
            get => _reviewId;
            set => _reviewId = value ?? string.Empty;
        }

        // 本轮对话 + 本轮分拣条目 (section, title, text)
        private readonly List<Turn> _turns = new();
        private readonly List<(int Section, string Title, string Text)> _items = new();
        private int _nextSection = 0;
        private bool _busy;

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Blue = Color.FromArgb("#185FA5");
        private static readonly Color MeBg = Color.FromArgb("#F1EFE8");
        private static readonly Color AiBg = Color.FromArgb("#E6F1FB");

        public ReviewChatPage(ReviewService svc, AiAssistService ai, VoiceService voice)
        {
            InitializeComponent();
            _svc = svc;
            _ai = ai;
            _voice = voice;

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
                ChatList.Children.Clear(); // 重进复盘时先清掉旧气泡，避免叠加（语音加载是异步的）
                foreach (var t in bundle.Turns)
                {
                    byte[]? voice = null;
                    if (t.HasVoice == 1)
                    {
                        var v = await _svc.VoiceAsync(t.Id);
                        voice = v?.Audio;
                    }
                    _turns.Add(new Turn(t.Role, t.Text, null,
                        t.HasVoice == 1, voice, t.VoiceDurationMs));
                    AddBubble(t.Role == 0 ? "我" : "AI", t.Text, t.Role == 0,
                        voice: voice, durationMs: t.VoiceDurationMs);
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

        private void AddBubble(string who, string text, bool isMe, byte[]? image = null,
            byte[]? voice = null, long durationMs = 0)
        {
            var body = new VerticalStackLayout { Spacing = 3, Padding = new Thickness(10, 8) };
            body.Children.Add(new Label { Text = who, FontSize = 10, TextColor = Muted });

            // 语音消息：▶ + 时长一行（点击整条气泡播放），下面跟转写文字
            if (voice is { Length: > 0 })
            {
                string dur = FormatDuration(durationMs);
                body.Children.Add(new Label
                {
                    Text = $"▶  {dur}", FontSize = 15, TextColor = Blue, FontAttributes = FontAttributes.Bold,
                });
            }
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
            if (voice is { Length: > 0 })
            {
                var tap = new TapGestureRecognizer();
                byte[] audio = voice;
                tap.Tapped += (_, _) => _ = _voice.PlayAsync(audio);
                bubble.GestureRecognizers.Add(tap);
            }
            ChatList.Children.Add(bubble);
            _ = ScrollToBottomAsync();
        }

        private static string FormatDuration(long ms)
        {
            int sec = (int)Math.Round(ms / 1000d);
            return $"{sec / 60}:{sec % 60:00}";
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

            _turns.Add(new Turn(1, text, null));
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
            _turns.Add(new Turn(0, line, null));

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

        private (byte[] Audio, long DurationMs)? _pendingVoice;

        private async void OnVoiceClicked(object? sender, EventArgs e)
        {
            if (_busy) return;
            if (_voice.IsRecording)
            {
                // ---- 停止录音 ----
                VoiceBtn.IsEnabled = false;
                StatusLabel.Text = "处理中…";
                StatusLabel.IsVisible = true;
                var (audio, durationMs) = await _voice.StopRecordingAsync();
                VoiceBtn.IsEnabled = true;
                VoiceBtn.Text = "🎤";
                VoiceBtn.BackgroundColor = Color.FromArgb("#F1EFE8");

                if (audio.Length == 0)
                {
                    StatusLabel.Text = "没录到声音，再试一次";
                    return;
                }

                _pendingVoice = (audio, durationMs);
                // 语音气泡先显示（点它可重听）。文字这一环交给输入法语音转文字——
                // 用键盘上的小麦克风说一句，落在输入框里，再点发送（AI 读的是这段文字）。
                AddBubble("我", "（语音 · 点上方▶重听）", isMe: true, voice: audio, durationMs: durationMs);
                StatusLabel.Text = "点输入框的小麦克风说一句当文字，再点发送";
                Input.Focus();
            }
            else
            {
                // ---- 开始录音 ----
                bool ok = await _voice.StartRecordingAsync();
                if (!ok)
                {
                    await DisplayAlert("录不了", "没拿到麦克风权限，或这台设备不支持录音。", "好");
                    return;
                }
                VoiceBtn.Text = "⏹";
                VoiceBtn.BackgroundColor = Color.FromArgb("#F4D9D9");
                StatusLabel.Text = "录音中…说完再点一次 ⏹";
                StatusLabel.IsVisible = true;
            }
        }

        private byte[]? _pendingImage;
        private async void OnImageClicked(object? sender, EventArgs e)
        {
            try
            {
                var result = await MediaPicker.PickPhotoAsync(new MediaPickerOptions { Title = "发一张图给复盘" });
                if (result is null) return;
                byte[] raw;
                using (var stream = await result.OpenReadAsync())
                using (var ms = new MemoryStream())
                {
                    await stream.CopyToAsync(ms);
                    raw = ms.ToArray();
                }
                var edited = await Controls.ImageCropPage.ShowAsync(raw);
                if (edited is null) return;   // 取消裁切 = 放弃这次选图
                _pendingImage = edited.Value.Bytes;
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
            var voice = _pendingVoice;
            if (text.Length == 0 && image is null && voice is null) return;
            // 语音消息必须配一句文字（转写或手补）——AI 只认文字，不编内容
            if (voice is not null && text.Length == 0)
            {
                StatusLabel.Text = "这段语音还没配文字，先补一句再发送";
                StatusLabel.IsVisible = true;
                return;
            }

            _busy = true;
            SendBtn.IsEnabled = false;
            Input.Text = string.Empty;
            StatusLabel.IsVisible = false;
            ImageBtn.BackgroundColor = Color.FromArgb("#F1EFE8");
            _pendingImage = null;
            _pendingVoice = null;

            // 语音气泡录音完成时已 AddBubble，这里只补进 _turns（不再重复画气泡）
            if (voice is null)
            {
                string showText = text.Length == 0 ? "（发了一张图）" : text;
                AddBubble("我", showText, isMe: true, image);
            }
            _turns.Add(new Turn(0, text.Length == 0 ? "（图片）" : text, image,
                voice is not null, voice?.Audio, voice?.DurationMs ?? 0));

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

            // 对话轮次落库（含图片/语音）：先清旧的，重开会话再「完成」不会重复
            await _svc.ClearTurnsAsync(review.Id);
            foreach (var t in _turns)
            {
                var turn = await _svc.AddTurnAsync(review.Id, t.Role, t.Text);
                if (t.Image is { Length: > 0 })
                    await _svc.AttachImageAsync(turn.Id, t.Image);
                if (t.HasVoice && t.Voice is { Length: > 0 })
                    await _svc.AttachVoiceAsync(turn.Id, t.Voice, t.DurationMs);
            }

            await _svc.FinishAsync(review.Id, title);

            if (Shell.Current.Navigation.NavigationStack.Count > 1)
                await Shell.Current.GoToAsync("..");
        }
    }
}
