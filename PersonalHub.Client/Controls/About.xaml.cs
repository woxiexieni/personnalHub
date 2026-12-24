using PersonalHub.Client.common.Helper;
using PersonalHub.Client.common.SysSet;
using PersonalHub.Client.ViewModels;
namespace PersonalHub.Client.Controls;

public partial class About : ContentPage
{
    private readonly SysConfigParam _sysConfigParam;

    public About(SysConfigParam sysConfigParam)
    {
        _sysConfigParam = sysConfigParam;
        InitializeComponent();

        // 界面不再直接拿配置对象当数据源，改由 ViewModel 接线
        BindingContext = new AboutViewModel(sysConfigParam);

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

        // 一处写配置（落盘），一处切语言（干活）；翻译函数归 languageExtention
        _sysConfigParam.curLanguage = picked;
        languageExtention.instance.setCulture(languageExtention.ToCultureCode(picked));
    }
}
