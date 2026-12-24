
using Microsoft.Maui.Controls.Xaml;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using PersonalHub.Client.common.SysSet;


namespace PersonalHub.Client.common.Helper
{
    //继承INotifyPropertyChanged接口   实现切换语言页面实时刷新。
    public class languageExtention : INotifyPropertyChanged
    {
        //支持多线程访问
        public static languageExtention instance { get; } = new languageExtention();

        private readonly ResourceManager _resourceManager =
            new ResourceManager("PersonalHub.Client.common.Resource.Resource", typeof(languageExtention).Assembly);

        private CultureInfo _culturesCulture = new CultureInfo("zh-CN");
        public CultureInfo culture => _culturesCulture;

        public string Key { get; set; }

        //索引器
        public string this[string Key]
        {
            get
            {
                if (string.IsNullOrEmpty(Key))
                    return string.Empty;
                // 显式传当前选中的 culture：不传的话 ResourceManager 读的是
                // 线程级 CultureInfo.CurrentUICulture，setCulture 改的字段就不生效。
                var value = _resourceManager.GetString(Key, _culturesCulture);
                return value ?? string.Empty;
            }
        
        
        }

        

        /// <summary>把语言枚举翻译成 CultureCode（从 SysConfigParam 搬来，翻译动作归语言_helper）。</summary>
        public static string ToCultureCode(SysConfigParam.LanguageType type) => type switch
        {
            SysConfigParam.LanguageType.english => "en",
            _ => "zh-CN",
        };

        /// <summary>切换语言：改选中 culture + 同步线程 CurrentUICulture + 通知所有 [key] 绑定重取。</summary>
        public void setCulture(string culture)
        {
            _culturesCulture = new CultureInfo(culture);

            // 别的资源查找路径（比如 DateTime/数字格式化、其它 ResourceManager）读的是
            // CurrentUICulture，这里一起设，免得界面两套语言混着显示。
            CultureInfo.CurrentUICulture = _culturesCulture;

            //之前是 OnNotifyValueChanged("Item[]");不能实现同步
            OnNotifyValueChanged(null);
            // culture.Name 的绑定也一并刷新（null 其实已覆盖，保留无妨）
            OnNotifyValueChanged(nameof(culture));
        }
        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnNotifyValueChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

