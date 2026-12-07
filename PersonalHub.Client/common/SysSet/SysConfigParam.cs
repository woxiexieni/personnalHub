
using System;
using System.Text.Json;

namespace PersonalHub.Client.common.SysSet
{
    //对应系统设置视图
    [Serializable]
    public partial class SysConfigParam
    {
        public SysConfigParam.LanguageType curLanguage = SysConfigParam.LanguageType.chinese;

        


    }
}
