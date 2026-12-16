using PersonalHub.Client.Services;

namespace PersonalHub.Client.Controls;

/// <summary>
/// 自动记账监听状态卡（配套 PaymentListenerStatusView.xaml）。
///
/// 只做一件事：把"服务到底连没连上"讲真话。
/// 三种状态：
///   1) 未授权（IsListening=false）  → 灰点，「去开启」跳系统设置页
///   2) 假开（权限开着但没连上）     → 红点，「去修复」跳系统设置页并提示关→开一次
///   3) 已连接                       → 绿点，「重新检查」主动请求一次重绑
///
/// 为什么假开不能只靠代码重连：NotificationListenerService 是系统绑定型服务，
/// 第三方 app 没有 startService 的权利，唯一的主动手段 RequestRebind 在国产 ROM 上
/// 常常被忽略。真正 100% 有效的只有用户去设置里把开关关一次再开一次。
/// 所以控件在假开状态下明确把这句话说出来，而不是显示"正在自动重连"这种假动作。
///
/// 平台处理：Android 专属的 PaymentListenerHelper 用 #if ANDROID 包起来，
/// Windows 目标下整段逻辑编译为空，只显示一行说明（控件本身照常渲染）。
/// </summary>
public partial class PaymentListenerStatusView : ContentView
{
#if ANDROID
    private enum StatusKind { NotGranted, Stale, Connected }

    private StatusKind _kind = StatusKind.NotGranted;
#endif

    public PaymentListenerStatusView()
    {
        InitializeComponent();
#if !ANDROID
        TitleLabel.Text = "自动记账监听（仅 Android 可用）";
        DetailLabel.Text = "通知监听服务是 Android 独有的，Windows 端不采集支付通知。";
        HeartbeatLabel.Text = string.Empty;
        ActionBtn.IsVisible = false;
#endif
    }

    /// <summary>
    /// 刷新状态。页面每次 OnAppearing、以及收到新通知时调用。
    /// 读取的都是进程内标记（权限名单 + ServiceConnected + 心跳时间），零 IO。
    /// </summary>
    public void Refresh()
    {
#if ANDROID
        bool listening = PaymentListenerHelper.IsListening();
        bool connected = listening && PaymentListenerHelper.ServiceConnected;

        if (!listening)
        {
            _kind = StatusKind.NotGranted;
            Paint("#8A8A8E", "自动记账未开启",
                "开启后，支付宝/微信的支付通知会自动抓成待确认流水，金额不用手输。",
                "去开启");
        }
        else if (!connected)
        {
            // 假开：权限名单里有包名，但系统没把服务连上。
            // 这是"停了"的真正形态 —— code-behind 以前显示"正在自动重连"是假象。
            _kind = StatusKind.Stale;
            Paint("#A32D2D", "监听已掉线",
                "通知使用权开着，但系统把监听掐了。请到设置页把这个开关关闭再打开一次，才会真正重连。",
                "去修复");
        }
        else
        {
            _kind = StatusKind.Connected;
            Paint("#3B6D11", "监听中",
                "支付通知会自动进入待确认流水。",
                "重新检查");
        }

        // 心跳时间：任意通知证明服务在收；钱包通知证明抓的路径没断
        long lastAny = PaymentCapture.LastNotificationAt;
        long lastWallet = PaymentCapture.LastWalletNotificationAt;
        string any = lastAny > 0
            ? Period.ToLocalTime(lastAny).ToString("MM-dd HH:mm")
            : "进程启动后还没观测到";
        string wallet = lastWallet > 0
            ? Period.ToLocalTime(lastWallet).ToString("MM-dd HH:mm")
            : "还没有";
        HeartbeatLabel.Text = $"最近通知：{any} · 钱包通知：{wallet}";
#endif
    }

    private void Paint(string dotColor, string title, string detail, string actionText)
    {
        DotLabel.TextColor = Color.FromArgb(dotColor);
        TitleLabel.Text = title;
        DetailLabel.Text = detail;
        ActionBtn.Text = actionText;
    }

    private void OnActionClicked(object sender, EventArgs e)
    {
#if ANDROID
        switch (_kind)
        {
            case StatusKind.NotGranted:
                // 没授权：跳系统设置页让用户打开
                PaymentListenerHelper.OpenListenerSettings();
                break;

            case StatusKind.Stale:
                // 假开：也跳设置页，但真正要用户做的是"关→开一次"。
                // 先请求一次重绑（有些 ROM 上有效），再跳过去。
                PaymentListenerHelper.EnsureConnected(force: true);
                PaymentListenerHelper.OpenListenerSettings();
                break;

            case StatusKind.Connected:
                // 已连接：主动请求一次重绑，然后原地刷新
                PaymentListenerHelper.EnsureConnected(force: true);
                Refresh();
                break;
        }
#endif
    }
}
