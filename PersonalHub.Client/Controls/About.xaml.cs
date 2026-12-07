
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

        LangPicker.ItemsSource = Enum.GetValues<SysConfigParam.LanguageType>()
            .ToArray();
        LangPicker.SelectedItem = SysConfigParam.LanguageType.chinese;

        // 订阅放在赋值之后：避免构造时设 SelectedItem 就误触发回调
        LangPicker.SelectedItemChanged += OnLangChanged;

    }

    private void OnLangChanged(object? sender, EventArgs e)
    {
        if (LangPicker.SelectedItem is not SysConfigParam.LanguageType picked) return;

        languageExtention.instance.setCulture(typetoString(picked));

        // 如果你的 SysConfigParam 实例是长期保存的,顺手更新它
        _sysConfigParam.curLanguage = picked;
    }

    public static string typetoString(SysConfigParam.LanguageType type)
    {
        string str = string.Empty;
        switch (type)
        {
            case SysConfigParam.LanguageType.chinese:

                str = "zh-CN";
                break;
            case SysConfigParam.LanguageType.english:
                str = "en";
                break;
            default:
                break;
        }
        return str;
    }


}