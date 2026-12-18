using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>一次回答录入的结果，由调用方写进 LocalAnswer 并落库。</summary>
    public sealed record AnswerDraft(string Text, int Kind, byte[] ImageBytes, int Width, int Height);

    /// <summary>
    /// 回答录入弹层（R41）：从底部升起，大输入框 + 图片/语音两枚图标 + 取消/保存。
    /// 照 ArtifactPage 的交互，但绑的是回答不是成果 —— 语音点了只提示未实现（留接口）。
    /// 图片走 MediaPicker + ArtifactImageCompressor 压缩（与成果图同一套）。
    /// </summary>
    public sealed class AnswerComposeSheet : ContentPage
    {
        private static bool _open;
        private readonly TaskCompletionSource<AnswerDraft?> _tcs = new();

        private int _kind;
        private byte[] _imageBytes = Array.Empty<byte>();
        private int _imageW, _imageH;

        private readonly Editor _editor = null!;
        private readonly Image _thumb = null!;
        private readonly Label _imageHint = null!;
        private readonly Button _imageBtn = null!;

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Blue = Color.FromArgb("#185FA5");
        private static readonly Color GreenBg = Color.FromArgb("#E8F1EA");
        private static readonly Color GreenInk = Color.FromArgb("#3B6D11");

        public static async Task<AnswerDraft?> ShowAsync(string? prefill = null)
        {
            if (_open) return null;
            _open = true;
            var page = new AnswerComposeSheet(prefill);
            try
            {
                await Shell.Current.Navigation.PushModalAsync(page, true);
                return await page._tcs.Task;
            }
            finally { _open = false; }
        }

        private AnswerComposeSheet(string? prefill)
        {
            BackgroundColor = Color.FromArgb("#66000000");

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

            // 图标行：图片 + 语音（未实现）
            var iconRow = new HorizontalStackLayout { Spacing = 10 };
            _imageBtn = new Button
            {
                Text = "🖼 图片", FontSize = 13, HeightRequest = 36, Padding = new Thickness(12, 0),
                BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Ink, CornerRadius = 18,
            };
            _imageBtn.Clicked += (_, _) => _ = PickImageAsync();
            var voiceBtn = new Button
            {
                Text = "🎤 语音", FontSize = 13, HeightRequest = 36, Padding = new Thickness(12, 0),
                BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Muted, CornerRadius = 18,
            };
            voiceBtn.Clicked += async (_, _) =>
                await DisplayAlert("还没实现", "语音录入还没做，先留着这个入口。", "好");
            iconRow.Children.Add(_imageBtn);
            iconRow.Children.Add(voiceBtn);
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
            save.Clicked += (_, _) => Save();
            Grid.SetColumn(cancel, 0);
            actions.Children.Add(cancel);
            Grid.SetColumn(save, 1);
            actions.Children.Add(save);
            body.Children.Add(actions);

            card.Content = body;
            // 点遮罩空白处收起；卡片吞掉点击（Border 收不到，用内容层手势挡住冒泡）
            Content = new Grid { Children = { card } };
            Content.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => Finish(null)) });

            _thumb.Source = null;
            ThumbFrameRef = thumbFrame;
            ThumbRowRef = thumbRow;
        }

        private readonly Border ThumbFrameRef;
        private readonly HorizontalStackLayout ThumbRowRef;

        private async Task PickImageAsync()
        {
            try
            {
                var result = await MediaPicker.PickPhotoAsync(new MediaPickerOptions { Title = "选一张图" });
                if (result is null) return;
                using var stream = await result.OpenReadAsync();
                var (bytes, w, h) = await ArtifactImageCompressor.CompressAsync(stream);
                _imageBytes = bytes;
                _imageW = w;
                _imageH = h;
                _kind = 1;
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

        private void Save()
        {
            string text = (_editor.Text ?? string.Empty).Trim();
            if (text.Length == 0 && _kind != 1)
            {
                DisplayAlert("还没写", "写点什么，或者配一张图。", "好");
                return;
            }
            if (_kind == 1 && _imageBytes.Length == 0)
            {
                DisplayAlert("还没选图", "点「图片」选一张，或者直接写文字。", "好");
                return;
            }
            Finish(new AnswerDraft(text, _kind, _imageBytes, _imageW, _imageH));
        }

        private async void Finish(AnswerDraft? result)
        {
            try
            {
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
