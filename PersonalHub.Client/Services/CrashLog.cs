using PersonalHub.Client.common.SysSet;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 最后一条「没人接住的异常」的收件夹。
    ///
    /// 干什么用：安卓上 `async void` 抛出的异常没有调用方能接，进程直接被系统杀掉 ——
    /// 界面上一个字都不留，用户只看到"一操作就闪退"。手机没连电脑的时候拿不到 logcat，
    /// 于是这里把最后一条未处理异常写进 Preferences，**下次启动时弹出来**，
    /// 用户截个图就能定位（这是我们唯一能自证的路径）。
    ///
    /// 它是临时诊断，不是产品功能：崩溃修完就该把它从 App 启动流程里摘掉。
    /// </summary>
    public static class CrashLog
    {
        private const string Key = SysConfigParam.Keys.LastCrash;
        private const int MaxChars = 900;

        /// <summary>记一条。任何异常都吞掉 —— 记录本身绝不能再引发一次崩溃。</summary>
        public static void Record(Exception? ex)
        {
            if (ex is null) return;

            try
            {
                string text = $"{DateTime.Now:MM-dd HH:mm:ss}  {ex.GetType().Name}: {ex.Message}\n"
                    + (ex.StackTrace ?? string.Empty);

                if (text.Length > MaxChars) text = text[..MaxChars];

                SysConfigParam.Set(Key, text);
            }
            catch
            {
                // 记不下来就算了，绝不能因为记录失败再崩一次
            }
        }

        /// <summary>看一眼上次崩了什么，不清掉（弹出来了再 Clear，弹不出来留给下次启动）。</summary>
        public static string? Peek()
        {
            try
            {
                string text = SysConfigParam.Get(Key, string.Empty);
                return string.IsNullOrEmpty(text) ? null : text;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>提示过了就清掉，不然每次开 App 都弹。</summary>
        public static void Clear()
        {
            try { SysConfigParam.Remove(Key); }
            catch { }
        }
    }
}
