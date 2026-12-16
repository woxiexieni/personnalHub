using PersonalHub.Client.Data;
using System.Windows.Input;

namespace PersonalHub.Client.Controls
{
    /// <summary>
    /// 想法卡的「⋯」动作面板（R29）：照目标小项面板 + SettingsSheet 的模子 ——
    /// 点 ⋯ 从屏幕底部弹出，所有动作收在里面，卡片上不再摆一排按钮。
    ///
    /// 为什么是 PushModalAsync 的透明 ContentPage 而不是页内 overlay：
    /// SettingsSheet（R27）已验证这套在本项目稳，想法库列表本身就很重，
    /// 再叠一层常驻 overlay 不划算。
    ///
    /// 面板只负责"展示 + 关掉 + 回调"，不执行任何动作 ——
    /// 写动作的实现都在 IdeaListPage 里（它们要查库、刷新列表、触发同步）。
    /// </summary>
    /// 

    public enum IdeaActionKind
    {
        Restore,//恢复
        Practice,//信念练习
        ToGoal,//转目标
        ToggleDone,//处理完毕
        EditArtifact,//留成果
        ViewArtifact,//看成果
        MakeBelief,//转信念
        LinkTo,//关联到
        ChangeKind,//修改类型
        Delete,//删除想法
    }

    public sealed class IdeaActionSheet : ContentPage
    {
        /// <summary>面板上的一个动作。颜色给浅色主题的固定值 —— 面板本身是浅色底，不做深色适配（同 SettingsSheet）。</summary>
        public sealed class Item
        {
            public Item(string label, IdeaActionKind kind,LocalIdea Idea,
                string bg = "#FFFFFF", string fg = "#2C2C2A", bool bold = false)
            {
                Label = label;
                Kind = kind;
                idea = Idea;
                Bg = bg;
                Fg = fg;
                Bold = bold;
            }

            public string Label { get; }
            public IdeaActionKind Kind { get; }

            public LocalIdea idea { get; set; }
            public string Bg { get; }
            public string Fg { get; }
            public bool Bold { get; }
        }

        private static bool _open;
        private readonly string _title;
        private readonly string _subtitle;
        private readonly IReadOnlyList<Item> _actions;
        private ICommand _command;

        public static async Task ShowAsync(string title, string subtitle, IReadOnlyList<Item> actions ,ICommand command)
        {
            if (_open || actions.Count == 0) return;
            _open = true;
            try
            {
                await Shell.Current.Navigation.PushModalAsync(
                    new IdeaActionSheet(title, subtitle, actions,command), true);
            }
            catch
            {
                _open = false;
            }
        }

        private IdeaActionSheet(string title, string subtitle, IReadOnlyList<Item> actions,ICommand command)
        {
            _title = title;
            _subtitle = subtitle;
            _actions = actions;
            _command = command;

            // 遮罩调浅：原来 #66000000（40% 黑）在浅色列表页上像糊了一块黑屏，
            // 用户误以为是渲染错误。保留一点点压暗区分层级即可。
            BackgroundColor = Color.FromArgb("#22000000");

            var stack = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(18, 0) };

            // 标题：哪条想法。右上角 ✕ 与点外面等价，都是关闭。
            var head = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 8,
            };
            var titleLabel = new Label
            {
                Text = _title,
                FontSize = 15,
                FontAttributes = FontAttributes.Bold,
                MaxLines = 2,
                LineBreakMode = LineBreakMode.TailTruncation,
                VerticalOptions = LayoutOptions.Center,
            };
            head.Add(titleLabel, 0);

            var close = new Button
            {
                Text = "✕",
                FontSize = 15,
                WidthRequest = 34,
                HeightRequest = 34,
                Padding = 0,
                CornerRadius = 17,
                BackgroundColor = Color.FromArgb("#EDEDEA"),
                TextColor = Color.FromArgb("#5F5E5A"),
            };
            close.Clicked += async (_, _) => await CloseAsync();
            head.Add(close, 1);
            stack.Children.Add(head);

            if (_subtitle.Length > 0)
            {
                stack.Children.Add(new Label
                {
                    Text = _subtitle,
                    FontSize = 11,
                    TextColor = Color.FromArgb("#8A8A8E"),
                    Margin = new Thickness(0, 4, 0, 0),
                });
            }

            stack.Children.Add(new BoxView
            {
                HeightRequest = 1,
                Color = Color.FromArgb("#E3E0D8"),
                Margin = new Thickness(0, 12, 0, 10),
            });

            foreach (var action in _actions)
            {
                var btn = new Button
                {
                    Text = action.Label,
                    FontSize = 14,
                    FontAttributes = action.Bold ? FontAttributes.Bold : FontAttributes.None,
                    HorizontalOptions = LayoutOptions.Fill,
                    HeightRequest = 46,
                    Padding = new Thickness(14, 0),
                    CornerRadius = 10,
                    BackgroundColor = Color.FromArgb(action.Bg),
                    TextColor = Color.FromArgb(action.Fg),
                    Margin = new Thickness(0, 0, 0, 8),
                   Command=_command,
                   CommandParameter= action
                };
               
                
                stack.Children.Add(btn);
            }
            var panel = new Border
            {
                BackgroundColor = Color.FromArgb("#FAFAF8"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                {
                    CornerRadius = new CornerRadius(18, 18, 0, 0),
                },
                Padding = new Thickness(0, 14, 0, 24),
                VerticalOptions = LayoutOptions.End,
                Content = new ScrollView { Content = stack },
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

        // 硬件返回键关掉 modal 时不走 CloseAsync，_open 会永久卡 true，
        // 之后所有"更多…"点击都被 `if (_open) return` 静默吞掉。
        protected override bool OnBackButtonPressed()
        {
            _ = CloseAsync();
            return true;
        }

        // 任何绕过 CloseAsync 的关闭路径都在这里兜底复位。
        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            _open = false;
        }

        private async Task CloseAsync()
        {
            try
            {
                await Shell.Current.Navigation.PopModalAsync(true);
            }
            finally
            {
                _open = false;
            }
        }
    }
}
