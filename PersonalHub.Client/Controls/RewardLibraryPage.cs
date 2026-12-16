using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>
    /// 奖励库弹层：一张"后备强化物菜单"。
    ///
    /// 设计取向（用户拍板过的）：
    ///   - 打开就是点选，一步回填；管理藏进「⋯」，不让新手一进来面对表单。
    ///   - 奖励项只有三元素：名称 + emoji + 类别（吃/玩/歇/买）。价格/门槛不在这里。
    ///   - 内容全是用户自己留的，系统不推荐、AI 不生成 —— 这是菜单，不是建议清单。
    ///
    /// 返回：点中了某项 → 那一项的副本；取消/返回键 → null。跟 TextEditorPage 同一套模态模式。
    /// </summary>
    public sealed class RewardLibraryPage : ContentPage
    {
        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#888780");
        private static readonly Color Stroke = Color.FromArgb("#E3E0D8");
        private static readonly Color Accent = Color.FromArgb("#185FA5");

        private static bool _open;
        private readonly TaskCompletionSource<RewardItem?> _result =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly VerticalStackLayout _body = new() { Spacing = 12 };
        private bool _closing;

        public static async Task<RewardItem?> ShowAsync()
        {
            if (_open) return null;
            _open = true;
            try
            {
                var page = new RewardLibraryPage();
                try { await Shell.Current.Navigation.PushModalAsync(page, true); }
                catch { return null; }
                return await page._result.Task;
            }
            finally { _open = false; }
        }

        private RewardLibraryPage()
        {
            BackgroundColor = Color.FromArgb("#FAF9F5");
            Build();
            Render();
        }

        private void Build()
        {
            var head = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                Padding = new Thickness(20, 14, 16, 8),
            };
            head.Add(new VerticalStackLayout
            {
                Spacing = 2,
                Children =
                {
                    new Label { Text = "奖励库", FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = Ink },
                    new Label { Text = "点一个填进待办 · 想加新的直接在下面加", FontSize = 12, TextColor = Muted },
                },
            }, 0, 0);

            var close = new Button
            {
                Text = "关闭", FontSize = 13, HeightRequest = 34, Padding = new Thickness(12, 0),
                BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Muted,
            };
            close.Clicked += async (_, _) => await CancelAsync();
            head.Add(close, 1, 0);

            var add = new Button
            {
                Text = "＋ 加一个奖励", FontSize = 14, HeightRequest = 42,
                BackgroundColor = Accent, TextColor = Colors.White,
            };
            add.Clicked += async (_, _) => await OnAddAsync();

            var clear = new Button
            {
                Text = "清空", FontSize = 11, BackgroundColor = Colors.Transparent, TextColor = Muted,
                HorizontalOptions = LayoutOptions.End,
            };
            clear.Clicked += async (_, _) => await OnClearAsync();

            var root = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Star),
                    new RowDefinition(GridLength.Auto),
                },
                Padding = new Thickness(0, 0, 0, 10),
                RowSpacing = 6,
            };
            root.Add(head, 0, 0);
            root.Add(new ScrollView { Content = _body, Padding = new Thickness(20, 6) }, 0, 1);
            root.Add(new VerticalStackLayout
            {
                Spacing = 4, Padding = new Thickness(20, 6),
                Children = { add, clear },
            }, 0, 2);

            Content = root;
        }

        private void Render()
        {
            _body.Children.Clear();
            var items = RewardLibrary.EnsureSeeded();

            foreach (string category in RewardLibrary.Categories)
            {
                var group = items.Where(r => r.Category == category).ToList();
                if (group.Count == 0) continue;

                _body.Children.Add(new Label
                {
                    Text = category, FontSize = 12, TextColor = Muted, Margin = new Thickness(0, 6, 0, 0),
                });
                foreach (var item in group)
                    _body.Children.Add(BuildChip(item));
            }

            if (items.Count == 0)
            {
                _body.Children.Add(new Label
                {
                    Text = "库是空的。点下面「加一个奖励」开始。",
                    FontSize = 13, TextColor = Muted, Margin = new Thickness(0, 30),
                    HorizontalTextAlignment = TextAlignment.Center,
                });
            }
        }

        private View BuildChip(RewardItem item)
        {
            var name = new Label
            {
                Text = $"{item.Glyph}  {item.Name}",
                FontSize = 15, TextColor = Ink, VerticalOptions = LayoutOptions.Center,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            var edit = new Button
            {
                Text = "⋯", FontSize = 16, WidthRequest = 34, HeightRequest = 30, Padding = new Thickness(0),
                BackgroundColor = Color.FromArgb("#F1EFE8"), TextColor = Muted,
            };
            var captured = item;
            edit.Clicked += async (_, _) => await OnEditAsync(captured);

            var grid = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                ColumnSpacing = 8, Padding = new Thickness(14, 10),
            };
            grid.Add(name, 0, 0);
            grid.Add(edit, 1, 0);

            var card = new Border
            {
                BackgroundColor = Color.FromArgb("#FFFFFF"), Stroke = Stroke,
                StrokeThickness = 1, Padding = new Thickness(0),
            };
            card.StrokeShape = new RoundRectangle { CornerRadius = 12 };
            card.Content = grid;
            card.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() => Pick(captured)),
            });
            return card;
        }

        private void Pick(RewardItem item)
        {
            if (_closing) return;
            _closing = true;
            _result.TrySetResult(Clone(item));
            _ = PopAsync();
        }

        // ============================================================
        // 增删改写：就地学 + 集中管，不做表单
        // ============================================================

        private async Task OnAddAsync()
        {
            string? name = await TextEditorPage.ShowAsync("加一个奖励", placeholder: "比如：吃顿好的 / 打两把游戏", compact: true);
            if (string.IsNullOrWhiteSpace(name)) return;

            string? category = await DisplayActionSheet("归到哪一类", "取消", null, RewardLibrary.Categories);
            if (category is null || category == "取消" || !RewardLibrary.Categories.Contains(category)) return;

            RewardLibrary.Learn(name, category);
            Render();
        }

        private async Task OnEditAsync(RewardItem item)
        {
            string? choice = await DisplayActionSheet($"{item.Glyph} {item.Name}", "取消", null,
                "改名", "换图标", "换类别", "删除");
            if (choice is null || choice == "取消") return;

            switch (choice)
            {
                case "改名":
                    string? name = await TextEditorPage.ShowAsync("改名字", item.Name, compact: true);
                    if (!string.IsNullOrWhiteSpace(name)) { item.Name = name.Trim(); RewardLibrary.Update(item); Render(); }
                    break;
                case "换图标":
                    string[] glyphs = { "🧋", "🍜", "🍰", "🎮", "🎬", "😌", "👟", "🛍️", "🎁" };
                    string? glyph = await DisplayActionSheet("选个图标", "取消", null, glyphs);
                    if (glyph is not null && glyph != "取消") { item.Glyph = glyph; RewardLibrary.Update(item); Render(); }
                    break;
                case "换类别":
                    string? cat = await DisplayActionSheet("归到哪一类", "取消", null, RewardLibrary.Categories);
                    if (cat is not null && cat != "取消" && RewardLibrary.Categories.Contains(cat))
                    { item.Category = cat; RewardLibrary.Update(item); Render(); }
                    break;
                case "删除":
                    bool ok = await DisplayAlert("删除奖励", $"把「{item.Name}」从库里删掉？已挂在待办上的不受影响。", "删除", "取消");
                    if (ok) { RewardLibrary.Delete(item.Id); Render(); }
                    break;
            }
        }

        private async Task OnClearAsync()
        {
            bool ok = await DisplayAlert("清空奖励库", "把所有奖励项清掉？已挂在待办上的不受影响。", "清空", "取消");
            if (!ok) return;
            RewardLibrary.Clear();
            Render();
        }

        private async Task CancelAsync()
        {
            if (_closing) return;
            _closing = true;
            _result.TrySetResult(null);
            await PopAsync();
        }

        private async Task PopAsync()
        {
            try { await Shell.Current.Navigation.PopModalAsync(true); }
            catch { _open = false; }
        }

        protected override bool OnBackButtonPressed()
        {
            _ = CancelAsync();
            return true;
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            if (!_closing) _result.TrySetResult(null);
            _open = false;
        }

        private static RewardItem Clone(RewardItem r) => new()
        {
            Id = r.Id, Name = r.Name, Glyph = r.Glyph,
            Category = r.Category, CreatedAt = r.CreatedAt,
        };
    }
}
