using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace PersonalHub.Client.common.SysSet
{
    /// <summary>
    /// 系统配置中心（R31）：全项目所有落盘数据都经这里读写，键名与默认值集中在
    /// SysConfigParam.define.cs 声明。
    /// </summary>
    [Serializable]
    public partial class SysConfigParam :INotifyPropertyChanged
    {
        private LanguageType _curLanguage = Defaults.Language;

        private bool _autoRecordMoney = Defaults.AutoRecordMoney;


        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null)
             => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        /// <summary>
        /// 自动记账开关
        /// </summary>

        public bool IsAutoRecordMoneyOpen
        { 
            get => _autoRecordMoney;

            set
            {
                //设置值
                if(value == _autoRecordMoney) return;
                _autoRecordMoney = value;//改内存值
                //写盘
                Set(Keys.AutoRecordMoney,_autoRecordMoney);
               
                //通知
                OnPropertyChanged();
            }
            
            
          }
        public SysConfigParam()
        {
            _curLanguage = Get(Keys.SysConfig, Defaults.Language);
            _autoRecordMoney = Get(Keys.AutoRecordMoney, Defaults.AutoRecordMoney);
        }

        /// <summary>当前语言（磁盘真值）。赋值即落盘。</summary>
        public LanguageType curLanguage
        {
            get => _curLanguage;
            set
            {
                if (_curLanguage == value) return;
                _curLanguage = value;
                Set(Keys.SysConfig, _curLanguage);
            }
        }


        public static string ToCultureCode(LanguageType type) => type switch
        {
            LanguageType.english => "en",
            _ => "zh-CN",
        };

        public static T Get<T>(string key, T fallback)
        {
            try
            {
                return Preferences.Default.Get(key, fallback);
            }
            catch
            {
                return fallback;
            }
        }

        public static void Set<T>(string key, T value)
        {
            try
            {
                Preferences.Default.Set(key, value);
            }
            catch
            {

            }
        }


        public static void Remove(string key)
        {
            try
            {
                Preferences.Default.Remove(key);
            }
            catch
            {

            }
        }
    }
}
