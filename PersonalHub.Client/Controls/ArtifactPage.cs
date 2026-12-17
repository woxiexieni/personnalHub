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
    /// 成果录入弹层（R39）：文字 / 图片 / 语音三选一。
    ///
    /// 文本框的语义跟着类型走：文字类 = obsidian 链接或内容（兼容老 ArtifactUri）；
    /// 图片/语音类 = 图片/录音的说明。所以不是"多字段表单"，而是一块布随时换身份。
    ///
    /// 麦克风只摆图标、点了明确告知没实现 —— 不做假按钮骗点击。
    /// × 是清空文本框，不是删除成果（删除走底部「移除成果」）。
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
        private bool _hadImage;

        private readonly Dictionary<int, Label> _modeLabels = new();
        private Editor _editor = null!;
        private Label _imageHint = null!;
        private Image _preview = null!;
        private VerticalStackLayout _imageBox = null!;

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Blue = Color.FromArgb("#185FA5");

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
                Padding = new Thickness(18, 10, 18, 20),
                VerticalOptions = LayoutOptions.End,
                MaximumWidthRequest = 560,
                HorizontalOptions = LayoutOptions.Center,
            };

            var body = new VerticalStackLayout { Spacing = 12 };

            body.Children.Add(new Label
            {
                Text = "留成果",
                FontSize = 17,
                FontAttributes = FontAttributes.Bold,
                TextColor = Ink,
            });
            body.Children.Add(new Label
            {
                Text = "文字 / 图片 / 语音 三选一。图片和语音时，下面文本框写说明。",
                FontSize = 11,
                TextColor = Muted,
                LineBreakMode = LineBreakMode.WordWrap,
            });

            var modes = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                },
            };
            AddMode(modes, 0, ArtifactHelper.Text, "文字");
            AddMode(modes, 1, ArtifactHelper.Image, "图片");
            AddMode(modes, 2, ArtifactHelper.Voice, "🎤 语音");
            body.Children.Add(modes);

            // 文本框：右上角 × 只清内容；不用 AutoSize=TextChanges（敲一字整页重布局的老坑）
            var editorRow = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            _editor = new Editor
            {
                Text = _text,
                FontSize = 14,
                TextColor = Ink,
                Placeholder = "贴 obsidian 链接 / 写一句说明",
                PlaceholderColor = Muted,
                MinimumHeightRequest = 108,
                HeightRequest = 120,
                BackgroundColor = Color.FromArgb("#F7F6F2"),
            };
            editorRow.Add(_editor, 0, 0);
            var clear = new Button
            {
                Text = "×",
                FontSize = 18,
                WidthRequest = 34,
                HeightRequest = 34,
                Padding = 0,
                CornerRadius = 17,
                BackgroundColor = Color.FromArgb("#EFEDE6"),
                TextColor = Muted,
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(6, 2, 0, 0),
            };
            clear.Clicked += (_, _) => _editor.Text = string.Empty;
            editorRow.Add(clear, 1, 0);
            body.Children.Add(editorRow);

            _imageBox = new VerticalStackLayout { Spacing = 8 };
            var pickBtn = new Button
            {
                Text = "🖼 从相册选一张",
                FontSize = 13,
                HeightRequest = 40,
                CornerRadius = 12,
                BackgroundColor = Color.FromArgb("#EEF3FA"),
                TextColor = Blue,
            };
            pickBtn.Clicked += async (_, _) => await PickImageAsync();
            _imageBox.Children.Add(pickBtn);

            _preview = new Image
            {
                HeightRequest = 180,
                Aspect = Aspect.AspectFit,
                IsVisible = false,
            };
            _imageBox.Children.Add(_preview);
            _imageHint = new Label { Text = "", FontSize = 11, TextColor = Muted };
            _imageBox.Children.Add(_imageHint);
            body.Children.Add(_imageBox);

            var footer = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star),
                },
            };
            var remove = Pill("移除", Color.FromArgb("#F1EFE8"), Ink);
            remove.IsVisible = ArtifactHelper.HasAny(_idea);
            remove.Clicked += (_, _) => Finish(new ArtifactDraft { Kind = ArtifactHelper.Text, Text = string.Empty, Cleared = true });
            footer.Add(remove, 0, 0);

            var cancel = Pill("取消", Color.FromArgb("#F7F6F2"), Muted);
            cancel.Clicked += (_, _) => Finish(null);
            footer.Add(cancel, 1, 0);

            var save = Pill("保存", Blue, Colors.White);
            save.Clicked += (_, _) => Save();
            footer.Add(save, 2, 0);
            body.Children.Add(footer);

            var scroll = new ScrollView { Content = body };
            card.Content = scroll;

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

        private Button Pill(string text, Color bg, Color fg) => new()
        {
            Text = text,
            FontSize = 13,
            HeightRequest = 40,
            CornerRadius = 12,
            BackgroundColor = bg,
            TextColor = fg,
            Margin = new Thickness(3, 0),
        };

        private void AddMode(Grid grid, int col, int kind, string label)
        {
            var lbl = new Label
            {
                Text = label,
                FontSize = 13,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
                Padding = new Thickness(0, 10),
                Margin = new Thickness(3, 0),
            };
            lbl.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () =>
                {
                    if (kind == ArtifactHelper.Voice)
                    {
                        await DisplayAlert("语音成果", "录音先留着没做，现在只能用文字或图片。", "好");
                        return;
                    }
                    _kind = kind;
                    PaintModes();
                }),
            });
            grid.Add(lbl, 0, col);
            _modeLabels[kind] = lbl;
        }

        private void PaintModes()
        {
            foreach (var kv in _modeLabels)
            {
                bool on = kv.Key == _kind;
                kv.Value.BackgroundColor = on ? Color.FromArgb("#E8F1EA") : Color.FromArgb("#F7F6F2");
                kv.Value.TextColor = on ? Color.FromArgb("#2F6B3C") : Muted;
            }
            _imageBox.IsVisible = _kind == ArtifactHelper.Image;
            bool hasImg = _imageBytes.Length > 0;
            _preview.IsVisible = hasImg;
            _imageHint.Text = hasImg
                ? $"已选图片 · {_imageBytes.Length / 1024} KB（保存后随想法一起同步）"
                : (_hadImage ? "已有一张图，不选就原样保留" : "选完图可以再改下面的说明");
            if (hasImg) _preview.Source = ImageSource.FromStream(() => new MemoryStream(_imageBytes));
        }

        private async Task LoadExistingAsync()
        {
            if (_idea.ArtifactKind != ArtifactHelper.Image) return;
            var existing = await _images.GetAsync(_idea.Id);
            if (existing is null || existing.Jpeg.Length == 0) return;
            _hadImage = true;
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
                if (file is null) return;   // 用户放弃选图，不是错误

                using var stream = await file.OpenReadAsync();
                var (bytes, w, h) = await ArtifactImageCompressor.CompressAsync(stream);
                _imageBytes = bytes;
                _imageW = w;
                _imageH = h;
                PaintModes();
            }
            catch (Exception ex)
            {
                await DisplayAlert("没选成图片", ex.Message, "好");
            }
        }

        private void Save()
        {
            if (_kind == ArtifactHelper.Image && _imageBytes.Length == 0)
            {
                DisplayAlert("还没选图", "点「从相册选一张」挑一张，或者切回文字。", "好");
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
