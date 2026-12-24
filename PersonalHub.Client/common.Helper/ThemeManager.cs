using Microsoft.Maui.Graphics;

namespace PersonalHub.Client.common.Helper
{
    /// <summary>
    /// 主题管理（干活层）：专职改全局资源字典里的颜色，
    /// 界面上用 {DynamicResource} 订阅的控件会自动刷新。
    /// 对应公司项目的 WpfControl/Helpers/ThemeManager.cs。
    /// </summary>
    public static class ThemeManager
    {
        public static void ApplyTheme(int theme)
        {
            var current = Application.Current;
            if (current is null) return;

            current.Resources["Primary"] = theme switch
            {
                1 => Colors.Red,
                2 => Colors.Green,
                3 => Colors.Blue,
                _ => Colors.Purple,
            };
        }
    }
}
