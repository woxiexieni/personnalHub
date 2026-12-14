
using PersonalHub.Client.common.Helper;
using PersonalHub.Client.common.SysSet;
using System.Linq;


namespace PersonalHub.Client.Controls;


public partial class About : ContentPage
{

    public SysConfigParam _sysConfigParam;




    public About(SysConfigParam sysConfigParam)
	{
        _sysConfigParam = sysConfigParam;
		InitializeComponent();

        //绑定上下文
        BindingContext = _sysConfigParam;

        LangPicker.ItemsSource = Enum.GetValues<SysConfigParam.LanguageType>()
            .ToArray();
        // 下拉显示的是持久化的配置值（而不是写死 chinese），进页面就是上次选的语言
        LangPicker.SelectedItem = _sysConfigParam.curLanguage;

        // 订阅放在赋值之后：避免构造时设 SelectedItem 就误触发回调
        LangPicker.SelectedItemChanged += OnLangChanged;

    }

    private void OnLangChanged(object? sender, EventArgs e)
    {
        if (LangPicker.SelectedItem is not SysConfigParam.LanguageType picked) return;

        // 一处写配置（setter 自动落盘），一处处渲染，两边用同一个转换函数
        _sysConfigParam.curLanguage = picked;
        languageExtention.instance.setCulture(SysConfigParam.ToCultureCode(picked));
    }


}