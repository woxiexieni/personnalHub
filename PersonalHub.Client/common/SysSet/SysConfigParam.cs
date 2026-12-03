
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PersonalHub.Client.common.SysSet
{
    //对应系统设置视图
    [Serializable]
    public partial class SysConfigParam
    {
        public SysConfigParam.LanguageType curLanguage = SysConfigParam.LanguageType.chinese;


    }
}
