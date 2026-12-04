
using System.Collections;
using System.Globalization;

namespace PersonalHub.Client.Controls;

public partial class AnchoredPicker : ContentView
{
    //把字段注册到定义上的方法  IList+BindableProperty
    //思考为什么这么写呀！


    public IList ItemsSource
    {
        get => (IList)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public object SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public static readonly BindableProperty ItemsSourceProperty =
    BindableProperty.Create(
        nameof(ItemsSource), typeof(IList), typeof(AnchoredPicker), null);

    public static readonly BindableProperty SelectedItemProperty =
     BindableProperty.Create(
         nameof(SelectedItem), typeof(object), typeof(AnchoredPicker), null,
         BindingMode.TwoWay,
         propertyChanged: ClickChange);


    // 像 Picker 的 SelectedIndexChanged：选中变化通知外面
    public event EventHandler? SelectedItemChanged;

    private static void ClickChange(BindableObject b, object oldV, object newV)
           => ((AnchoredPicker)b).SelectedItemChanged?.Invoke(b, EventArgs.Empty);


    // 
    private void OnTriggerTapped(object sender, TappedEventArgs e)
        => Popup.IsVisible = !Popup.IsVisible;


    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.Count > 0)
            Popup.IsVisible = false;
    }

    public AnchoredPicker()
	{
		InitializeComponent();
	}

  

}
public sealed class EqualConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is object[] pair && pair.Length == 2 && Equals(pair[0], pair[1]);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}