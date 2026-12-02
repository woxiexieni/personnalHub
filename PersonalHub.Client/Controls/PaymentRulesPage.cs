using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>
    /// 自动记账规则子页（R28）：只查看 / 停用 / 删除，不做编辑。
    ///
    /// 规则不是人写出来的 —— 是在记账页的探针卡上点「认这条」，从通知原文
    /// 挖掉数字学出来的。所以这里给一个输入框让人填关键词是没意义的：
    /// 人离开那条通知就想不起它长什么样了。
    ///
    /// 纯共享代码：Windows 上也能打开（列表为空），不碰 #if ANDROID，
    /// 不会因为平台差异编译失败。
    /// </summary>
    public sealed class PaymentRulesPage : ContentPage
    {
        private readonly VerticalStackLayout _list = new() { Spacing = 8 };

        public PaymentRulesPage()
        {
            Title = "自动记账规则";
            BackgroundColor = Color.FromArgb("#FAFAF8");

            var stack = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(18, 16) };

            stack.Children.Add(new Label
            {
                Text = "教过一次的支付通知",
                FontSize = 14,
                FontAttributes = FontAttributes.Bold,
            });
            stack.Children.Add(new Label
            {
                Text = "在记账页看到「没认出来」，点一下「认这条」，下次同种文案就自动认。"
                     + "规则只在这台手机上生效，不同步、不上传。",
                FontSize = 11,
                LineBreakMode = LineBreakMode.WordWrap,
                TextColor = Color.FromArgb("#8A8A8E"),
            });

            var disableAll = new Button
            {
                Text = "全部停用（退回内置识别）",
                FontSize = 12,
                HeightRequest = 38,
                CornerRadius = 9,
                BackgroundColor = Color.FromArgb("#F1EFE8"),
                TextColor = Color.FromArgb("#5F5E5A"),
            };
            disableAll.Clicked += (_, _) =>
            {
                PaymentRules.DisableAll();
                Load();
            };
            stack.Children.Add(disableAll);

            stack.Children.Add(_list);

            var clear = new Button
            {
                Text = "清空全部规则",
                FontSize = 12,
                HeightRequest = 38,
                CornerRadius = 9,
                BackgroundColor = Colors.Transparent,
                TextColor = Color.FromArgb("#A32D2D"),
                Margin = new Thickness(0, 10, 0, 0),
            };
            clear.Clicked += async (_, _) =>
            {
                bool yes = await DisplayAlert("清空规则",
                    "删掉之后，这些文案又要重新点一次「认这条」。停用就够的话别清空。",
                    "清空", "取消");
                if (!yes) return;
                PaymentRules.Clear();
                Load();
            };
            stack.Children.Add(clear);

            Content = new ScrollView { Content = stack };
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            Load();
        }

        private void Load()
        {
            _list.Children.Clear();
            var rules = PaymentRules.GetAll();

            if (rules.Count == 0)
            {
                _list.Children.Add(new Label
                {
                    Text = "还没教过任何一条。Windows 端没有通知监听，也不会产生新规则 —— "
                         + "规则是手机上点「认这条」攒出来的。",
                    FontSize = 12,
                    LineBreakMode = LineBreakMode.WordWrap,
                    TextColor = Color.FromArgb("#8A8A8E"),
                    Margin = new Thickness(0, 8, 0, 0),
                });
                return;
            }

            int n = 0;
            foreach (var r in rules)
            {
                n++;
                _list.Children.Add(BuildRuleCard(r, n));
            }
        }

        private View BuildRuleCard(PaymentRule r, int n)
        {
            var box = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(12, 10) };

            box.Children.Add(new Label
            {
                Text = $"规则 {n} · {(r.Source == "alipay" ? "支付宝" : "微信")}"
                     + $" · {(r.Direction == 1 ? "收入" : "支出")}",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#2C2C2A"),
            });

            box.Children.Add(new Label
            {
                Text = r.Sample,
                FontSize = 11,
                MaxLines = 2,
                LineBreakMode = LineBreakMode.TailTruncation,
                TextColor = Color.FromArgb("#78766E"),
            });

            box.Children.Add(new Label
            {
                Text = $"取第 {r.AmountIndex + 1} 个金额 · {(r.Enabled ? "启用中" : "已停用")}",
                FontSize = 11,
                TextColor = r.Enabled ? Color.FromArgb("#3B6D11") : Color.FromArgb("#9A9891"),
            });

            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 8,
            };

            var sw = new Switch
            {
                IsToggled = r.Enabled,
                HorizontalOptions = LayoutOptions.Start,
            };
            // 只写配置、不重建列表：Toggled 里 Load() 会把自己重建掉，事件会打转
            sw.Toggled += (_, e) => PaymentRules.SetEnabled(r.Id, e.Value);
            row.Add(sw, 0);

            var del = new Button
            {
                Text = "删除",
                FontSize = 11,
                HeightRequest = 30,
                Padding = new Thickness(10, 0),
                CornerRadius = 8,
                BackgroundColor = Colors.Transparent,
                TextColor = Color.FromArgb("#A32D2D"),
            };
            var id = r.Id;
            del.Clicked += async (_, _) =>
            {
                bool yes = await DisplayAlert("删掉这条规则",
                    "以后这种文案又要重新点「认这条」。", "删除", "取消");
                if (!yes) return;
                PaymentRules.Delete(id);
                Load();
            };
            row.Add(del, 2);

            box.Children.Add(row);

            return new Border
            {
                Stroke = Color.FromArgb("#E3E0D8"),
                StrokeThickness = 1,
                BackgroundColor = Color.FromArgb("#FFFFFF"),
                Content = box,
            };
        }
    }
}
