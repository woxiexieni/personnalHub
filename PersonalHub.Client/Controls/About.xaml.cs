
using PersonalHub.Client.common.Helper;
using PersonalHub.Client.common.SysSet;


namespace PersonalHub.Client.Controls;


public partial class About : ContentPage
{
	public About()
	{
		InitializeComponent();
        LanguagePicker.SelectedIndex =
        languageExtention.instance.culture.Name.StartsWith("en") ? 1 : 0;

    }

    private void OnLanguagePicked(object? sender, EventArgs e)
    {
        var picker = (Picker)sender!;
        if (picker.SelectedIndex < 0) return;  

      
        string code = picker.SelectedIndex == 1 ? "en" : "zh-CN";
        languageExtention.instance.setCulture(code);
    }
}