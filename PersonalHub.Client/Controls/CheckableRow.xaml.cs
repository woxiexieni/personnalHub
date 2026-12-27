namespace PersonalHub.Client.Controls;

/// <summary>
/// 自定义控件：一个文本一个显示框
/// </summary>
public partial class CheckableRow : ContentView
{
    /// <summary>
    /// 显示文本
    /// </summary>
  public string Text
    {
        get => (String)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(CheckableRow), "");

    public bool IsSelected
    {
        get =>(bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty,value);
    }

    public static readonly BindableProperty IsSelectedProperty = BindableProperty.Create(nameof(IsSelected), typeof(bool), typeof(CheckableRow), false);

    public CheckableRow()
    {
        InitializeComponent();
    }
}