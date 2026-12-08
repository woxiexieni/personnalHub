using PersonalHub.Client.Services;
using PersonalHub.Client.common.Helper;
using PersonalHub.Client.common.SysSet;

namespace PersonalHub.Client
{
    public partial class App : Application
    {
        private readonly StartupRestoreService _startupRestore;

        public App(StartupRestoreService startupRestore, SysConfigParam sysConfig)
        {
            InitializeComponent();

            _startupRestore = startupRestore;

            // 启动时把配置里的语言灌进运行时单例：config 是磁盘真值，
            // languageExtention 只管渲染，两处在这里对齐一次。
            languageExtention.instance.setCulture(SysConfigParam.ToCultureCode(sysConfig.curLanguage));

            MainPage = new AppShell();
        }

        protected override void OnStart()
        {
            base.OnStart();

            // 本机一条数据都没有（新装 / 重装 / 换机）时，自己从服务端补一次。
            // 不阻塞启动、失败静默、整台设备只跑一次 —— 详见 StartupRestoreService。
            _ = _startupRestore.TryAsync();

            _ = ShowLastCrashAsync();
        }

        /// <summary>
        /// 上次如果是"闪退"死的，把最后一条异常摊出来。
        ///
        /// 安卓上 async void 的异常没人接 → 进程被杀 → 界面不留任何痕迹。
        /// 手机没连电脑时拿不到 logcat，这一下就是我们唯一能看到堆栈的地方。
        /// **临时诊断**：崩溃修完就删掉这段（和 MauiProgram 里的两行订阅一起）。
        /// </summary>
        private static async Task ShowLastCrashAsync()
        {
            string? crash = CrashLog.Peek();
            if (crash is null) return;

            // 等 Shell 把第一页挂上来：太早弹没有宿主页面，DisplayAlert 会被静默丢掉
            await Task.Delay(1200);

            try
            {
                var page = Shell.Current?.CurrentPage;
                if (page is null) return;      // 没弹出来就先留着，下次启动还有机会

                await page.DisplayAlert("上次崩溃了（临时诊断）", crash, "知道了");
                CrashLog.Clear();
            }
            catch
            {
                // 弹不出来就算了，绝不能因为弹窗再崩一次
            }
        }
    }
}
