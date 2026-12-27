using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>
    /// 成果图手动裁切 + 清晰度实时预览编辑器（R50）。
    /// 选完图不直接存，先进这一页：
    ///   1) 自由拖四角/拖框，只留要看的部分（黑边、状态栏一次切掉）；
    ///   2) 清晰度滑杆 4 档，下面显示的就是裁完+压完的真实 JPEG 和体积；
    ///   3) 点「用这张」才把结果交给调用方，预览与保存走同一个方法，所见即所得。
    /// 只影响新选的图，不动 proto / 服务端 / 数据库。Android 原生裁切，Windows 降级。
    /// </summary>
    public sealed class ImageCropPage : ContentPage
    {
        private static bool _open;
        private readonly TaskCompletionSource<(byte[] Bytes, int Width, int Height)?> _tcs = new();

        private byte[] _raw;
        private int _level = ArtifactImageCompressor.DefaultLevel;

        // 裁切框（相对原图的归一化坐标 0~1）
        private double _l, _t, _r = 1, _b = 1;
#if ANDROID
        private double _panL, _panT, _panR, _panB;
        private string _panHandle = string.Empty;
#endif

        // 舞台尺寸与原图显示矩形（像素）
        private double _stageW, _stageH, _drawW, _drawH, _offX, _offY;

        private int _previewSeq;
        private CancellationTokenSource? _previewCts;
        private Task? _previewTask;

#if ANDROID
        private global::Android.Graphics.Bitmap? _bitmap;
#endif

        private readonly Label _levelLabel = new();
        private readonly Label _previewInfo = new();
        private readonly Image _previewImg = new();
        private readonly AbsoluteLayout _stage = new();

        private readonly BoxView _dimTop = new(), _dimBottom = new(), _dimLeft = new(), _dimRight = new();
        private readonly Border _frame = new();
        private readonly Border _hTL = new(), _hTR = new(), _hBL = new(), _hBR = new();
        private readonly Image _stageImg = new();

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#6B6B70");
        private static readonly Color Blue = Color.FromArgb("#185FA5");
        private static readonly Color SoftBg = Color.FromArgb("#F7F6F2");
        private const double Handle = 28;
        private const double MinFrac = 0.06;

        public static async Task<(byte[] Bytes, int Width, int Height)?> ShowAsync(byte[] raw)
        {
            if (_open) return null;
            _open = true;
            var page = new ImageCropPage(raw);
            try
            {
                await Shell.Current.Navigation.PushModalAsync(page, true);
                return await page._tcs.Task;
            }
            finally { _open = false; }
        }

        private ImageCropPage(byte[] raw)
        {
            _raw = raw;
            BackgroundColor = SoftBg;
            Build();
            LoadRaw(raw);
        }

        private void Build()
        {
            var root = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) } };
            root.BackgroundColor = SoftBg;

            // 顶栏
            var bar = new Grid { Padding = new Thickness(16, 10), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            bar.Add(new Label { Text = "裁剪成果图", FontSize = 17, FontAttributes = FontAttributes.Bold, TextColor = Ink, VerticalOptions = LayoutOptions.Center }, 0, 0);
            var repick = new Button { Text = "重选", FontSize = 13, BackgroundColor = Colors.Transparent, TextColor = Blue, Padding = new Thickness(10, 4), HeightRequest = 36 };
            repick.Clicked += async (_, _) => await RePickAsync();
            bar.Add(repick, 1, 0);
            root.Add(bar, 0, 0);

            // 裁切舞台
            _stage.BackgroundColor = Color.FromArgb("#141414");
            _stage.SizeChanged += (_, _) => OnStageSized();

            _stageImg.Aspect = Aspect.AspectFit;
            _stage.Children.Add(_stageImg);

            var dim = Color.FromArgb("#99000000");
            foreach (var d in new[] { _dimTop, _dimBottom, _dimLeft, _dimRight })
            {
                d.BackgroundColor = dim;
                _stage.Children.Add(d);
            }

            _frame.Stroke = Colors.White;
            _frame.StrokeThickness = 2;
            _frame.Background = Colors.Transparent;
            _frame.StrokeShape = new Rectangle();
            _stage.Children.Add(_frame);

            foreach (var h in new[] { _hTL, _hTR, _hBL, _hBR })
            {
                h.BackgroundColor = Colors.White;
                h.Stroke = Blue;
                h.StrokeThickness = 1.5;
                h.StrokeShape = new Rectangle();
                _stage.Children.Add(h);
            }

#if ANDROID
            HookPan(_hTL, "tl"); HookPan(_hTR, "tr"); HookPan(_hBL, "bl"); HookPan(_hBR, "br"); HookPan(_frame, "move");
#endif
            root.Add(_stage, 0, 1);

            // 清晰度滑杆
            var ctrl = new VerticalStackLayout { Padding = new Thickness(20, 12, 20, 4), Spacing = 4 };
            var head = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            head.Add(new Label { Text = "清晰度", FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = Ink, VerticalOptions = LayoutOptions.Center }, 0, 0);
            _levelLabel.TextColor = Blue;
            _levelLabel.FontSize = 13;
            _levelLabel.VerticalOptions = LayoutOptions.Center;
            head.Add(_levelLabel, 1, 0);
            ctrl.Add(head);

            var slider = new Slider
            {
                Minimum = 0, Maximum = ArtifactImageCompressor.Levels.Length - 1,
                Value = ArtifactImageCompressor.DefaultLevel,
                ThumbColor = Blue, MinimumTrackColor = Blue, MaximumTrackColor = Color.FromArgb("#D3D1C7"),
                Margin = new Thickness(0, 4, 0, 0),
            };
            slider.ValueChanged += (_, e) =>
            {
                var idx = ClampInt((int)Math.Round(e.NewValue), 0, ArtifactImageCompressor.Levels.Length - 1);
                if (idx == _level) return;
                _level = idx;
                UpdateLevelLabel();
                SchedulePreview();
            };
            ctrl.Add(slider);

            var ticks = new Grid { ColumnDefinitions = new ColumnDefinitionCollection() };
            for (int i = 0; i < ArtifactImageCompressor.Levels.Length; i++) ticks.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            for (int i = 0; i < ArtifactImageCompressor.Levels.Length; i++)
                ticks.Add(new Label { Text = ArtifactImageCompressor.Levels[i].Name, FontSize = 11, TextColor = Muted, HorizontalTextAlignment = TextAlignment.Center }, i, 0);
            ctrl.Add(ticks);
            root.Add(ctrl, 0, 2);

            // 预览 + 底部按钮
            var bottom = new VerticalStackLayout { Padding = new Thickness(16, 8, 16, 16), Spacing = 10 };
            var prevCard = new Border
            {
                BackgroundColor = Colors.White,
                Stroke = Color.FromArgb("#E3E1DA"), StrokeThickness = 0.5,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(10) },
                Padding = new Thickness(10),
            };
            var prevRow = new Grid { ColumnDefinitions = { new ColumnDefinition(140), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 12 };
            _previewImg.Aspect = Aspect.AspectFit;
            _previewImg.HeightRequest = 84;
            _previewImg.BackgroundColor = Color.FromArgb("#141414");
            prevRow.Add(_previewImg, 0, 0);
            var prevText = new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
            prevText.Add(new Label { Text = "裁切 + 压缩后的实际效果", FontSize = 12, TextColor = Muted });
            _previewInfo.TextColor = Ink;
            _previewInfo.FontSize = 13;
            _previewInfo.LineBreakMode = LineBreakMode.WordWrap;
            prevText.Add(_previewInfo);
            prevRow.Add(prevText, 1, 0);
            prevCard.Content = prevRow;
            bottom.Add(prevCard);

            var btns = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 10 };
            var cancel = new Button { Text = "取消", FontSize = 15, HeightRequest = 44, CornerRadius = 12, BackgroundColor = Colors.White, TextColor = Ink, BorderColor = Color.FromArgb("#D3D1C7"), BorderWidth = 0.5 };
            cancel.Clicked += (_, _) => Finish(null);
            var use = new Button { Text = "用这张", FontSize = 15, HeightRequest = 44, CornerRadius = 12, BackgroundColor = Blue, TextColor = Colors.White };
            use.Clicked += (_, _) => Finish(ComputeCrop());
            btns.Add(cancel, 0, 0);
            btns.Add(use, 1, 0);
            bottom.Add(btns);
            root.Add(bottom, 0, 3);

            Content = root;
            UpdateLevelLabel();
        }

        private void UpdateLevelLabel()
        {
            var lv = ArtifactImageCompressor.Levels[_level];
            _levelLabel.Text = $"{lv.Name} · {lv.MaxEdge} / {lv.Quality}";
        }

        private void LoadRaw(byte[] raw)
        {
            _raw = raw;
            _l = _t = 0; _r = _b = 1;
            AbsoluteLayout.SetLayoutBounds(_stageImg, new Rect(0, 0, _stageW, _stageH));
            _stageImg.Source = ImageSource.FromStream(() => new MemoryStream(raw));
#if ANDROID
            _bitmap?.Dispose();
            _bitmap = global::Android.Graphics.BitmapFactory.DecodeByteArray(raw, 0, raw.Length);
            OnStageSized();
#endif
            SchedulePreview();
        }

        private async Task RePickAsync()
        {
            try
            {
                var file = await MediaPicker.PickPhotoAsync(new MediaPickerOptions { Title = "重选一张图" });
                if (file is null) return;
                byte[] raw;
                using (var s = await file.OpenReadAsync())
                using (var ms = new MemoryStream())
                {
                    await s.CopyToAsync(ms);
                    raw = ms.ToArray();
                }
                LoadRaw(raw);
            }
            catch (Exception ex) { await DisplayAlert("没选成", ex.Message, "好"); }
        }

        private void OnStageSized()
        {
            _stageW = _stage.Width;
            _stageH = _stage.Height;
            if (_stageW <= 0 || _stageH <= 0) return;

            int ow = 0, oh = 0;
#if ANDROID
            if (_bitmap is not null) { ow = _bitmap.Width; oh = _bitmap.Height; }
#endif
            if (ow > 0 && oh > 0)
            {
                double scale = Math.Min(_stageW / ow, _stageH / oh);
                _drawW = ow * scale;
                _drawH = oh * scale;
                _offX = (_stageW - _drawW) / 2;
                _offY = (_stageH - _drawH) / 2;
                AbsoluteLayout.SetLayoutBounds(_stageImg, new Rect(_offX, _offY, _drawW, _drawH));
            }
            else
            {
                _drawW = _stageW; _drawH = _stageH; _offX = _offY = 0;
                AbsoluteLayout.SetLayoutBounds(_stageImg, new Rect(0, 0, _stageW, _stageH));
            }
            PaintFrame();
        }

        private void PaintFrame()
        {
            if (_stageW <= 0 || _stageH <= 0) return;
            double cx = _offX + _l * _drawW;
            double cy = _offY + _t * _drawH;
            double cw = (_r - _l) * _drawW;
            double ch = (_b - _t) * _drawH;

            SetBounds(_dimTop, 0, 0, _stageW, Math.Max(0, cy));
            SetBounds(_dimBottom, 0, cy + ch, _stageW, Math.Max(0, _stageH - (cy + ch)));
            SetBounds(_dimLeft, 0, cy, Math.Max(0, cx), ch);
            SetBounds(_dimRight, cx + cw, cy, Math.Max(0, _stageW - (cx + cw)), ch);
            SetBounds(_frame, cx, cy, cw, ch);
            SetBounds(_hTL, cx, cy, Handle, Handle);
            SetBounds(_hTR, cx + cw - Handle, cy, Handle, Handle);
            SetBounds(_hBL, cx, cy + ch - Handle, Handle, Handle);
            SetBounds(_hBR, cx + cw - Handle, cy + ch - Handle, Handle, Handle);
        }

        private static void SetBounds(View v, double x, double y, double w, double h)
            => AbsoluteLayout.SetLayoutBounds(v, new Rect(x, y, Math.Max(0, w), Math.Max(0, h)));

