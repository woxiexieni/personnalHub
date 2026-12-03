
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

        

        /// <summary>切换语言：改选中 culture + 同步线程 CurrentUICulture + 通知所有 [key] 绑定重取。</summary>
        public void setCulture(string culture)
        {
            _culturesCulture = new CultureInfo(culture);

            // 别的资源查找路径（比如 DateTime/数字格式化、其它 ResourceManager）读的是
            // CurrentUICulture，这里一起设，免得界面两套语言混着显示。
            CultureInfo.CurrentUICulture = _culturesCulture;

            // WPF 的写法：索引器绑定靠 "Item[]" 这个属性名收到通知后重取
            OnNotifyValueChanged("Item[]");
            // 另有 {Binding culture.Name} 绑在设置面板的语言按钮上，
            // 它的 Path 首段是 culture → 得单独通知这一个属性名才会刷新。
            OnNotifyValueChanged(nameof(culture));
        }
        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnNotifyValueChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

