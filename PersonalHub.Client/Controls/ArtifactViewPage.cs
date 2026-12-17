using Microsoft.Maui.Controls.Shapes;

namespace PersonalHub.Client.Controls
{
    /// <summary>看图片成果：全屏看，下面挂说明。跟"留成果"是两件事，别混在一个页面里。</summary>
    public sealed class ArtifactViewPage : ContentPage
    {
        private ArtifactViewPage(byte[] jpeg, string note)
        {
            BackgroundColor = Color.FromArgb("#F7F6F2");

            var image = new Image
            {
                Aspect = Aspect.AspectFit,
                VerticalOptions = LayoutOptions.Center,
                Source = ImageSource.FromStream(() => new MemoryStream(jpeg)),
            };

            var body = new VerticalStackLayout { Spacing = 12, Padding = 16 };
            body.Children.Add(new Label
            {
                Text = "成果图片",
                FontSize = 16,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#2C2C2A"),
            });
            body.Children.Add(image);
            if (!string.IsNullOrWhiteSpace(note))
            {
                body.Children.Add(new Label
                {
                    Text = note,
                    FontSize = 13,
                    TextColor = Color.FromArgb("#2C2C2A"),
                    LineBreakMode = LineBreakMode.WordWrap,
                });
            }

            var close = new Button
            {
                Text = "关闭",
                FontSize = 14,
                HeightRequest = 42,
                CornerRadius = 14,
                BackgroundColor = Color.FromArgb("#185FA5"),
                TextColor = Colors.White,
                Margin = new Thickness(0, 10, 0, 0),
            };
            close.Clicked += async (_, _) => await CloseAsync();
            body.Children.Add(close);

            Content = new ScrollView { Content = body };
        }

        public static async Task ShowAsync(byte[] jpeg, string note)
        {
            await Shell.Current.Navigation.PushModalAsync(new ArtifactViewPage(jpeg, note), true);
        }

        protected override bool OnBackButtonPressed()
        {
            _ = CloseAsync();
            return true;
        }

        private async Task CloseAsync()
        {
            try { await Shell.Current.Navigation.PopModalAsync(true); }
            catch { }
        }
    }
}
