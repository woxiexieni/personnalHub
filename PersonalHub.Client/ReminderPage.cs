using Microsoft.Maui.Controls.Shapes;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 待办提醒设置（R46）：图2 那种多选清单。
    /// 待办发生时 / 5 / 15 / 30 分钟前 / 1 / 2 小时前 / 1 / 2 / 7 天前 + 添加自定义。
    /// 每次改动即时落库 + 重排系统通知。QueryProperty id = 想法 id。
    /// </summary>
    [QueryProperty(nameof(IdeaId), "id")]
    public sealed class ReminderPage : ContentPage
    {
        private readonly TodoService _todos;
        private readonly TodoReminderService _reminder;

        private string _ideaId = string.Empty;
        public string IdeaId
        {
            get => _ideaId;
            set => _ideaId = value ?? string.Empty;
        }

        private static readonly int[] Presets = { 0, 5, 15, 30, 60, 120, 1440, 2880, 10080 };
        private static readonly Color Ink = Color.FromArgb("#2C2C2A");
        private static readonly Color Muted = Color.FromArgb("#8A8A8E");
        private static readonly Color Green = Color.FromArgb("#5B9A6B");
        private static readonly Color Line = Color.FromArgb("#ECECEC");

        private readonly HashSet<int> _selected = new();
        private Label _countLabel = null!;
        private VerticalStackLayout _list = null!;
        private bool _loaded;

        public ReminderPage(TodoService todos, TodoReminderService reminder)
        {
            _todos = todos;
            _reminder = reminder;
            Title = "提醒";
            BuildUI();
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (_loaded || string.IsNullOrEmpty(_ideaId)) return;
            _loaded = true;

            var rule = await _todos.GetRuleAsync(_ideaId);
            if (rule is null)
            {
                await DisplayAlert("还没保存", "先把这条待办保存，再回来设提醒。", "好");
                await Shell.Current.GoToAsync("..");
                return;
            }
            foreach (int m in TodoReminderService.ParseMinutes(rule.ReminderMinutes))
                _selected.Add(m);
            RenderList();
        }

        private void BuildUI()
        {
            var head = new Grid { Padding = new Thickness(16, 12), ColumnSpacing = 8,
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = GridLength.Star },
                } };
            var back = new Button { Text = "←", FontSize = 20, WidthRequest = 40,
                BackgroundColor = Colors.Transparent, TextColor = Ink, Padding = 0 };
            back.Clicked += (_, _) => _ = Shell.Current.GoToAsync("..");
            head.Add(back, 0, 0);
            head.Add(new Label { Text = "提醒", FontSize = 18, FontAttributes = FontAttributes.Bold,
                TextColor = Ink, VerticalOptions = LayoutOptions.Center }, 1, 0);

            _countLabel = new Label { Text = "已设置 0 个提醒", FontSize = 12, TextColor = Muted,
                HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 4, 0, 12) };

            _list = new VerticalStackLayout { Spacing = 0 };

            var custom = new Button
            {
                Text = "添加自定义", FontSize = 15, TextColor = Ink,
                BackgroundColor = Color.FromArgb("#F5F5F5"),
                Margin = new Thickness(0, 16, 0, 0),
                HorizontalOptions = LayoutOptions.Fill,
            };
            custom.Clicked += OnAddCustom;

            var scroll = new ScrollView
            {
                Content = new VerticalStackLayout
                {
                    Padding = new Thickness(16, 0),
                    Children = { _countLabel, _list, custom },
                },
            };

            var root = new Grid
            {
                RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition { Height = GridLength.Star },
                },
            };
            root.Add(head, 0, 0);
            root.Add(scroll, 0, 1);
            Content = root;
        }

        private void RenderList()
        {
            _list.Clear();
            _countLabel.Text = $"已设置 {_selected.Count} 个提醒";
            foreach (int m in Presets)
                _list.Add(BuildRow(m, TodoReminderService.FormatMinutes(m)));
            foreach (int m in _selected.Where(x => !Presets.Contains(x)).OrderBy(x => x))
                _list.Add(BuildRow(m, $"自定义 · {TodoReminderService.FormatMinutes(m)}"));
        }

        private View BuildRow(int minutes, string label)
        {
            var box = new Border
            {
                Stroke = Line, StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(0) },
                Padding = new Thickness(14, 0),
                HeightRequest = 52,
                BackgroundColor = Colors.Transparent,
            };
            var check = new Label
            {
                Text = _selected.Contains(minutes) ? "☑" : "☐",
                FontSize = 20, TextColor = _selected.Contains(minutes) ? Green : Muted,
                VerticalOptions = LayoutOptions.Center, WidthRequest = 34,
            };
            var text = new Label { Text = label, FontSize = 15, TextColor = Ink,
                VerticalOptions = LayoutOptions.Center };
            var grid = new Grid { ColumnSpacing = 4,
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = GridLength.Star },
                } };
            grid.Add(check, 0, 0);
            grid.Add(text, 1, 0);
            box.Content = grid;

            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => _ = ToggleAsync(minutes);
            box.GestureRecognizers.Add(tap);
            return box;
        }

        private async Task ToggleAsync(int minutes)
        {
            if (_selected.Contains(minutes)) _selected.Remove(minutes);
            else _selected.Add(minutes);
            RenderList();
            await PersistAsync();
        }

        private async void OnAddCustom(object? sender, EventArgs e)
        {
            string answer = await DisplayPromptAsync("自定义提醒", "提前多少分钟提醒？（0=发生时）",
                initialValue: "30", keyboard: Keyboard.Numeric);
            if (string.IsNullOrWhiteSpace(answer) || !int.TryParse(answer.Trim(), out int m) || m < 0 || m > 40320)
            {
                if (!string.IsNullOrWhiteSpace(answer))
                    await DisplayAlert("不对", "填 0~40320 之间的分钟数（28天内）。", "好");
                return;
            }
            _selected.Add(m);
            RenderList();
            await PersistAsync();
        }

        private async Task PersistAsync()
        {
            var rule = await _todos.GetRuleAsync(_ideaId);
            if (rule is null) return;
            rule.ReminderMinutes = string.Join(",", _selected.OrderBy(x => x));
            await _todos.SaveRuleAsync(rule);
            await _reminder.RescheduleAsync(_ideaId);
        }
    }
}
