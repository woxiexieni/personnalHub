using Microsoft.Maui.Controls.Shapes;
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

            // 面板样式跟「计划行动」页的 AI 结果面板完全一致：
            // 页面透明 + 一层 #66000000 的遮罩 + 白底圆角面板 + 顶部抓手。
            // 原来直接把 #22000000 刷在 ContentPage.BackgroundColor 上，
            // Android 上渲染成了一整块黑屏（用户截图里的黑框）。
            BackgroundColor = Colors.Transparent;

            var stack = new VerticalStackLayout { Spacing = 0 };

            // 标题：整句折行，不截断；面板本身能滚，长名字也能看完。
            var titleLabel = new Label
            {
                Text = _title,
                FontSize = 15,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#2C2C2A"),
                LineBreakMode = LineBreakMode.WordWrap,
            };
            stack.Children.Add(titleLabel);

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
            // 抓手固定在面板顶上，不跟着滚（AI 面板同款）
            var grabber = new BoxView
            {
                HeightRequest = 4,
                WidthRequest = 38,
                CornerRadius = 2,
                Color = Color.FromArgb("#D8D5CC"),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            };

            var sheetBody = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Star),
                },
                RowSpacing = 8,
            };
            sheetBody.Add(grabber, 0, 0);
            var scroll = new ScrollView
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Always,
                Content = stack,
            };
            sheetBody.Add(scroll, 0, 1);

            var panel = new Border
            {
                BackgroundColor = Color.FromArgb("#FFFFFF"),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle
                {
                    CornerRadius = new CornerRadius(18, 18, 0, 0),
                },
                Padding = new Thickness(16, 10, 16, 18),
                VerticalOptions = LayoutOptions.End,
                Content = sheetBody,
            };

            // 遮罩：单独一层 BoxView，和 AI 面板同色；点它关闭。
            var dim = new BoxView { Color = Color.FromArgb("#66000000") };
            dim.GestureRecognizers.Add(new TapGestureRecognizer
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
            grid.Add(dim, 0, 0);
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
