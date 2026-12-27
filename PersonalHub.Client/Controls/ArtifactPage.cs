using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>成果录入结果。由调用方负责写回 LocalIdea 并触发同步。</summary>
    public sealed class ArtifactDraft
    {
        public int Kind { get; init; }
        public string Text { get; init; } = string.Empty;
        public byte[] ImageBytes { get; init; } = Array.Empty<byte>();
        public int Width { get; init; }
        public int Height { get; init; }
        public bool Cleared { get; init; }
    }

    /// <summary>
    /// 成果录入弹层（R40 按用户线框稿重做）：大输入框（右上角 × 清空）+ 语音/图片两枚图标 + 取消/保存。
    /// 不设标题、没有类型 tab、没有「移除成果」。
    ///
    /// 默认就是文字（obsidian 链接或一句话）；点图片图标 → 相册选图（压缩）→ 输入框变成这张图的说明；
    /// 点语音图标只提示还没做（不做假按钮）。选完图写完说明直接保存退出，不回切文字态。
    /// </summary>
    public sealed class ArtifactPage : ContentPage
    {
        private static bool _open;
        private readonly LocalIdea _idea;
        private readonly ArtifactImageStore _images;
        private readonly TaskCompletionSource<ArtifactDraft?> _tcs = new();

        private int _kind;
        private string _text = string.Empty;
        private byte[] _imageBytes = Array.Empty<byte>();
        private int _imageW, _imageH;

        private Editor _editor = null!;
        private Label _imageHint = null!;
        private Image _thumb = null!;
        private VerticalStackLayout _imageBar = null!;
        private Button _voiceBtn = null!;
        private Button _imageBtn = null!;

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Blue = Color.FromArgb("#185FA5");
        private static readonly Color SoftBg = Color.FromArgb("#F7F6F2");
        private static readonly Color GreenBg = Color.FromArgb("#E8F1EA");
        private static readonly Color GreenInk = Color.FromArgb("#3B6D11");

        public static async Task<ArtifactDraft?> ShowAsync(LocalIdea idea, ArtifactImageStore images)
        {
            if (_open) return null;
            _open = true;
            var page = new ArtifactPage(idea, images);
            try
            {
                await Shell.Current.Navigation.PushModalAsync(page, true);
                return await page._tcs.Task;
            }
            finally
            {
                _open = false;
            }
        }

        private ArtifactPage(LocalIdea idea, ArtifactImageStore images)
        {
            _idea = idea;
            _images = images;
            _kind = idea.ArtifactKind;
            _text = ArtifactHelper.DisplayText(idea);

            BackgroundColor = Colors.Transparent;

            var card = new Border
            {
                BackgroundColor = Colors.White,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(18, 18, 0, 0) },
                Padding = new Thickness(18, 18, 18, 20),
                VerticalOptions = LayoutOptions.End,
                MaximumWidthRequest = 560,
                HorizontalOptions = LayoutOptions.Center,
            };

            var body = new VerticalStackLayout { Spacing = 14 };

            // ---------- 输入框区域：图片预览条（有图才显示）+ 文本框 + 右上角 × ----------
            var inputBorder = new Border
            {
                BackgroundColor = Color.FromArgb("#FAF9F6"),
                Stroke = Color.FromArgb("#DDD9CD"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
                Padding = new Thickness(0),
            };
            var inputStack = new VerticalStackLayout { Spacing = 0 };

            _thumb = new Image { Aspect = Aspect.AspectFit, WidthRequest = 60, HeightRequest = 60 };
            var thumbFrame = new Border
            {
                WidthRequest = 60,
                HeightRequest = 60,
                StrokeThickness = 0,
                BackgroundColor = Color.FromArgb("#E6E3DA"),
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
                Content = _thumb,
            };

            _imageHint = new Label { FontSize = 13, TextColor = Ink, VerticalOptions = LayoutOptions.Center };
            var changeLabel = new Label
            {
                Text = "换一张",
                FontSize = 12,
                TextColor = Blue,
                VerticalOptions = LayoutOptions.Center,
            };
            changeLabel.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await PickImageAsync()),
            });

            var imageText = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
            imageText.Children.Add(_imageHint);
            imageText.Children.Add(changeLabel);

            var imageRow = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 10,
                Padding = new Thickness(12, 12, 12, 2),
            };
            imageRow.Add(thumbFrame, 0, 0);
            imageRow.Add(imageText, 1, 0);

            _imageBar = new VerticalStackLayout { Spacing = 0, IsVisible = false };
            _imageBar.Children.Add(imageRow);
            _imageBar.Children.Add(new BoxView
            {
                HeightRequest = 1,
                BackgroundColor = Color.FromArgb("#ECEAE2"),
                Margin = new Thickness(12, 8, 12, 0),
            });
            inputStack.Children.Add(_imageBar);

            _editor = new Editor
            {
                Text = _text,
                FontSize = 14,
                TextColor = Ink,
                Placeholder = "贴 obsidian 链接，或写一句内容",
                PlaceholderColor = Muted,
                MinimumHeightRequest = 96,
                HeightRequest = 150,
                BackgroundColor = Colors.Transparent,
            };
            var editorRow = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                },
            };
            editorRow.Add(_editor, 0, 0);

            // × 只清空文本框内容（不是删成果）；线框稿里它在输入框右上角、蓝色
            var clear = new Button
            {
                Text = "✕",
                FontSize = 18,
                WidthRequest = 34,
                HeightRequest = 34,
                Padding = 0,
                CornerRadius = 17,
                BackgroundColor = Colors.Transparent,
                TextColor = Blue,
                VerticalOptions = LayoutOptions.Start,
                HorizontalOptions = LayoutOptions.End,
                Margin = new Thickness(0, 6, 6, 0),
            };
            clear.Clicked += (_, _) => _editor.Text = string.Empty;
            editorRow.Add(clear, 1, 0);

            inputStack.Children.Add(editorRow);
            inputBorder.Content = inputStack;
            body.Children.Add(inputBorder);

            // ---------- 语音 / 图片 两枚图标（互斥：选图片即进入图片态，语音占位） ----------
            var iconRow = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 10,
            };
            _voiceBtn = IconButton("🎤", "语音");
            _voiceBtn.Clicked += async (_, _) => await DisplayAlert("语音成果", "录音先留着没做，现在只能用文字或图片。", "好");
            _imageBtn = IconButton("🖼", "图片");
            _imageBtn.Clicked += async (_, _) => await PickImageAsync();
            iconRow.Add(_voiceBtn, 0, 0);
            iconRow.Add(_imageBtn, 1, 0);
            body.Children.Add(iconRow);

            // ---------- 取消 / 保存 ----------
            var footer = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 12,
            };
            var cancel = Pill("取消", Color.FromArgb("#F1EFE8"), Ink);
            cancel.Clicked += (_, _) => Finish(null);
            var save = Pill("保存", Blue, Colors.White);
            save.Clicked += (_, _) => Save();
            footer.Add(cancel, 0, 0);
            footer.Add(save, 1, 0);
            body.Children.Add(footer);

            card.Content = new ScrollView { Content = body };

            var dim = new Grid { BackgroundColor = Color.FromArgb("#66000000") };
            dim.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() => Finish(null)),
            });

            var root = new Grid
            {
                RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) },
            };
            root.Add(dim, 0, 0);
            root.Add(card, 0, 1);
            Content = root;

            _ = LoadExistingAsync();
            PaintModes();
        }

        private Button IconButton(string emoji, string label) => new()
        {
            Text = $"{emoji}  {label}",
            FontSize = 15,
            HeightRequest = 46,
            CornerRadius = 12,
            BackgroundColor = SoftBg,
            TextColor = Ink,
            Padding = new Thickness(0),
        };

        private Button Pill(string text, Color bg, Color fg) => new()
        {
            Text = text,
            FontSize = 14,
            HeightRequest = 44,
            CornerRadius = 22,
            BackgroundColor = bg,
            TextColor = fg,
        };

        private void PaintModes()
        {
            bool hasImg = _imageBytes.Length > 0;
            _imageBar.IsVisible = hasImg;
            _editor.HeightRequest = hasImg ? 96 : 150;
            _editor.Placeholder = _kind == ArtifactHelper.Image
                ? "写一句这张图的说明"
                : "贴 obsidian 链接，或写一句内容";

            bool imgMode = _kind == ArtifactHelper.Image;
            _imageBtn.BackgroundColor = imgMode ? GreenBg : SoftBg;
            _imageBtn.TextColor = imgMode ? GreenInk : Ink;

            if (hasImg)
            {
                _thumb.Source = ImageSource.FromStream(() => new MemoryStream(_imageBytes));
                _imageHint.Text = $"已选图片 · {Math.Max(1, _imageBytes.Length / 1024)} KB";
            }
        }

        private async Task LoadExistingAsync()
        {
            if (_idea.ArtifactKind != ArtifactHelper.Image) return;
            var existing = await _images.GetAsync(_idea.Id);
            if (existing is null || existing.Jpeg.Length == 0)
            {
                // 标着图片却没有图（旧数据/同步缺图）：按文字态打开，避免保存时卡死在"还没选图"
                _kind = ArtifactHelper.Text;
                PaintModes();
                return;
            }
            _imageBytes = existing.Jpeg;
            _imageW = existing.Width;
            _imageH = existing.Height;
            PaintModes();
        }

        private async Task PickImageAsync()
        {
            try
            {
                var file = await Microsoft.Maui.Media.MediaPicker.Default.PickPhotoAsync();
                if (file is null) return;   // 放弃选图，不是错误

                byte[] raw;
                using (var stream = await file.OpenReadAsync())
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
                _kind = ArtifactHelper.Image;
                PaintModes();
            }
            catch (Exception ex)
            {
                await DisplayAlert("没选成图片", ex.Message, "好");
            }
        }

        private async void Save()
        {
            try
            {
                if (_kind == ArtifactHelper.Image && _imageBytes.Length == 0)
                {
                    await DisplayAlert("还没选图", "点下面的「图片」从相册选一张，或者直接写文字。", "好");
                    return;
                }

                Finish(new ArtifactDraft
                {
                    Kind = _kind,
                    Text = (_editor.Text ?? string.Empty).Trim(),
                    ImageBytes = _imageBytes,
                    Width = _imageW,
                    Height = _imageH,
                });
            }
            catch
            {
                // 弹层已关或页面已退：忽略
            }
        }

        private void Finish(ArtifactDraft? result)
        {
            if (_tcs.Task.IsCompleted) return;
            _tcs.TrySetResult(result);
            _ = CloseAsync();
        }

        private async Task CloseAsync()
        {
            try { await Shell.Current.Navigation.PopModalAsync(true); }
            catch { }
        }

        protected override bool OnBackButtonPressed()
        {
            Finish(null);
            return true;
        }
    }
}
