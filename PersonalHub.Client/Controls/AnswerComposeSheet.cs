using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>一次回答录入的结果，由调用方写进 LocalAnswer 并落库。</summary>
    public sealed record AnswerDraft(
        string Text, int Kind, byte[] ImageBytes, int Width, int Height,
        byte[] AudioBytes, long VoiceDurationMs);

    /// <summary>
    /// 回答录入弹层（R41/R48）：从底部升起，大输入框 + 图片/语音两枚图标 + 取消/保存。
    /// 语音接 VoiceService：点一下开始录、再点停止，得到可回放的音频 + 时长；
    /// 转写文字靠输入法语音转文字写进输入框，App 自己不编、不转写。
    /// 图片走 MediaPicker + ArtifactImageCompressor 压缩（与成果图同一套）。
    /// </summary>
    public sealed class AnswerComposeSheet : ContentPage
    {
        private static bool _open;
        private readonly TaskCompletionSource<AnswerDraft?> _tcs = new();

        private readonly VoiceService _voice;

        private int _kind;
        private byte[] _imageBytes = Array.Empty<byte>();
        private int _imageW, _imageH;
        private byte[] _audioBytes = Array.Empty<byte>();
        private long _voiceDurationMs;

        private readonly Editor _editor = null!;
        private readonly Image _thumb = null!;
        private readonly Label _imageHint = null!;
        private readonly Button _imageBtn = null!;
        private readonly Button _voiceBtn = null!;
        private readonly Border _voiceRow = null!;
        private readonly Label _voiceHint = null!;

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Blue = Color.FromArgb("#185FA5");
        private static readonly Color GreenBg = Color.FromArgb("#E8F1EA");
        private static readonly Color GreenInk = Color.FromArgb("#3B6D11");

        public static async Task<AnswerDraft?> ShowAsync(VoiceService voice, string? prefill = null)
        {
            if (_open) return null;
            _open = true;
            var page = new AnswerComposeSheet(voice, prefill);
            try
            {
                await Shell.Current.Navigation.PushModalAsync(page, true);
                return await page._tcs.Task;
            }
            finally { _open = false; }
        }

        private AnswerComposeSheet(VoiceService voice, string? prefill)
        {
            _voice = voice;

            var card = new Border
            {
                BackgroundColor = Colors.White,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(18, 18, 0, 0) },
                Padding = new Thickness(18, 18, 18, 20),
                VerticalOptions = LayoutOptions.End,
                MaximumWidthRequest = 560,
                HorizontalOptions = LayoutOptions.Fill,
            };

            var body = new VerticalStackLayout { Spacing = 14 };

            var hint = new Label
            {
                Text = "写下这次的回答（想到什么写什么，之后还能一直补充）",
                FontSize = 12, TextColor = Muted,
            };
            body.Children.Add(hint);

            var inputBorder = new Border
            {
                BackgroundColor = Color.FromArgb("#FAF9F6"),
                Stroke = Color.FromArgb("#DDD9CD"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
                Padding = new Thickness(10),
            };
            var inputStack = new VerticalStackLayout { Spacing = 8 };

            _thumb = new Image { Aspect = Aspect.AspectFit, WidthRequest = 56, HeightRequest = 56, IsVisible = false };
            var thumbFrame = new Border
            {
                WidthRequest = 56, HeightRequest = 56, StrokeThickness = 0,
                BackgroundColor = Color.FromArgb("#E6E3DA"),
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
                Content = _thumb, IsVisible = false,
            };
            _imageHint = new Label
            {
                Text = "换一张", FontSize = 12, TextColor = Blue,
                VerticalOptions = LayoutOptions.Center, IsVisible = false,
            };
            var thumbTap = new TapGestureRecognizer();
            thumbTap.Tapped += (_, _) => _ = PickImageAsync();
            thumbFrame.GestureRecognizers.Add(thumbTap);
            _imageHint.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => _ = PickImageAsync()) });

            var thumbRow = new HorizontalStackLayout { Spacing = 10, IsVisible = false };
            thumbRow.Children.Add(thumbFrame);
            thumbRow.Children.Add(_imageHint);
            inputStack.Children.Add(thumbRow);

            // 录完的语音：点一下回放，再录会替换。文字框仍可填转写/补充。
            _voiceHint = new Label
            {
                Text = "▶ 语音", FontSize = 12, TextColor = Blue,
                VerticalOptions = LayoutOptions.Center,
            };
            _voiceRow = new Border
            {
                BackgroundColor = GreenBg, StrokeThickness = 0, Padding = new Thickness(10, 6),
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                Content = _voiceHint, HorizontalOptions = LayoutOptions.Start, IsVisible = false,
            };
            _voiceRow.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() => _ = _voice.PlayAsync(_audioBytes)),
            });
            inputStack.Children.Add(_voiceRow);

            _editor = new Editor
            {
                Text = prefill ?? string.Empty,
                Placeholder = "这次你怎么想？",
                FontSize = 15, TextColor = Ink,
                MinimumHeightRequest = 110, HeightRequest = 130,
                BackgroundColor = Colors.Transparent,
            };
            inputStack.Children.Add(_editor);
            inputBorder.Content = inputStack;
            body.Children.Add(inputBorder);

            // 图标行：图片 + 语音（R48：点一下开始录，再点停止）
            var iconRow = new HorizontalStackLayout { Spacing = 10 };
            _imageBtn = new Button
            {
                Text = "🖼 图片", FontSize = 13, HeightRequest = 36, Padding = new Thickness(12, 0),
                BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Ink, CornerRadius = 18,
            };
            _imageBtn.Clicked += (_, _) => _ = PickImageAsync();
            _voiceBtn = new Button
            {
                Text = "🎤 语音", FontSize = 13, HeightRequest = 36, Padding = new Thickness(12, 0),
                BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Ink, CornerRadius = 18,
            };
            _voiceBtn.Clicked += async (_, _) => await OnVoiceClickedAsync();
            iconRow.Children.Add(_imageBtn);
            iconRow.Children.Add(_voiceBtn);
            body.Children.Add(iconRow);

            var actions = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 10,
            };
            var cancel = new Button
            {
                Text = "取消", FontSize = 14, HeightRequest = 42,
                BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Ink, CornerRadius = 10,
            };
            cancel.Clicked += (_, _) => Finish(null);
            var save = new Button
            {
                Text = "保存回答", FontSize = 14, HeightRequest = 42,
                BackgroundColor = Blue, TextColor = Colors.White, CornerRadius = 10,
            };
            save.Clicked += async (_, _) => await SaveAsync();
            Grid.SetColumn(cancel, 0);
            actions.Children.Add(cancel);
            Grid.SetColumn(save, 1);
            actions.Children.Add(save);
            body.Children.Add(actions);

            card.Content = body;
            // 点遮罩空白处收起。
            // 关键：这个 Tap 必须挂在**独立的遮罩 View** 上，绝不能挂在包着 Editor 的根 Grid 上。
            // 否则 Android 上父容器的 GestureDetector 会和 EditText 的原生文本选择 ActionMode
            // 打架：长按/插入时反复弹「全选/自动填充/选择」，输入法剪贴板内容也点不进输入框。
            // 与 TextEditorPage / ArtifactPage / IdeaActionSheet 的独立 dim 写法保持一致。
            var dim = new BoxView { Color = Color.FromArgb("#66000000") };
            dim.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => Finish(null)) });
            Content = new Grid { Children = { dim, card } };

            _thumb.Source = null;
            ThumbFrameRef = thumbFrame;
            ThumbRowRef = thumbRow;
        }

        private readonly Border ThumbFrameRef;
        private readonly HorizontalStackLayout ThumbRowRef;

        private async Task PickImageAsync()
        {
            if (_voice.IsRecording)
            {
                await _voice.StopRecordingAsync();
                ClearVoice();
            }
            try
            {
                var result = await MediaPicker.PickPhotoAsync(new MediaPickerOptions { Title = "选一张图" });
                if (result is null) return;
                byte[] raw;
                using (var stream = await result.OpenReadAsync())
                using (var ms = new MemoryStream())
                {
                    await stream.CopyToAsync(ms);
                    raw = ms.ToArray();
                }
                var edited = await ImageCropPage.ShowAsync(raw);
                if (edited is null) return;   // 取消裁切 = 放弃这次选图
                var (bytes, w, h) = edited.Value;
                _imageBytes = bytes;
                _imageW = w;
                _imageH = h;
                _kind = 1;
                // 一条回答只留一种附件：选图就清掉已录的语音
                ClearVoice();
                _thumb.Source = ImageSource.FromStream(() => new MemoryStream(_imageBytes));
                ThumbFrameRef.IsVisible = true;
                ThumbRowRef.IsVisible = true;
                _imageHint.IsVisible = true;
                _imageBtn.BackgroundColor = GreenBg;
                _imageBtn.TextColor = GreenInk;
            }
            catch (Exception ex)
            {
                await DisplayAlert("没选成", ex.Message, "好");
            }
        }

        private async Task OnVoiceClickedAsync()
        {
            if (!_voice.IsRecording)
            {
                if (!await _voice.StartRecordingAsync())
                {
                    await DisplayAlert("录不了", "麦克风没授权，或者这台设备不能录音。", "好");
                    return;
                }
                _voiceBtn.Text = "⏹ 停止录音";
                _voiceBtn.BackgroundColor = GreenBg;
                _voiceBtn.TextColor = GreenInk;
                return;
            }

            var (audio, durationMs) = await _voice.StopRecordingAsync();
            _voiceBtn.Text = "🎤 语音";
            _voiceBtn.BackgroundColor = Color.FromArgb("#F1EFE8");
            _voiceBtn.TextColor = Ink;
            if (audio.Length == 0)
            {
                await DisplayAlert("没录到", "这次没录到声音，可以再试一次。", "好");
                return;
            }

            // 一条回答只留一种附件：录音就清掉已选的图
            _imageBytes = Array.Empty<byte>();
            _imageW = _imageH = 0;
            ThumbFrameRef.IsVisible = false;
            ThumbRowRef.IsVisible = false;
            _imageHint.IsVisible = false;
            _imageBtn.BackgroundColor = Color.FromArgb("#F1EFE8");
            _imageBtn.TextColor = Ink;

            _audioBytes = audio;
            _voiceDurationMs = durationMs;
            _kind = 2;
            _voiceHint.Text = $"▶ 语音 {FormatDuration(durationMs)} · 点一下回放";
            _voiceRow.IsVisible = true;
            _editor.Placeholder = "可补一句转写（用输入法语音转文字，或直接写）";
        }

        private void ClearVoice()
        {
            _audioBytes = Array.Empty<byte>();
            _voiceDurationMs = 0;
            _voiceRow.IsVisible = false;
            _voiceBtn.Text = "🎤 语音";
            _voiceBtn.BackgroundColor = Color.FromArgb("#F1EFE8");
            _voiceBtn.TextColor = Ink;
        }

        private static string FormatDuration(long ms)
        {
            int sec = (int)Math.Round(ms / 1000d);
            return $"{sec / 60}:{sec % 60:00}";
        }

        private async Task SaveAsync()
        {
            // 还在录就先停，把这段声音当作本次回答的语音，别让用户多点一次。
            if (_voice.IsRecording) await OnVoiceClickedAsync();

            string text = (_editor.Text ?? string.Empty).Trim();
            int kind = _kind == 2 && _audioBytes.Length == 0 ? 0 : _kind;
            if (text.Length == 0 && kind != 1 && kind != 2)
            {
                DisplayAlert("还没写", "写点什么，或者配一张图 / 录一段语音。", "好");
                return;
            }
            if (kind == 1 && _imageBytes.Length == 0)
            {
                DisplayAlert("还没选图", "点「图片」选一张，或者直接写文字。", "好");
                return;
            }
            if (kind == 2 && _audioBytes.Length == 0)
            {
                DisplayAlert("还没录", "点「语音」录一段，或者直接写文字。", "好");
                return;
            }
            Finish(new AnswerDraft(text, kind, _imageBytes, _imageW, _imageH,
                _audioBytes, _voiceDurationMs));
        }

        private async void Finish(AnswerDraft? result)
        {
            try
            {
                // 取消/返回时若还在录，停掉丢掉，别让麦克风留在后台开着。
                if (_voice.IsRecording) _ = _voice.StopRecordingAsync();
                _tcs.TrySetResult(result);
                await Shell.Current.Navigation.PopModalAsync(true);
            }
            catch { }
        }

        protected override bool OnBackButtonPressed()
        {
            Finish(null);
            return true;
        }
    }
}
