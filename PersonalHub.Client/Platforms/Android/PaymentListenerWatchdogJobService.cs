using Android.App;
using Android.App.Job;
using Android.Content;

namespace PersonalHub.Client
{
    /// <summary>
    /// 自动记账监听服务的周期自检。系统绑定型 NotificationListenerService
    /// 被回收后不会保证自动回来；这个 JobService 只负责定期把 App 进程叫起来，
    /// 用真实连接状态判断是否需要 RequestRebind。
    /// </summary>
    [Service(
        Name = "com.personalhub.client.PaymentListenerWatchdogJob",
        Permission = "android.permission.BIND_JOB_SERVICE",
        Exported = false,
        Enabled = true)]
    public sealed class PaymentListenerWatchdogJobService : JobService
    {
        private const int JobId = 71021;
        private const long PeriodMs = 15 * 60_000L;

        /// <summary>注册 / 更新周期任务。重复调用是幂等的。</summary>
        public static void Schedule(Context? context = null)
        {
            try
            {
                context ??= global::Android.App.Application.Context;
                var scheduler = context.GetSystemService(Context.JobSchedulerService) as JobScheduler;
                if (scheduler is null) return;

                var component = new ComponentName(
                    context,
                    Java.Lang.Class.FromType(typeof(PaymentListenerWatchdogJobService)));

                var builder = new JobInfo.Builder(JobId, component);
                builder.SetPersisted(true);
                var job = builder.SetPeriodic(PeriodMs)?.Build();
                if (job is not null) scheduler.Schedule(job);
            }
            catch
            {
                // 某些 ROM 会拒绝周期任务；页面按钮和前台服务自检仍然可用。
            }
        }

        public override bool OnStartJob(JobParameters? jobParams)
        {
            try { PaymentListenerHelper.EnsureConnected(); } catch { }
            if (jobParams is not null) JobFinished(jobParams, false);
            return false;
        }

        public override bool OnStopJob(JobParameters? jobParams)
        {
            // 系统中断了本次执行：让系统按周期继续下一次。
            return true;
        }
    }
}
