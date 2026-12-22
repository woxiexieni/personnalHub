
using System.Collections;
using System.Globalization;
using System.Linq;

namespace PersonalHub.Client.Controls;
/// <summary>
/// 自己搞的自定义控件，可以实现点击控件后，在控件这个地方直接显示一个列表。
/// </summary>

public partial class AnchoredPicker : ContentView
{
    //把字段注册到定义上的方法  IList+BindableProperty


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

    //等于wpf的DependencyProperty 属性
    /// <summary>
    /// 注册依赖属性，
    /// </summary>
    public static readonly BindableProperty ItemsSourceProperty =
    BindableProperty.Create(
        nameof(ItemsSource),//属性名字
        typeof(IList),//属性值类型
        typeof(AnchoredPicker), //属于那个控件
        null,
        propertyChanged: OnItemsSourceChanged);

    // ItemsSource 一被设置,直接喂给内部 CollectionView,不走 XAML 绑定
    // (模板/命名作用域那段绑定不稳,直接赋值最可靠)
    private static void OnItemsSourceChanged(BindableObject b, object oldV, object newV)
        => ((AnchoredPicker)b).List.ItemsSource = (IList)newV;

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
        if (e.CurrentSelection.FirstOrDefault() is not object picked) return;

        // 显式写回 SelectedItem,确保 Outside 订阅的 SelectedItemChanged 一定触发
        // (不依赖 TwoWay 回写的时序 —— 浮层一收起,CollectionView 的选中态可能被重置)
        if (!Equals(SelectedItem, picked))
            SelectedItem = picked;

        Popup.IsVisible = false;
    }

    public AnchoredPicker()
	{
		InitializeComponent();
	}

}
//继承IValueConverter的转换器
public sealed class EqualConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is object[] pair && pair.Length == 2 && Equals(pair[0], pair[1]);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}