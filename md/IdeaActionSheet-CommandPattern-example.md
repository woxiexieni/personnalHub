# IdeaActionSheet 改成「单命令 + 枚举参数 + switch 分发」示例

对应 WPF 里 `RightMenuItemCmd` 那套：一个命令、参数带类型、switch 分发。
下面三块分别对应三个文件，**只给示例，项目源码没动**。

---

## 核心思路对照

| WPF 那个项目 | 改到你的项目 |
|---|---|
| `RightMenuType` 枚举 | `IdeaActionKind` 枚举 |
| `ChlRightMenuItem`（带 Type + 上下文） | `IdeaActionItem`（带 Kind + idea） |
| `RightMenuItemCmd` 一个命令 | `IdeaActionCmd` 一个命令 |
| `switch(menu.Type)` 分发 | `switch(item.Kind)` 分发 |
| XAML 所有菜单项绑同一个 Command | 面板里所有按钮绑同一个 Command |

---

## 文件 1：`Controls/IdeaActionSheet.cs` —— 加枚举 + 参数类，替换原 `Item`

在 `namespace` 里、`IdeaActionSheet` 类外面加这两段：

```csharp
/// <summary>想法卡动作类型——就是 WPF 的 RightMenuType 那个角色。</summary>
public enum IdeaActionKind
{
    Restore,
    Practice,
    ToGoal,
    ToggleDone,
    EditArtifact,
    ViewArtifact,
    MakeBelief,
    LinkTo,
    ChangeKind,
    Delete,
}

/// <summary>
/// 一个动作项：显示信息 + 干什么(Kind) + 对谁干(Idea)。
/// 对应 WPF 的 ChlRightMenuItem —— 参数自带类型和上下文，命令只看参数就够。
/// </summary>
public sealed class IdeaActionItem
{
    public IdeaActionItem(IdeaActionKind kind, LocalIdea idea, string label,
        string bg = "#FFFFFF", string fg = "#2C2C2A", bool bold = false)
    {
        Kind = kind;
        Idea = idea;
        Label = label;
        Bg = bg;
        Fg = fg;
        Bold = bold;
    }

    public IdeaActionKind Kind { get; }
    public LocalIdea Idea { get; }
    public string Label { get; }
    public string Bg { get; }
    public string Fg { get; }
    public bool Bold { get; }
}
```

> 原来那个 `Item`（`:17-34`，里面是 `Func<Task> Run`）整个删掉，换成上面这个。

---

## 文件 2：`Controls/IdeaActionSheet.cs` —— 面板里所有按钮绑同一个命令

字段和 `ShowAsync` 改签名：

```csharp
private readonly ICommand _actionCmd;
// 面板内部唯一的"转发命令"：先关面板，再执行外面传进来的命令。
// 所有按钮共用它——这就是"一个命令"的落点。
private Command<IdeaActionItem>? _wrappedCmd;

public static async Task ShowAsync(
    string title, string subtitle,
    ICommand actionCmd,
    IReadOnlyList<IdeaActionItem> actions)
{
    if (_open || actions.Count == 0) return;
    _open = true;
    try
    {
        await Shell.Current.Navigation.PushModalAsync(
            new IdeaActionSheet(title, subtitle, actionCmd, actions), true);
    }
    catch
    {
        _open = false;
    }
}
```

构造函数参数跟着改，然后改按钮绑定（替换原来的 `:120-143`）：

```csharp
private IdeaActionSheet(string title, string subtitle,
    ICommand actionCmd, IReadOnlyList<IdeaActionItem> actions)
{
    _title = title;
    _subtitle = subtitle;
    _actionCmd = actionCmd;
    _actions = actions;

    // 面板内部只造这一个命令，所有按钮共用（不是每个按钮一个）
    _wrappedCmd = new Command<IdeaActionItem>(async item =>
    {
        await CloseAsync();                       // 面板自己的职责：先关
        if (_actionCmd.CanExecute(item))
            _actionCmd.Execute(item);             // 动作交给外面的命令
    });

    BackgroundColor = Color.FromArgb("#66000000");

    // ...头部的标题/关闭按钮/分割线照旧，不动...

    foreach (var a in _actions)
    {
        var btn = new Button
        {
            Text = a.Label,
            FontSize = 14,
            FontAttributes = a.Bold ? FontAttributes.Bold : FontAttributes.None,
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 46,
            Padding = new Thickness(14, 0),
            CornerRadius = 10,
            BackgroundColor = Color.FromArgb(a.Bg),
            TextColor = Color.FromArgb(a.Fg),
            Margin = new Thickness(0, 0, 0, 8),
            Command = _wrappedCmd,               // ← 全绑同一个命令
            CommandParameter = a,                // ← 参数带 Kind + Idea
        };
        stack.Children.Add(btn);
    }

    // ...下面的 Border / outside / grid 照旧...
}
```

**关键点**：原来 `var run = a.Run; btn.Clicked += async (...) => { await CloseAsync(); await run(); }`
那套闭包没了。按钮不再"各自带一段动作"，而是"都指向同一个命令，靠参数区分"。

---

## 文件 3：`IdeaListPage.xaml.cs` —— 一个命令 + 一个 switch

原来动作实现都在 `IdeaListPage`（`ToggleVoidAsync` / `PlayBeliefAsync` 那些方法不用改），
只是把入口从"一堆 lambda"换成"一个命令 + switch"。

先加属性和字段：

```csharp
public ICommand IdeaActionCmd { get; }

// 构造函数里（InitializeComponent 之后）注册一次，不要写成 => new Command(...)：
IdeaActionCmd = new Command<IdeaActionItem>(OnIdeaAction);
```

然后加分发方法（对应 WPF 的 `OnRightMenuItemRun`）：

