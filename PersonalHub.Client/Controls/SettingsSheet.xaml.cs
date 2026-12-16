using PersonalHub.Client.common.Helper;
using PersonalHub.Client.common.SysSet;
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
        private readonly SysConfigParam _sysConfig;

        public static async Task ShowAsync(
            LocalRecordStore<LocalPendingSegment>? segments = null,
            PieceSettings? pieces = null,
            SysConfigParam? sysConfig = null)
        {
            if (_open) return;
            _open = true;
            try
            {
                // config 由调用方（DI 单例）传进来；万一没传就 new 一个兜底，
                // 保证老调用点不会崩，但那种情况下语言不会持久化。
                await Shell.Current.Navigation.PushModalAsync(
                    new SettingsSheet(segments, pieces, sysConfig ?? new SysConfigParam()), true);
            }
            catch
            {
                _open = false;
            }
        }

        private SettingsSheet(LocalRecordStore<LocalPendingSegment>? segments, PieceSettings? pieces, SysConfigParam sysConfig)
        {
            InitializeComponent();

            _segments = segments;
            _pieces = pieces;
            _sysConfig = sysConfig;
            BindingContext = languageExtention.instance;
        }

        private async void OnOutsideTapped(object? sender, EventArgs e) => await CloseAsync();

        private async void OnCloseClicked(object? sender, EventArgs e) => await CloseAsync();

        private async void OnTimelineClicked(object? sender, EventArgs e) => await OpenTimelineAsync();

        private async void OnRulesClicked(object? sender, EventArgs e)
            => await Shell.Current.Navigation.PushAsync(new PaymentRulesPage(), true);


        private async void OnAboutClicked(object? sender, EventArgs e)
        {
            await Shell.Current.Navigation.PushAsync(new About(_sysConfig),true);
        } 


        private async Task OpenTimelineAsync()
        {
            var page = new TimelineSettingsPage(_segments, _pieces);
            await Shell.Current.Navigation.PushAsync(page, true);
        }

        // 硬件返回键关掉 modal 时不走 CloseAsync，_open 会永久卡 true，
        // 之后所有设置按钮点击都被 `if (_open) return` 静默吞掉 —— 表现就是"点了没效果"。
        protected override bool OnBackButtonPressed()
        {
            _ = CloseAsync();
            return true;
        }

        // 手势/系统关闭等任何绕过 CloseAsync 的路径都在这里兜底复位。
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