#if ANDROID
        private void HookPan(View view, string handle)
        {
            var pan = new PanGestureRecognizer();
            pan.PanUpdated += (_, e) =>
            {
                if (_drawW <= 0 || _drawH <= 0) return;
                if (e.StatusType == GestureStatus.Started)
                {
                    _panHandle = handle;
                    _panL = _l; _panT = _t; _panR = _r; _panB = _b;
                }
                else if (e.StatusType == GestureStatus.Running || e.StatusType == GestureStatus.Completed)
                {
                    if (_panHandle != handle) return;
                    double dx = e.TotalX / _drawW;
                    double dy = e.TotalY / _drawH;
                    ApplyPan(handle, dx, dy);
                    PaintFrame();
                    if (e.StatusType == GestureStatus.Completed) SchedulePreview();
                    else SchedulePreview();
                }
            };
            view.GestureRecognizers.Add(pan);
        }

        private void ApplyPan(string handle, double dx, double dy)
        {
            double l = _panL, t = _panT, r = _panR, b = _panB;
            switch (handle)
            {
                case "tl":
                    l = Clamp(_panL + dx, 0, _panR - MinFrac);
                    t = Clamp(_panT + dy, 0, _panB - MinFrac);
                    break;
                case "tr":
                    r = Clamp(_panR + dx, _panL + MinFrac, 1);
                    t = Clamp(_panT + dy, 0, _panB - MinFrac);
                    break;
                case "bl":
                    l = Clamp(_panL + dx, 0, _panR - MinFrac);
                    b = Clamp(_panB + dy, _panT + MinFrac, 1);
                    break;
                case "br":
                    r = Clamp(_panR + dx, _panL + MinFrac, 1);
                    b = Clamp(_panB + dy, _panT + MinFrac, 1);
                    break;
                case "move":
                    double dl = Clamp(dx, -_panL, 1 - _panR);
                    double dt = Clamp(dy, -_panT, 1 - _panB);
                    l = _panL + dl; r = _panR + dl;
                    t = _panT + dt; b = _panB + dt;
                    break;
            }
            _l = l; _t = t; _r = r; _b = b;
        }
