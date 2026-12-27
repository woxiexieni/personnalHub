> [!NOTE]
>
> [WPF随记](#WPF随机)
>
> [list<T>,ObservableCollection<T>,ThreadSafeObservableCollection<T>](#[list<T>,ObservableCollection<T>,ThreadSafeObservableCollection<T>]())
>
> **[ResourceDictionary.MergedDictionaries](#ResourceDictionary.MergedDictionaries)**
>
> **[转换器IValueConverter](#IValueConverter )** 
>
> [x:Static · Static/DynamicResource · Binding 三种取值](#x:Static · Static/DynamicResource · Binding 三种取值)
>
> DataContext · 勾选回写 · IsEnabled 联动
>
> 结构复用 附加属性 · Style · RelativeSource
>
> ### [MAUI手搓一个自定义控件绑定属性](#MAUI手搓一个自定义控件绑定属性)
>
> C#和C++程序互相调用 D:\work\src\develop\Common\Ndc\NdcReaderLoader.cs 里面
>
> SDK 项目
>
> `Application.Current.Resources.MergedDictionaries`（应用程序级总字典）。
> [SysConfigParam 配置类和INotifyPropertyChanged 接口解耦；](#SysConfigParam 配置类INotifyPropertyChanged 接口解耦)

> ### #WPF随机
>
> 设置隐藏
>
> ```
> <Border Margin="-20,12"
>   BorderBrush="{DynamicResource MainBorderBrush}"
>   BorderThickness="0,0,0,1"
>   Visibility="Collapsed"/>
> WPF Visibility.Collapsed
> Visibility 一共三个枚举值：
> Visible：显示，正常占据布局空间
> Hidden：隐藏，但是仍然占位置（控件还在布局里，只是看不见）
> Collapsed：折叠，不显示 + 不占用布局空间 ✅ 就是你这里的
> ```
>
> > 使用自定义语言资源文件
> >
> > commHelper：`commHelper:` 是 XAML 头部声明的命名空间别名，指向 C# 的一个类库（比如 `CommHelper`）xmlns:commHelper="clr-namespace:WpfCommon.Helpers;assembly=WpfCommon"
> >
> > LangRes：就是自定义标记扩展类：要继承 MarkupExtension` 
> >
> > `LangKeys.cs`：静态类，统一管理所有文字 key，
>
> ```bat
> <RadioButton Margin="5,0,0,0"
>              Content="{commHelper:LangRes {x:Static commHelper:LangKeys.All}}"
> 
> ```
>
> 实现单选框互斥写法
>
> ```bat
> <RadioButton Margin="5,0,0,0"
>              Content="{commHelper:LangRes {x:Static commHelper:LangKeys.All}}"
>              IsChecked="{Binding IsAllDisplayCycleCount}"/>
> 
> <RadioButton Margin="40,0,0,0"
>              Content="{commHelper:LangRes {x:Static commHelper:LangKeys.last}}"
>              IsChecked="{Binding IsAllDisplayCycleCount, Converter={StaticResource BoolInverseConverter}}"/>
> 
> <controls:LimitTextBox Width="80"
>                        Height="26"
>                        Margin="10,0,0,0"
>                        IsEnabled="{Binding IsAllDisplayCycleCount, Converter={StaticResource BoolInverseConverter}}"
>                        MaxCharLength="9"
>                        Max="100000"
>                        Text="{Binding DisplayCycleCount}"
>                        TextInputType="UintWithoutZero"/>
> <TextBlock Margin="5,0,0,0"
>            Text="{commHelper:LangRes {x:Static commHelper:LangKeys.piece}}"/>
> 
> ```
>

> **MAUI的多语言切换的写法**|索引器绑定方法
>
> 1. app.xml
>
> 2. resource.res 添加卫星资源
>    <Label Text="{Binding [Time], Source={x:Static helper:languageExtention.instance}}"
>
> 3. 绑定一个继承INotifyPropertyChanged的索引器。
>
> 4. ResourceManager _resourceManager =
>                new ResourceManager("PersonalHub.Client.common.Resource.Resource", typeof(languageExtention).Assembly);//实现切换语言状态
>
>    
>
> - 调用 `setCulture("en-US")` → 修改 `CurrentUICulture`
> - 触发 `OnNotifyValueChanged("Item[]")` → 抛出 `PropertyChanged`
> - WPF 绑定系统（已经提前订阅了这个事件）收到通知
> - 绑定重新调用索引器 `this["Time"]`，内部用 `ResourceManager.GetString` 拿到新语言文本
> - 界面自动刷新

#### #[list<T>,ObservableCollection<T>,ThreadSafeObservableCollection<T>]()

> 1. list<T>普通泛型集合，
>
> 2. ObservableCollection<T>在list<T>基础上继承了INotifyCollectionChanged。：触发集合变更通知的操作跑在创建这个绑定的 Dispatcher 线程（UI 线程）。但后台线程使用add(obj),想实现UI线程同步更新时，需要切换线程，即
>
>    解决跨线程问题。
>
>    ```
>    dispatcher.Invoke(() => StepItemList.Add(...));
>    ```
>
> 
>
> 3. ThreadSafeObservableCollection<T>自写的一个集合，继承 ObservableCollection<T>.解决不停使用dispatcher进行调度问题（追求代码完美）。
>
>    ```C#
>    public class ThreadSafeObservableCollection<T> : ObservableCollection<T>
>    {
>        private readonly Dispatcher dispatcher;
>       
>        public ThreadSafeObservableCollection()
>            : this(Enumerable.Empty<T>())
>        {
>        }
>       
>        public ThreadSafeObservableCollection(Dispatcher dispatcher)
>            : this(Enumerable.Empty<T>(), dispatcher)
>        {
>        }
>       
>        public ThreadSafeObservableCollection(IEnumerable collection)
>            : this(collection, Application.Current.Dispatcher)
>        {
>        }
>       
>        public ThreadSafeObservableCollection(IEnumerable collection, Dispatcher dispatcher)
>        {
>            this.dispatcher = dispatcher;
>       
>            foreach (T item in collection)
>            {
>                this.Add(item);
>            }
>        }
>       
>        protected override void SetItem(int index, T item)
>        {
>            this.ExecuteOrInvoke(() => base.SetItem(index, item));
>        }
>       
>        protected override void MoveItem(int oldIndex, int newIndex)
>        {
>            this.ExecuteOrInvoke(() => base.MoveItem(oldIndex, newIndex));
>        }
>       
>        protected override void ClearItems()
>        {
>            this.ExecuteOrInvoke(base.ClearItems);
>        }
>       
>        protected override void InsertItem(int index, T item)
>        {
>            this.ExecuteOrInvoke(() => base.InsertItem(index, item));
>        }
>       
>        protected override void RemoveItem(int index)
>        {
>            this.ExecuteOrInvoke(() => base.RemoveItem(index));
>        }
>       
>        private void ExecuteOrInvoke(Action action)
>        {
>            if (this.dispatcher == null)
>                return;
>       
>            if (this.dispatcher.CheckAccess())
>            {
>                action();
>            }
>            else
>            {
>                this.dispatcher.Invoke(action);
>            }
>        }
>    }
>    ```
>
> ### #ResourceDictionary.MergedDictionaries
>
> ```
> WPF ResourceDictionary 的一个集合属性.
> personnalhub也有，写在app.xaml里面，之后就可以用staticResource使用。
> ```
>
> `DynamicResource`：保留一个 “引用”，用到的时候再查，资源变更自动更新
>
> <Setter> 样式Style里面用来给依赖属性赋值的单元。(DependencyProperty)
>
> ### #IValueConverter :想自定义转换器，需要手搓一个类继承这个接口（ok)
>
> ```
> 3步
> 写一个继承IValueConverter的类，
> 然后就是在Converter.xaml注册key.
> 直接使用就行
> ```

### #x:Static · Static/· Binding 三种取值

> 1. Static 我的理解就是写一个resourceDixtarty，在app.xaml注册到resource merge里面，
>
>    使用就可以用staticsource.
>
> 2. DynamicResource ==如何实现动态更新主题。
>    写color.white,color.red,等资源文件。app.xaml注册到Dictionary<string, ResourceDictionary> 里面暂存。
>
> 

### SysConfigParam 配置类INotifyPropertyChanged 接口解耦

> 使用MVVM架构把各功能分开来
> M:model数据 SysConfigParam 
>  V · View 界面菜单和餐桌：给人看
>
> VM · ViewModel  服务员：端菜+记单
>
> 今天才是把MVVM这个架构完整的体会了一下。
>
> 而且有些时xaml自己带的那个XAML就可以作为VM来进行处理。
>
> **逻辑重不重、要不要在多个地方用**——两条都"是"就拆独立 VM，两条都"否"就 `DataContext = this` 省事。
