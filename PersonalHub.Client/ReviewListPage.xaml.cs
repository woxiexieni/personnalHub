using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Controls;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 复盘列表（R43）：一个复盘一张卡，四段（目标/事实/差距/下一步）内嵌在卡里，
    /// R46：默认折叠、点段头展开。段下每条"# 标题 / 文字"可点开就地编辑，改完落库并触发同步。
    /// 右上角 ＋ 进 AI 对话页创建复盘。
    /// </summary>
    public partial class ReviewListPage : ContentPage
    {
        private readonly ReviewService _svc;

        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Blue = Color.FromArgb("#185FA5");
        private static readonly Color CardBorder = Color.FromArgb("#E3E0D8");
        private static readonly Color SectionBg = Color.FromArgb("#F7F6F2");

        public ReviewListPage(ReviewService svc)
        {
            InitializeComponent();
            _svc = svc;
            ToolbarItems.Add(new ToolbarItem
            {
                Text = "＋", Order = ToolbarItemOrder.Primary, Priority = 1,
                Command = new Command(async () => await Shell.Current.GoToAsync(
                    $"{RecordCatalog.ReviewChatRoute}?reviewId=")),
            });
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await LoadAsync();
        }

        private async Task LoadAsync()
        {
            var reviews = await _svc.ListAsync();
            Rows.Children.Clear();
            EmptyLabel.IsVisible = reviews.Count == 0;
            foreach (var r in reviews)
            {
                var bundle = await _svc.BundleAsync(r.Id);
                if (bundle is not null) Rows.Children.Add(BuildCard(bundle));
            }
        }

        private View BuildCard(ReviewBundle bundle)
        {
            var cardStack = new VerticalStackLayout { Spacing = 0 };

            var title = new Label
            {
                Text = string.IsNullOrWhiteSpace(bundle.Review.Title) ? "（无标题复盘）" : bundle.Review.Title,
                FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Ink,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            var meta = new Label
            {
                Text = $"{Period.ToLocalTime(bundle.Review.CreatedAt):yyyy-MM-dd HH:mm} · {bundle.Turns.Count} 轮对话"
                       + (bundle.Review.Status == 0 ? " · 进行中" : string.Empty),
                FontSize = 11, TextColor = Muted,
            };
            var head = new VerticalStackLayout { Spacing = 3, Padding = new Thickness(14, 12, 14, 10) };
            head.Children.Add(title);
            head.Children.Add(meta);
            // 长按标题改标题 / 删除复盘
            head.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await OnCardMenuAsync(bundle.Review)),
            });
            cardStack.Children.Add(head);

            for (int s = 0; s < 4; s++)
                cardStack.Children.Add(BuildSection(bundle.Review.Id, s, bundle.Sections));

            var card = new Border
            {
                Stroke = CardBorder, StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                BackgroundColor = Colors.White, Padding = new Thickness(0), Content = cardStack,
            };
            return card;
        }

        /// <summary>一段：段头（点展开/收起）+ 段内编号条目。R46：默认折叠。</summary>
        private View BuildSection(string reviewId, int section, Dictionary<int, List<LocalReviewItem>> sections)
        {
            var body = new VerticalStackLayout
            {
                Spacing = 6, Padding = new Thickness(14, 0, 14, 10),
                IsVisible = false,   // 默认折叠：列表先给概览，想看哪段点哪段
            };
            sections.TryGetValue(section, out var items);
            items ??= new List<LocalReviewItem>();
            if (items.Count == 0)
            {
                body.Children.Add(new Label
                {
                    Text = "（这段还没内容）", FontSize = 12, TextColor = Muted,
                });
            }
            int n = 1;
            foreach (var item in items)
                body.Children.Add(BuildItemRow(item, n++));

            var headLabel = new Label
            {
                Text = $"{ReviewService.SectionNames[section]} ▸",
                FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Blue,
                Padding = new Thickness(14, 6, 14, 6),
            };
            var container = new VerticalStackLayout { Spacing = 0 };
            container.Children.Add(headLabel);
            container.Children.Add(body);
            headLabel.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() =>
                {
                    body.IsVisible = !body.IsVisible;
                    headLabel.Text = $"{ReviewService.SectionNames[section]} {(body.IsVisible ? "▾" : "▸")}";
                }),
            });
            return container;
        }

        private View BuildItemRow(LocalReviewItem item, int number)
        {
            var titleLabel = new Label
            {
                Text = $"#{number} " + (string.IsNullOrWhiteSpace(item.Title) ? string.Empty : item.Title),
                FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Ink,
            };
            var textLabel = new Label
            {
                Text = item.Text, FontSize = 13, TextColor = Ink,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            var row = new VerticalStackLayout
            {
                Spacing = 3, Padding = new Thickness(10, 8),
                BackgroundColor = SectionBg,
            };
            row.Children.Add(titleLabel);
            row.Children.Add(textLabel);

            row.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await OnEditItemAsync(item)),
            });
            return row;
        }

        private async Task OnEditItemAsync(LocalReviewItem item)
        {
            string choice = await DisplayActionSheet(
                string.IsNullOrWhiteSpace(item.Title) ? item.Text : $"{item.Title}｜{item.Text}",
                "取消", null, "修改文字", "删除这条");
            if (choice == "修改文字")
            {
                string? next = await Controls.TextEditorPage.ShowAsync(
                    "修改这条内容", initial: item.Text, placeholder: "改成你更准确的说法");
                if (next is null) return;
                item.Text = next.Trim();
                if (item.Text.Length == 0) return;
                await _svc.UpdateItemAsync(item);
                await LoadAsync();
            }
            else if (choice == "删除这条")
            {
                await _svc.DeleteItemAsync(item);
                await LoadAsync();
            }
        }

        private async Task OnCardMenuAsync(LocalReview review)
        {
            string choice = await DisplayActionSheet(review.Title, "取消", null, "改标题", "查看对话", "删除复盘");
            if (choice == "改标题")
            {
                string? next = await Controls.TextEditorPage.ShowAsync(
                    "复盘标题", initial: review.Title, placeholder: "给这次复盘起个名");
                if (next is null) return;
                await _svc.RenameAsync(review.Id, next);
                await LoadAsync();
            }
            else if (choice == "查看对话")
            {
                await Shell.Current.GoToAsync(
                    $"{RecordCatalog.ReviewChatRoute}?reviewId={Uri.EscapeDataString(review.Id)}");
            }
            else if (choice == "删除复盘")
            {
                bool ok = await DisplayAlert("删除复盘", "这条复盘连同四段、对话一起删除。确定？", "删除", "取消");
                if (!ok) return;
                await _svc.DeleteAsync(review.Id);
                await LoadAsync();
            }
        }
    }
}
