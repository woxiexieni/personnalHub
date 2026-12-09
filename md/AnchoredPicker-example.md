# AnchoredPicker 自定义控件示例（照着抄，抄完自己理解）

目标：做一个像 `<Picker/>` 一样在 XAML 里声明的控件。点一下展开选项列表，选中项打 ✓，选完收起。控件本身不认识"语言"，谁用它谁决定选中后干什么。

一共三个文件。前两个是控件本体，第三个是调用方。

---

## 文件 1：控件界面

放到 `PersonalHub.Client/Controls/AnchoredPicker.xaml`（新建文件）

```xml
<?xml version="1.0" encoding="utf-8" ?>
<ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
             xmlns:ctrl="clr-namespace:PersonalHub.Client.Controls"
             x:Class="PersonalHub.Client.Controls.AnchoredPicker"
             x:Name="Root">

    <ContentView.Resources>
        <ctrl:EqualConverter x:Key="Eq" />
    </ContentView.Resources>

    <!-- 两层：第 0 行是触发器（一直在），第 1 行是浮层（点了才出现） -->
    <Grid RowDefinitions="Auto,Auto" RowSpacing="4">

        <!-- 第一层：触发器 -->
        <Border Grid.Row="0"
                BackgroundColor="#FFFFFF"
                Stroke="#E5E5E0"
                StrokeThickness="1"
                Padding="14,10">
            <Border.StrokeShape>
                <RoundRectangle CornerRadius="10" />
            </Border.StrokeShape>
            <Border.GestureRecognizers>
                <TapGestureRecognizer Tapped="OnTriggerTapped" />
            </Border.GestureRecognizers>
            <Grid ColumnDefinitions="*,Auto">
                <Label Grid.Column="0"
                       Text="{Binding SelectedItem, Source={x:Reference Root}}"
                       TextColor="#2C2C2A" FontSize="14"
                       VerticalOptions="Center" />
                <Label Grid.Column="1" Text="▾"
                       TextColor="#8A8A8E" FontSize="14"
                       VerticalOptions="Center" />
            </Grid>
        </Border>

        <!-- 第二层：浮层 -->
        <Border x:Name="Popup" Grid.Row="1"
                IsVisible="False"
                BackgroundColor="#FAFAF8"
                Stroke="#E5E5E0"
                StrokeThickness="1"
                Padding="6">
            <Border.StrokeShape>
                <RoundRectangle CornerRadius="10" />
            </Border.StrokeShape>

            <CollectionView x:Name="List"
                            ItemsSource="{Binding ItemsSource, Source={x:Reference Root}}"
                            SelectedItem="{Binding SelectedItem, Source={x:Reference Root}, Mode=TwoWay}"
                            SelectionMode="Single"
                            SelectionChanged="OnSelectionChanged"
                            HeightRequest="120">
                <CollectionView.ItemTemplate>
                    <DataTemplate>
                        <Grid ColumnDefinitions="*,Auto" Padding="12,10">
                            <Label Grid.Column="0" Text="{Binding .}"
                                   TextColor="#2C2C2A" FontSize="14"
                                   VerticalOptions="Center" />
                            <Label Grid.Column="1" Text="✓"
                                   TextColor="#4CAF50" FontSize="14"
                                   VerticalOptions="Center">
                                <Label.IsVisible>
                                    <MultiBinding Converter="{StaticResource Eq}">
                                        <Binding Path="." />
                                        <Binding Path="SelectedItem" Source="{x:Reference Root}" />
                                    </MultiBinding>
                                </Label.IsVisible>
                            </Label>
                        </Grid>
                    </DataTemplate>
                </CollectionView.ItemTemplate>
            </CollectionView>
        </Border>
    </Grid>
</ContentView>
```

---

## 文件 2：控件逻辑

放到 `PersonalHub.Client/Controls/AnchoredPicker.xaml.cs`（新建文件，partial 跟 XAML 同类名）

