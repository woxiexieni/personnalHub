
using PersonalHub.Client.common.Helper;
using PersonalHub.Client.common.SysSet;
using PropertyChanged;
namespace PersonalHub.Client.Controls;

/// <summary>
/// 加了PropertyChanged 这个属性，下面的每一个属性都默认 作用是：编译时自动给这个类插上 INotifyPropertyChanged 实现 + 在自动属性 set 里自动抛 PropertyChanged，不用手写样板代码，
/// </summary>
[AddINotifyPropertyChangedInterface]
public partial class About : ContentPage
{

    public SysConfigParam _sysConfigParam {  get; set; }

    public int  radioTest {  get; set; }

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