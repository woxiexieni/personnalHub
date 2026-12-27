using CommunityToolkit.Mvvm.ComponentModel;
using PersonalHub.Client.common.Helper;
using PersonalHub.Client.common.SysSet;

namespace PersonalHub.Client.ViewModels
{
    /// <summary>
    /// About 页的 ViewModel（接线层）：
    /// 持有配置对象、暴露界面要绑的属性，并在 radioTest 变化时调用 ThemeManager 切主题。
    /// 对应公司项目 ViewModels/ 下的那些 *ViewModel.cs。
    /// </summary>
    public partial class AboutViewModel : ObservableObject
    {
        private readonly SysConfigParam _sysConfigParam;

        public AboutViewModel(SysConfigParam sysConfigParam)
        {
            _sysConfigParam = sysConfigParam;
        }

        // 初始 0 = 三个单选都不选；点任意一个才会变化、触发 setter
        private int _radioTest = 0;
        public int radioTest
        {
            get => _radioTest;
            set
            {
                // SetProperty：改值 + 发通知一次搞定（ObservableObject 自带）
                if (!SetProperty(ref _radioTest, value)) return;
                ThemeManager.ApplyTheme(value);   // 这就是"字段修改触发的改变函数"
            }
        }

        /// <summary>转发到配置对象：Switch 双向绑定，写入即落盘，配置类不用发通知。</summary>
        public bool IsAutoRecordMoneyOpen
        {
            get => _sysConfigParam.IsAutoRecordMoneyOpen;
            set => _sysConfigParam.IsAutoRecordMoneyOpen = value;
        }

        private int _IsSelected = 0;

        public int IsSelected
        {
            get { return _IsSelected; }
            set { _IsSelected = value; }
        }

    }
}
