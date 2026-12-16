using Android.Content;
using Android.Provider;
using Android.Service.Notification;

namespace PersonalHub.Client
{
    /// <summary>
    /// 通知使用权的检查与跳转（R12）。
    ///
    /// 这项权限没有运行时弹窗，只能把用户领到系统设置页里手动打开；
    /// 装完 app 后也必须进过一次 app 服务才会被系统重新绑定。
    /// </summary>
    public static class PaymentListenerHelper
    {
        private const long RebindThrottleMs = 60_000L;
        private static long _lastRebindRequestAt;

        /// <summary>
        /// 系统是否已经把监听服务连上（真正的连接状态，不是"权限名单里有没有包名"）。
        /// 由服务的 OnListenerConnected / OnListenerDisconnected 维护 —— 假开的关键就在这：
        /// 权限字符串还在，但服务被解绑后不会再连上，这个标记会留在 false。
        /// </summary>
        public static volatile bool ServiceConnected;

        /// <summary>本 app 是否已被授予「通知使用权」。</summary>
        public static bool IsListening()
        {
            try
            {
                var context = global::Android.App.Application.Context;
                string? enabled = Settings.Secure.GetString(
                    context.ContentResolver, "enabled_notification_listeners");

                if (string.IsNullOrEmpty(enabled)) return false;
                return enabled.Contains(context.PackageName ?? string.Empty,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 请求系统重新绑定监听服务（R26）。
        ///
        /// 为什么必须有：覆盖安装（更新 app）时系统会解绑 NotificationListenerService，
        /// 但"通知使用权"名单里的包名还在 —— IsListening() 照样返回 true，
        /// 界面看不出任何问题，通知却再也不进来。只有关→开权限或 RequestRebind
        /// 才会让系统真正重绑。这里在 app 更新广播 / OnResume / 排查卡按钮三处调用，
        /// 用户以后更新完不用再手动关→开。
        ///
        /// API 24+ 才有这个方法（本项目最低 21），低版本直接跳过 —— 低版本上
        /// 覆盖安装后的绑定行为不同，且用户量可以忽略。绝不抛异常。
        /// </summary>
        public static bool RequestRebind(bool force = true)
        {
            try
            {
                if (!OperatingSystem.IsAndroidVersionAtLeast(24)) return false;

                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (!force)
                {
                    long last = System.Threading.Interlocked.Read(ref _lastRebindRequestAt);
                    if (now - last < RebindThrottleMs) return false;
                }

                System.Threading.Interlocked.Exchange(ref _lastRebindRequestAt, now);

                var context = global::Android.App.Application.Context;
                var component = new ComponentName(context, Java.Lang.Class.FromType(
                    typeof(PaymentNotificationListenerService)));
                NotificationListenerService.RequestRebind(component);
                return true;
            }
            catch
            {
                // 重绑失败不致命：最坏退回现状（用户手动关→开权限）。
                return false;
            }
        }

        /// <summary>
        /// 自动重绑入口：权限没开就不碰；已经连着就返回；断开时按节流重绑。
        /// 页面手动按钮传 force=true，周期任务和前台服务用默认节流。
        /// </summary>
        public static bool EnsureConnected(bool force = false)
        {
            if (!IsListening()) return false;
            if (ServiceConnected) return true;
            return RequestRebind(force);
        }

        /// <summary>跳到系统的「通知使用权」设置页。</summary>
        public static void OpenListenerSettings()
        {
            // 用常量而不是 Settings.ActionNotificationListenerSettings：
            // 后者被标注为 API 22+，会触发 CA1416 警告；常量字符串 API 19 起就存在，全版本通用。
            var intent = new Intent("android.settings.ACTION_NOTIFICATION_LISTENER_SETTINGS");
            intent.AddFlags(ActivityFlags.NewTask);
            global::Android.App.Application.Context.StartActivity(intent);
        }
    }
}
