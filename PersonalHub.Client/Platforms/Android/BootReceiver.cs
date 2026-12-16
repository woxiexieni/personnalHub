using Android.App;
using Android.Content;
using PersonalHub.Client.common.SysSet;

namespace PersonalHub.Client
{
    /// <summary>
    /// 开机 / 应用更新后把常驻服务拉回来（R15）。
    ///
    /// 「像微信那样不管它也在」靠的是三条互补的命，缺一条就会永久静默：
    ///   1. 前台服务 + START_STICKY —— 系统为了内存杀掉后会自己重启；
    ///   2. 本接收器（开机广播）—— 重启手机后没人拉起服务，只有这里能补；
    ///   3. MainActivity.OnResume —— 被 force-stop 之后系统不再重启粘性服务，
    ///      只能等用户重开 app 的那一下（此刻有可见 Activity，前台启动不受限）。
    ///
    /// 通知监听服务额外注册一个 15 分钟周期 JobScheduler 自检；
    /// 它不能突破强行停止/ROM 冻结，但能覆盖进程被系统回收后的常见静默断开。
    /// </summary>
    [BroadcastReceiver(Enabled = true, Exported = true)]
    [IntentFilter(new[]
    {
        Intent.ActionBootCompleted,
        Intent.ActionMyPackageReplaced,
        "android.intent.action.QUICKBOOT_POWERON",       // 部分国产 ROM 的快速开机
        "com.htc.intent.action.QUICKBOOT_POWERON",
    })]
    public class BootReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            try
            {
                // R26：覆盖安装（更新 app）后系统会解绑通知监听服务，但权限名单里
                // 包名还在 —— 界面看不出异常，通知却再也不进来。收到更新广播时
                // 主动请求重绑一次，用户以后更新完不用再手动关→开通知使用权。
                //
                // 必须放在下面时间片的两个提前返回之前：通知使用权和使用情况访问权限
                // 是两码事，只给了前者的人不该被后者的检查挡掉重绑。
                if (intent?.Action == Intent.ActionMyPackageReplaced)
                {
                    PaymentListenerHelper.EnsureConnected(force: true);
                }

                PaymentListenerWatchdogJobService.Schedule(context);

                // 用户主动关掉的总开关要尊重：关了就不拉起，不偷偷复活。
                if (!SysConfigParam.Get(SegmentEnabledKey, SysConfigParam.Defaults.SegmentEnabled)) return;

                // 没有「使用情况访问权限」时，服务起来也只能记个"亮屏/网络"，
                // 意义不大，反而白留一条通知。等用户下次打开 app 授权后再起。
                if (!SegmentServiceHelper.HasUsageAccess()) return;

                SegmentServiceHelper.EnsureStarted();
            }
            catch
            {
                // 开机广播里抛异常会被系统记成一次崩溃，可能影响之后的拉起，吞掉。
            }
        }

        /// <summary>与 BlockEntryPage 里的总开关同一个键，统一在 SysConfigParam.define 声明。</summary>
        internal const string SegmentEnabledKey = SysConfigParam.Keys.SegmentEnabled;
    }
}
