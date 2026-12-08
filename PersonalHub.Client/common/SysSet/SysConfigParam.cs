using System;
using System.Text.Json;

namespace PersonalHub.Client.common.SysSet
{
    /// <summary>
    /// 系统配置中心（R31）：全项目所有落盘数据都经这里读写，键名与默认值集中在
    /// SysConfigParam.define.cs 声明。
    ///
    /// 设计要点：
    ///  - 统一门面 Get/Set：内部 try/catch，坏数据退回默认值、写失败不影响本次操作。
    ///    所有页面/服务不再直接调 Preferences.Default，磁盘访问只有这一个入口。
    ///  - 语言是唯一走"强类型属性"的配置：curLanguage 是磁盘真值，setter 自动落盘。
    ///  - 运行状态（番茄钟/同步/缓存）也走门面，但保持各自键与写入节奏，
    ///    不做全量 State 序列化 —— 番茄钟每秒写 13 键，全量序列化会拖慢主线程。
    /// </summary>
    [Serializable]
    public partial class SysConfigParam
    {
        private LanguageType _curLanguage = Defaults.Language;

        public SysConfigParam()
        {
            _curLanguage = Get(Keys.SysConfig, Defaults.Language);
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

        /// <summary>把枚举翻译成 ResourceManager 认的 culture code。</summary>
        public static string ToCultureCode(LanguageType type) => type switch
        {
            LanguageType.english => "en",
            _ => "zh-CN",
        };

        // ============================================================
        // 统一读写门面：所有落盘数据都走这里
        // ============================================================

        /// <summary>
        /// 读一个键。类型必须与写入时一致（Preferences 的泛型约束）。
        /// 读失败 / 键不存在 → 返回 fallback，不让坏数据把 App 带崩。
        /// </summary>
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

        /// <summary>写一个键。写失败只影响"下次记不记得住"，不影响本次操作。</summary>
        public static void Set<T>(string key, T value)
        {
            try
            {
                Preferences.Default.Set(key, value);
            }
            catch
            {
                // 静默吞掉：磁盘满 / 偏好损坏不该让当前界面卡住
            }
        }

        /// <summary>删一个键（设置项重置用）。</summary>
        public static void Remove(string key)
        {
            try
            {
                Preferences.Default.Remove(key);
            }
            catch
            {
                // 同上
            }
        }
    }
}