#endif

        private void SchedulePreview()
        {
            var seq = ++_previewSeq;
            _previewCts?.Cancel();
            var cts = new CancellationTokenSource();
            _previewCts = cts;
            _previewTask = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(120, cts.Token);
                    var result = ComputeCrop();
                    if (seq != _previewSeq) return;
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        if (seq != _previewSeq) return;
                        _previewImg.Source = ImageSource.FromStream(() => new MemoryStream(result.Bytes));
                        _previewInfo.Text = $"约 {result.Bytes.Length / 1024} KB" + (result.Width > 0 ? $" · {result.Width}×{result.Height}" : "");
                    });
                }
                catch (OperationCanceledException) { }
            });
        }

        private (byte[] Bytes, int Width, int Height) ComputeCrop()
        {
            var lv = ArtifactImageCompressor.Levels[_level];
#if ANDROID
            if (_bitmap is not null)
                return ArtifactImageCompressor.CropCompressBitmap(_bitmap, _l, _t, _r, _b, lv.MaxEdge, lv.Quality);
#endif
            return (_raw, 0, 0);
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
        private static int ClampInt(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        private async void Finish((byte[] Bytes, int Width, int Height)? result)
        {
            _previewCts?.Cancel();
            try { if (_previewTask is not null) await _previewTask; } catch { }
            if (!_tcs.Task.IsCompleted) _tcs.TrySetResult(result);
#if ANDROID
            _bitmap?.Dispose();
            _bitmap = null;
#endif
            await CloseAsync();
        }

        protected override bool OnBackButtonPressed()
        {
            Finish(null);
            return true;
        }

        private async Task CloseAsync()
        {
            try { await Shell.Current.Navigation.PopModalAsync(true); }
            catch { }
        }
    }
}