```csharp
using System.Collections;
using System.Globalization;
using Microsoft.Maui.Controls;

namespace PersonalHub.Client.Controls
{
    public partial class AnchoredPicker : ContentView
    {
        // 这两个 BindableProperty 就是"能像 Picker 一样在 XAML 用"的全部原因
        public static readonly BindableProperty ItemsSourceProperty =
            BindableProperty.Create(
                nameof(ItemsSource), typeof(IList), typeof(AnchoredPicker), null);

        public IList ItemsSource
        {
            get => (IList)GetValue(ItemsSourceProperty);
            set => SetValue(ItemsSourceProperty, value);
        }

        public static readonly BindableProperty SelectedItemProperty =
            BindableProperty.Create(
                nameof(SelectedItem), typeof(object), typeof(AnchoredPicker), null,
                BindingMode.TwoWay,
                propertyChanged: OnSelectedItemChanged);

        public object SelectedItem
        {
            get => GetValue(SelectedItemProperty);
            set => SetValue(SelectedItemProperty, value);
        }

        // 像 Picker 的 SelectedIndexChanged：选中变化通知外面
        public event EventHandler? SelectedItemChanged;

        private static void OnSelectedItemChanged(BindableObject b, object oldV, object newV)
            => ((AnchoredPicker)b).SelectedItemChanged?.Invoke(b, EventArgs.Empty);

        public AnchoredPicker()
        {
            InitializeComponent();
        }

        // 点触发器：展开 / 收起
        private void OnTriggerTapped(object sender, TappedEventArgs e)
            => Popup.IsVisible = !Popup.IsVisible;

        // 选中一项：收起浮层（SelectedItem 已由 CollectionView 的 TwoWay 绑定自动写回）
        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.CurrentSelection.Count > 0)
                Popup.IsVisible = false;
        }
    }

    // 给 ✓ 用：MultiBinding 把"当前项"和"SelectedItem"两个值一起送进来，相等才显示
    public sealed class EqualConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is object[] pair && pair.Length == 2 && Equals(pair[0], pair[1]);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }
}
```

---

## 文件 3：调用方怎么用（照抄到你自己的页面）

XAML 里加命名空间，然后摆标签：

```xml
<ContentPage xmlns:controls="clr-namespace:PersonalHub.Client.Controls" ...>
    <controls:AnchoredPicker x:Name="LangPicker" />
</ContentPage>
```

code-behind 里给选项、设当前值、接变化事件：

```csharp
LangPicker.ItemsSource = new[] { "简体中文 (zh-CN)", "English (en)" };
LangPicker.SelectedItem = "简体中文 (zh-CN)";

LangPicker.SelectedItemChanged += (s, e) =>
{
    var picked = (string)LangPicker.SelectedItem!;
    // 业务在这里做，控件里绝不留 language / setCulture 这些字眼
    languageExtention.instance.setCulture(
        picked.StartsWith("English") ? "en" : "zh-CN");
};
```

想走 MVVM 绑定就换成：

```xml
<controls:AnchoredPicker ItemsSource="{Binding LanguageItems}"
                         SelectedItem="{Binding CurrentLanguage, Mode=TwoWay}" />
```

---

## 新手动手前先知道的几件事

1. **这是"展开式"不是"悬浮式"**：浮层在 Grid 第 1 行，展开会把下面的内容往下推，不会盖在别的控件上面。先这样跑通，想真正悬浮覆盖，下一步换成 CommunityToolkit 的 Popup 或把浮层提到页面最外层 AbsoluteLayout。
2. **高度写死了 120**：`HeightRequest="120"` 先固定。选项多了要按 `ItemsSource.Count × 行高` 算，那是后面的事。
3. **选项现在是字符串**：`ItemsSource` 给的是 `string[]`，显示就是 string 本身。以后想显示对象的某个字段，加个 `DisplayMemberPath` 属性即可。
4. **两个 MAUI 坑**：Border 圆角只能走 `StrokeShape` + `RoundRectangle`（Border 没有 `CornerRadius` 属性）；`x:Reference Root` 依赖根元素上的 `x:Name="Root"`，删了绑定全断。
5. **编译不过先看命名空间**：`AnchoredPicker.xaml.cs` 的 namespace 必须跟 x:Class 完全一致（`PersonalHub.Client.Controls`），partial 才能合上。
