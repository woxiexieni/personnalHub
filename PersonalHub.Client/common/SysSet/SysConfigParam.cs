using System;
using System.Text.Json;

namespace PersonalHub.Client.common.SysSet
{
    /// <summary>
    /// 系统配置中心（R31）：全项目所有落盘数据都经这里读写，键名与默认值集中在
    /// SysConfigParam.define.cs 声明。
    /// 只负责"存值 + 落盘"，不碰界面、不发通知、不做语言/主题切换动作。
    /// </summary>
    [Serializable]
    public partial class SysConfigParam
    {
        private LanguageType _curLanguage = Defaults.Language;

        private bool _autoRecordMoney = Defaults.AutoRecordMoney;

        /// <summary>
        /// 自动记账开关
        /// </summary>
        public bool IsAutoRecordMoneyOpen
        {
            get => _autoRecordMoney;

            set
            {
                if (value == _autoRecordMoney) return;
                _autoRecordMoney = value;//改内存值
                Set(Keys.AutoRecordMoney, _autoRecordMoney);//写盘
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