```csharp
/// <summary>所有想法卡动作共用一个入口，靠 Kind 分发——对应 WPF 的 OnRightMenuItemRun。</summary>
private async void OnIdeaAction(IdeaActionItem item)
{
    try
    {
        switch (item.Kind)
        {
            case IdeaActionKind.Restore:
                await ToggleVoidAsync(item.Idea);
                break;
            case IdeaActionKind.Practice:
                await PlayBeliefAsync(item.Idea);
                break;
            case IdeaActionKind.ToGoal:
                await ConvertToGoalAsync(item.Idea);
                break;
            case IdeaActionKind.ToggleDone:
                await ToggleDoneAsync(item.Idea);
                break;
            case IdeaActionKind.EditArtifact:
                await EditArtifactAsync(item.Idea);
                break;
            case IdeaActionKind.ViewArtifact:
                await OpenArtifactAsync(item.Idea);
                break;
            case IdeaActionKind.MakeBelief:
                await MakeBeliefAsync(item.Idea);
                break;
            case IdeaActionKind.LinkTo:
                await LinkToAsync(item.Idea);
                break;
            case IdeaActionKind.ChangeKind:
                await ChangeKindAsync(item.Idea);
                break;
            case IdeaActionKind.Delete:
                await DeleteAsync(item.Idea);
                break;
        }
    }
    catch (Exception ex)
    {
        // 动作自己的处理器负责报错；这里兜底别让它冒出去（async void 没人接会崩）
        await DisplayAlert("操作失败", ex.Message, "知道了");
    }
}
```

调用方（`OnMoreClicked`，原 `:1647-1719`）把 lambda 换成 Kind：

```csharp
var actions = new List<IdeaActionItem>();

if (idea.IsVoided)
{
    actions.Add(new IdeaActionItem(IdeaActionKind.Restore, idea, "恢复",
        bg: "#F1EFE8", fg: "#5F5E5A"));
}
else
{
    if (idea.IsBelief)
    {
        actions.Add(new IdeaActionItem(IdeaActionKind.Practice, idea,
            idea.PracticeCount > 0 ? $"拼一遍（已拼对 {idea.PracticeCount} 次）" : "拼一遍",
            bg: "#FAEEDA", fg: "#854F0B"));
    }

    if (isPlan)
    {
        if (idea.PlanKind == 1 && string.IsNullOrEmpty(idea.GoalId))
        {
            actions.Add(new IdeaActionItem(IdeaActionKind.ToGoal, idea, "转成目标",
                bg: "#EEEDFE", fg: "#534AB7"));
        }

        actions.Add(new IdeaActionItem(IdeaActionKind.ToggleDone, idea,
            idea.Done ? "取消已落实" : "标记已落实"));

        actions.Add(new IdeaActionItem(IdeaActionKind.EditArtifact, idea,
            string.IsNullOrEmpty(idea.ArtifactUri) ? "留成果链接" : "改成果链接"));

        if (idea.Done && !string.IsNullOrEmpty(idea.ArtifactUri))
        {
            actions.Add(new IdeaActionItem(IdeaActionKind.ViewArtifact, idea, "📄 查看成果",
                bg: "#E8F1EA", fg: "#2F6B3C"));
        }
    }
    else if (!idea.IsBelief)
    {
        actions.Add(new IdeaActionItem(IdeaActionKind.MakeBelief, idea, "↑ 信念",
            bg: "#FAEEDA", fg: "#854F0B"));
    }

    actions.Add(new IdeaActionItem(IdeaActionKind.LinkTo, idea, "关联到…"));
    actions.Add(new IdeaActionItem(IdeaActionKind.ChangeKind, idea, "改类型"));
}

actions.Add(new IdeaActionItem(IdeaActionKind.Delete, idea, "删除", fg: "#A32D2D"));

await Controls.IdeaActionSheet.ShowAsync(
    Shorten(idea.Text, 40), subtitle, IdeaActionCmd, actions);
```

---

## 两个必须注意的点

**1. 命令要缓存，别照搬 WPF 的 `=> new Command(...)`**

WPF 那边 `public ICommand RightMenuItemCmd => new RelayCommand<...>(...)` 每次 get 都 new 一个对象。
MAUI 里更稳的是**属性 + 构造时赋一次值**（上面文件 3 就是这么写的），否则每次绑定取值都产生新命令，`CanExecute` 状态会丢。

**2. `async void` 的命令处理器要自己兜异常**

`new Command<T>(OnIdeaAction)` 里 `OnIdeaAction` 是 `async void`——async void 抛异常没人接，进程可能直接没（你踩过这个）。所以 switch 外面那个 try/catch 必须有。

---

## 说实话：改完是更好了吗？

不一定。给你交个底：

- **现在这套 `Func<Task>` 闭包**：每个动作自己带实现，加一个菜单 = 加一行 `new Item("标签", () => XxxAsync(idea))`。简单、局部、不容易漏。
- **改成命令 + switch**：加一个菜单要动三处（枚举加一项 + switch 加 case + 构造 Item），但好处是"所有动作共享同一套前后置逻辑"——比如以后要统一加日志、统一判权限、统一刷新列表，只在 `OnIdeaAction` 里加一次就够。

WPF 那个项目有**几十个**菜单项且大量共享前置查询（`selectedChls` / `currChl` / `allChls` 在 switch 前一次性算好），所以命令模式收益大。
你这个面板才 8 个动作、彼此几乎不共享逻辑——**闭包反而更省事**。

如果你是为了**学这个模式**，照上面改一遍很值；如果是为了"让代码更好"，我建议先别动这个面板，等哪天动作多到 15 个以上、或者需要统一加权限判断时再改。
