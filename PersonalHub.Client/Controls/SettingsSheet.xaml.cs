using PersonalHub.Client.common.Helper;
using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls
{
    /// <summary>
    /// 底部滑出的设置面板（R27，R30 起 UI 搬进 SettingsSheet.xaml）。
    ///
    /// 这里只留逻辑：PushModal/PopModal 的生命周期、三个入口的跳转、
    /// 语言切换。布局、颜色、绑定都写在 XAML 里 —— 改样式不用碰 C#。
    ///
    /// BindingContext = languageExtention.instance，XAML 里的
    /// {Binding culture.Name} 就从这个单例取当前语言。
    /// </summary>
    public sealed partial class SettingsSheet : ContentPage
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
            InitializeComponent();

            _segments = segments;
            _pieces = pieces;
            BindingContext = languageExtention.instance;
        }

        private async void OnOutsideTapped(object? sender, EventArgs e) => await CloseAsync();

        private async void OnCloseClicked(object? sender, EventArgs e) => await CloseAsync();

        private async void OnTimelineClicked(object? sender, EventArgs e) => await OpenTimelineAsync();

        private async void OnRulesClicked(object? sender, EventArgs e)
            => await Shell.Current.Navigation.PushAsync(new PaymentRulesPage(), true);


        private async void OnAboutClicked(object? sender, EventArgs e)
        {
            await Shell.Current.Navigation.PushAsync(new About(),true);
        } 

        /// <summary>
        /// 语言切换：改单例的 culture + 线程 CurrentUICulture，两个通知各自负责：
        ///   "Item[]"   → XAML / code-behind 里的 {Binding [key]} 索引器绑定重取
        ///   "culture"  → 面板上那个 {Binding culture.Name} 按钮文字刷新
        /// </summary>
        private async void OnAbout11Clicked(object? sender, EventArgs e)
        {
            string pick = await DisplayActionSheet(
                "语言 / Language", "取消", null, "简体中文 (zh-CN)", "English (en)");
            if (pick == "取消") return;

            string code = pick.StartsWith("English", StringComparison.Ordinal) ? "en" : "zh-CN";
            languageExtention.instance.setCulture(code);
        }

        private async Task OpenTimelineAsync()
        {
            var page = new TimelineSettingsPage(_segments, _pieces);
            await Shell.Current.Navigation.PushAsync(page, true);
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
