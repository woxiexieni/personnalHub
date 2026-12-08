using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>
    /// 底部滑出的设置面板（R27）：模仿 Obsidian 的 modal sheet ——
    /// 半屏、贴底、圆角顶角、点外面关掉，背后主界面仍可见。
    ///
    /// 为什么自绘不用 CommunityToolkit 的 Popup：项目没引那套包，为一个页面加依赖不值；
    /// PeekPage 已经验证过"透明 ContentPage + PushModalAsync"这套在本项目稳，照它的模子来。
    ///
    /// 入口按需往上加（R27 时间线设置、R28 自动记账规则），这层壳不用改结构。
    /// </summary>
    public sealed class SettingsSheet : ContentPage
    {
        private static bool _open;
        private readonly LocalRecordStore<LocalPendingSegment>? _segments;
        private readonly PieceSettings? _pieces;

        public static async Task ShowAsync(
            LocalRecordStore<LocalPendingSegment>? segments = null,
            PieceSettings? pieces = null)
        {
            if (_open) return;
            _open = true;
            try
            {
                await Shell.Current.Navigation.PushModalAsync(
                    new SettingsSheet(segments, pieces), true);
            }
            catch
            {
                _open = false;
            }
        }

        private SettingsSheet(LocalRecordStore<LocalPendingSegment>? segments, PieceSettings? pieces)
        {
            _segments = segments;
            _pieces = pieces;
            BackgroundColor = Color.FromArgb("#66000000");

            var panel = new Border
            {
                BackgroundColor = Color.FromArgb("#FAFAF8"),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(18, 18, 0, 0) },
                Padding = new Thickness(0, 8, 0, 24),
                VerticalOptions = LayoutOptions.End,
                HeightRequest = 520,
                Content = BuildContent(),
            };

            var outside = new BoxView { Color = Colors.Transparent };
            outside.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await CloseAsync()),
            });

            var grid = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition(GridLength.Star),
                    new RowDefinition(GridLength.Auto),
                },
            };
            grid.Add(outside, 0, 0);
            grid.Add(panel, 0, 1);
            Content = grid;
        }

        private View BuildContent()
        {
            var stack = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(18, 0) };

            // 标题行：中间"设置"，右上角 ✕
            var head = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
            var title = new Label
            {
                Text = "设置",
                FontSize = 16,
                FontAttributes = FontAttributes.Bold,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            };
            Grid.SetColumn(title, 1);
            head.Children.Add(title);
            var close = new Button
            {
                Text = "✕",
                FontSize = 16,
                WidthRequest = 36,
                HeightRequest = 36,
                Padding = 0,
                CornerRadius = 18,
                BackgroundColor = Color.FromArgb("#EDEDEA"),
                TextColor = Color.FromArgb("#5F5E5A"),
                HorizontalOptions = LayoutOptions.End,
            };
            close.Clicked += async (_, _) => await CloseAsync();
            Grid.SetColumn(close, 2);
            head.Children.Add(close);
            stack.Children.Add(head);

            // 入口列表：目前只有"时间线设置"一项
            stack.Children.Add(new Label
            {
                Text = "系统设置",
                FontSize = 11,
                TextColor = Color.FromArgb("#8A8A8E"),
                Margin = new Thickness(0, 18, 0, 6),
            });

            var timelineBtn = new Button
            {
                Text = "时间线设置   ›",
                FontSize = 14,
                HorizontalOptions = LayoutOptions.Fill,
                HeightRequest = 46,
                Padding = new Thickness(14, 0),
                CornerRadius = 10,
                BackgroundColor = Color.FromArgb("#FFFFFF"),
                TextColor = Color.FromArgb("#2C2C2A"),
                Margin = new Thickness(0, 0, 0, 8),
            };
            timelineBtn.Clicked += async (_, _) => await OpenTimelineAsync();
            stack.Children.Add(timelineBtn);

            // R28：自动记账的「教过一次」规则集中在这里看。刻意不做编辑框 ——
            // 规则是点探针卡的「认这条」从原文现学的，设置页只管查看/停用/删除。
            var payBtn = new Button
            {
                Text = "自动记账规则   ›",
                FontSize = 14,
                HorizontalOptions = LayoutOptions.Fill,
                HeightRequest = 46,
                Padding = new Thickness(14, 0),
                CornerRadius = 10,
                BackgroundColor = Color.FromArgb("#FFFFFF"),
                TextColor = Color.FromArgb("#2C2C2A"),
                Margin = new Thickness(0, 0, 0, 8),
            };
            payBtn.Clicked += async (_, _) =>
                await OpenSubPageAsync(new PaymentRulesPage());
            stack.Children.Add(payBtn);

            var hint = new Label
            {
                Text = "改完立即生效，不用重启 app。调得不对随时回来改。",
                FontSize = 11,
                TextColor = Color.FromArgb("#8A8A8E"),
                Margin = new Thickness(0, 6, 0, 0),
            };
            stack.Children.Add(hint);

            return new ScrollView { Content = stack };
        }

        /// <summary>
        /// 从设置面板进入子页。
        ///
        /// 面板是 PushModalAsync 推出来的模态页。在这里直接用 Navigation.PushAsync，
        /// 子页会被压到模态层下面（Shell 的模态栈和主栈是两套），屏幕上什么都没变，
        /// 表现就是"点了没反应"。所以先关掉面板，再走 Shell 主导航栈推页。
        /// 返回时正常回退到调用设置的那个页，设置可以再次打开。
        /// </summary>
        private async Task OpenSubPageAsync(Page page)
        {
            await CloseAsync();
            await Shell.Current.Navigation.PushAsync(page, true);
        }

        private Task OpenTimelineAsync()
            => OpenSubPageAsync(new TimelineSettingsPage(_segments, _pieces));

        private async Task CloseAsync()
        {
            try
            {
                await Shell.Current.Navigation.PopModalAsync(true);
            }
            catch
            {
                // 面板已经被关掉 / 页面正在切走：静默放过，绝不让 async void 处理器抛出去。
            }
            finally
            {
                _open = false;
            }
        }
    }
}
