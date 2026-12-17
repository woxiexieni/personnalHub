# WinForms 字体规范化方案（多语言版）

> 文档版本：v1.0  
> 编制日期：2026-09-24  
> 适用范围：当前所有 .NET Framework 4.5.2 WinForms 项目（BTS、EOL、Test*、CommonCtrl 等）  
> 待领导决策项：见 §9

---

## 1. 背景与目标

### 1.1 现状问题

| 问题 | 影响 |
|---|---|
| 中文字体散落「宋体、楷体、Tahoma、微软雅黑」多种 | 视觉不一致，体验差 |
| 中英文模式下没有字体切换机制 | 切换语言后英文文本仍用中文字体显示，**字符效果不美观** |
| 没有集中字体规范常量 | 新建窗体由开发者凭手感选字体 |
| 没有运行时兜底 | Designer 里漏写 Font 的控件会落到系统默认字体 |
| 没有新建窗体模板 | 新窗体不能"自动"符合规范 |

### 1.2 目标

| 目标 | 验收标准 |
|---|---|
| 中文模式下，所有 Form 与控件的字体名 = **微软雅黑** | 通过扫描报告验证 |
| 英文模式下，所有 Form 与控件的字体名 = **Tahoma** | 运行时切换后视觉一致 |
| 字号保持现状不动 | 不修改 Designer 里的字号参数 |
| 新建窗体自动套用规范 | 通过 ItemTemplate 实现 |
| 运行时兜底 | 即便 Designer 里没设 Font，运行起来也是当前语言对应的规范字体 |
| 可回退 | 任意步骤都可独立关闭/回滚 |

---

## 2. 项目现状分析

### 2.1 框架与目录

- 目标框架：**`.NET Framework 4.5.2`**（BTS、CommonCtrlEx 等一致）
- 窗体数量：约 200+ 个 `*.Designer.cs`
- 已有 `CommonCtrl.FormEx` 基类（自定义标题栏/阴影/缩放），但仅适合"重皮肤"窗体使用
- 大量 Form 直接继承 `System.Windows.Forms.Form`
- WPF 项目（WpfBTS、WpfBTSDA 等）按约定暂不在本次范围

### 2.2 字体使用现状（采样统计）

| 字体名 | 出现位置示例 | 处理策略 |
|---|---|---|
| 微软雅黑 | BTS、CommonCtrl、EOL 大部分 Form | ✅ 保留，作为中文规范 |
| 宋体 | 多个 GroupBox/TabControl/DataGridViewCellStyle | ❌ 替换为「中文→微软雅黑 / 英文→Tahoma」 |
| 楷体 | TestDispatchWindows.MainDisplayForm | ❌ 替换 |
| Tahoma | 极少数 | ✅ 保留，作为英文规范 |

### 2.3 关键基类现状

`CommonCtrl.FormEx`（已存在）：

```csharp
this.Font = new System.Drawing.Font("微软雅黑", 9F,
    System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, 134);
```
可改造为引用 `UIStyle.GetCurrentFont()`，使其支持多语言切换。

---

## 3. 字体规范定义（核心）

### 3.1 新建 `CommonCtrl.UIStyle`

```csharp
// 文件：CommonCtrl\UIStyle.cs （新增）
using System.Drawing;

namespace CommonCtrl
{
    /// <summary>
    /// UI 语言状态
    /// </summary>
    public enum UILang
    {
        Chinese,
        English
    }

    /// <summary>
    /// 字体规范常量与切换入口（多语言）
    /// </summary>
    public static class UIStyle
    {
        public const string FontNameCN = "微软雅黑";   // 中文字体
        public const string FontNameEN = "Tahoma";     // 英文字体

        // 当前语言（由多语言框架在切换时同步设置）
        public static UILang CurrentLang { get; private set; } = UILang.Chinese;

        // 当前语言对应的字体名（供 Designer 或运行时读取）
        public static string CurrentFontName =>
            CurrentLang == UILang.Chinese ? FontNameCN : FontNameEN;

        // 提供默认 9pt 字体（中文态）。运行时切换语言后调用 ApplyFont 实时替换。
        public static Font DefaultFontCN { get; } =
            new Font(FontNameCN, 9f, FontStyle.Regular, GraphicsUnit.Point, 134);
        public static Font DefaultFontEN { get; } =
            new Font(FontNameEN, 9f, FontStyle.Regular, GraphicsUnit.Point, 134);

        public static Font DefaultFont =>
            CurrentLang == UILang.Chinese ? DefaultFontCN : DefaultFontEN;

        /// <summary>
        /// 切换 UI 语言时由多语言框架调用
        /// </summary>
        public static void SetLanguage(UILang lang)
        {
            CurrentLang = lang;
        }
    }
}
```

> **设计要点**：Designer 文件里我们仍然写死 `"微软雅黑"`（中文态），运行时切换语言时通过 `ApplyFont` 统一刷一遍控件树，把字体名替换为 `UIStyle.CurrentFontName`。

---

## 4. 运行时字体切换机制

### 4.1 `FontUtil.ApplyFont` —— 递归遍历控件树替换字体名

```csharp
// 文件：CommonCtrl\FontUtil.cs （新增）
using System.Reflection;
using System.Windows.Forms;

namespace CommonCtrl
{
    public static class FontUtil
    {
        /// <summary>
        /// 将 root 下所有控件的字体名替换为 UIStyle.CurrentFontName，
        /// 保留 Size/Style/Unit/GdiCharSet。仅当名字不同时才新建 Font 对象。
        /// </summary>
        public static void ApplyFont(Control root)
        {
            if (root == null) return;
            ReplaceIfNeeded(root);
            foreach (Control child in root.Controls)
                ApplyFont(child);
        }

        /// <summary>
        /// 全局 Application 兜底：替换 Control.DefaultFont
        /// （.NET Framework 4.5 没有 Application.SetDefaultFont）
        /// </summary>
        public static void SetApplicationDefaultFont()
        {
            typeof(Control)
                .GetField("defaultFont",
                    BindingFlags.NonPublic | BindingFlags.Static)
                .SetValue(null, UIStyle.DefaultFont);
        }

        private static void ReplaceIfNeeded(Control c)
        {
            var f = c.Font;
            if (f == null || f.Name == UIStyle.CurrentFontName) return;
            c.Font = new Font(
                UIStyle.CurrentFontName,
                f.Size,
                f.Style,
                f.Unit,
                f.GdiCharSet,
                f.IsVertical);
        }
    }
}
```

### 4.2 在多语言框架的切换入口集成

切换语言时会调用：
```csharp
UIStyle.SetLanguage(UILang.English);          // 或 Chinese
foreach (Form f in Application.OpenForms)       // 已有窗体
{
    FontUtil.ApplyFont(f);
    f.Refresh();
}
```

> **集成位置**：当前项目里多语言切换的实现位于 `DevLanguage` 之外，需要先定位切换入口再插入上面三行代码。本方案建议先把 `UIStyle` + `FontUtil` 落地，再插接入切换入口。

---

## 5. 存量窗体改造方案（先报告后改）

### 5.1 改造目标

把 `*.Designer.cs` 里的所有中文字体（宋体、楷体等）替换为 **微软雅黑**（中文态规范字体），保留其它参数（字号、Style 等）。

### 5.2 推荐流程（风险最低）

| 步骤 | 动作 | 是否改动代码 |
|---|---|---|
| Step A | 用扫描脚本统计所有 Designer.cs 里 `Font` 字段的字体名分布 | ❌ 仅报告 |
| Step B | 给领导/团队审阅报告，确认是否所有非"微软雅黑"都改 | ❌ |
| Step C | 写一次性脚本批量替换 | ✅ 一次性改动 |
| Step D | 编译构建器在 CI 上跑 sonar 验证 | ✅ |
| Step E | 灰度运行观察 | — |

### 5.3 扫描脚本示例（PowerShell）

```powershell
# 扫描所有 Designer.cs 中的字体名字面量
Get-ChildItem -Path D:\work\src\develop -Recurse -Filter *.Designer.cs |
    ForEach-Object {
        $content = Get-Content $_.FullName -Encoding UTF8
        $matches = [regex]::Matches($content -join "`n", 'new System\.Drawing\.Font\("([^"]+)"')
        foreach ($m in $matches) {
            [PSCustomObject]@{
                File = $_.FullName.Replace('D:\work\src\develop\', '')
                FontName = $m.Groups[1].Value
            }
        }
    } | Group-Object FontName | Select-Object Name, Count
```

预期输出示例：
```
Name         Count
----         -----
微软雅黑       1234
宋体           87
楷体           3
Tahoma        12
```

### 5.4 批量替换策略（脚本示意）

```csharp
// 工具脚本，仅在本地执行一次：替换 Designer.cs 里 Font 字段的字体名字面量
// 保留 Size、Style、Unit、GdiCharSet 等其它参数
var files = Directory.EnumerateFiles(root, "*.Designer.cs", SearchOption.AllDirectories);
foreach (var f in files)
{
    var text = File.ReadAllText(f);
    // 把 "宋体", "楷体" 等中文字体名替换为 "微软雅黑"
    text = Regex.Replace(text,
        @"new (System\.Drawing\.)?Font\(""(宋体|楷体|黑体|仿宋)"",",
        @"new $1Font(""微软雅黑"",");
    File.WriteAllText(f, text, new UTF8Encoding(false));
}
```

> ⚠️ **风险提示**：批量改 Designer.cs 前必须保证：
> 1. 工作区干净（git 已 commit）
> 2. 替换脚本保留 BOM 标记（BTS 部分文件带 BOM）
> 3. 替换后跑一遍 sonar + 编译

---

## 6. 新建窗体模板（ItemTemplate）

### 6.1 方案 A —— 继承 `CommonCtrl.FormEx`（重皮肤）

适合：主功能窗体
模板文件：`CommonCtrl\ItemTemplates\FormExTemplate.vstemplate`

```xml
<VSTemplate Version="3.0.0" Type="Item">
  <TemplateData>
    <Name>Windows Form (FormEx 标准皮肤)</Name>
    <Description>继承自 CommonCtrl.FormEx，自带微软雅黑字体规范</Description>
    <ProjectType>CSharp</ProjectType>
    <SortOrder>10</SortOrder>
  </TemplateData>
  <TemplateContent>
    <ProjectItem>MyForm.cs</ProjectItem>
    <ProjectItem>MyForm.Designer.cs</ProjectItem>
  </TemplateContent>
</VSTemplate>
```

### 6.2 方案 B —— 继承普通 `System.Windows.Forms.Form`（轻量）

适合：简单对话框、工具窗体
模板文件：`CommonCtrl\ItemTemplates\DefaultForm.vstemplate`

生成的 `MyForm.cs` 关键行：
```csharp
this.Font = CommonCtrl.UIStyle.DefaultFontCN;   // 中文态默认字体
```

### 6.3 待领导决策

- [ ] **A** 只做方案 A（重皮肤）
- [ ] **B** 只做方案 B（轻量）
- [ ] **C** 两个都做，让开发者按需选（推荐）
- [ ] **D** 暂不做模板，仅完成存量规范

---

## 7. 实施步骤（推荐顺序）

| 阶段 | 内容 | 风险 | 是否需要停服 |
|---|---|---|---|
| **Phase 1** | 新增 `CommonCtrl.UIStyle` + `CommonCtrl.FontUtil` 静态类 | 零 | 否 |
| **Phase 2** | 改造 `CommonCtrl.FormEx.Designer.cs`，引用 `UIStyle.GetCurrentFont()` 替换字面量 | 极低 | 否 |
| **Phase 3** | 各项目 `Program.Main` 调用 `FontUtil.SetApplicationDefaultFont()`（运行时兜底） | 零 | 否 |
| **Phase 4** | 扫描所有 Designer.cs，输出"待替换字体"报告 | 零 | 否 |
| **Phase 5** | 评审报告，确认替换范围（哪些特殊字号需保留） | — | 否 |
| **Phase 6** | 一次性脚本批量替换 | 中 | 否 |
| **Phase 7** | 全量编译 + 冒烟测试 | — | 否 |
| **Phase 8** | 集成多语言切换入口（插入 `UIStyle.SetLanguage` + `FontUtil.ApplyFont`） | 低 | 否 |
| **Phase 9** | ItemTemplate 落地（视领导选择） | 低 | 否 |

---

## 8. 风险与回退

| 风险 | 回退方案 |
|---|---|
| Phase 6 批量改坏文件 | `git checkout` 单文件或整批回退 |
| 运行时兜底导致字体不显示 | 反射设置 `Control.defaultFont` 不影响 designer，编译可回滚 |
| 切换语言时卡顿（控件多） | `FontUtil.ApplyFont` 只在切换瞬间调用一次，不在循环里调用 |
| 特殊字号被误改 | Phase 5 评审报告时显式排除（脚本支持 `replace(...)` 列表） |
| ItemTemplate 不生效 | ItemTemplate 是开发期便利，不影响运行时；失效无运行时风险 |

---

## 9. 待领导决策项

| # | 决策点 | 选项 | 推荐 |
|---|---|---|---|
| 1 | 英文字体是否真的要 Tahoma？（vs 仅用微软雅黑） | A. 仅微软雅黑（简单） / **B. 中英分字体（本次需求）** | B |
| 2 | 存量 Designer.cs 改造策略 | A. 脚本批量（推荐） / B. 手动逐个 | A |
| 3 | 改造时机 | A. 一次性 / B. 按模块灰度 | B |
| 4 | ItemTemplate 风格 | A. 仅 FormEx / B. 仅普通 Form / **C. 两个都做** / D. 暂不做 | C |
| 5 | 是否要求所有 Form 必须继承 FormEx？ | A. 强制 / B. 不强制，业务 / 现有代码自由 | B |
| 6 | 字号是否纳入规范？ | A. 仅字体名（本次需求） / B. 字体名+字号 | A |
| 7 | 切换语言入口位置由谁指定？ | A. 由实施者定位 / B. 领导指派 | A |

---

## 10. 附录

### 10.1 关键代码示例汇总

| 文件 | 行数 | 说明 |
|---|---|---|
| `CommonCtrl\UIStyle.cs` | ~40 | 字体规范常量 |
| `CommonCtrl\FontUtil.cs` | ~40 | ApplyFont + SetApplicationDefaultFont |
| `CommonCtrl\FormEx.Designer.cs` | 1 行替换 | 把字面量 `"微软雅黑"` 换为 `CommonCtrl.UIStyle.GetCurrentFont()` |
| 各项目 `Program.Main` | +3 行 | 反射设置 Control.defaultFont |

### 10.2 不在本次范围

- WPF 项目的字体规范（按用户要求后续再议）
- 字号统一（用户明确要求不动字号）
- 颜色、按钮风格等其它外观属性
- 控件层 Font 的显式覆盖（如 `this.btnOK.Font = new ...`）：保持原样，由 `FontUtil.ApplyFont` 在切换时统一刷一遍

---

**文档结束。请领导在决策栏打 ✓，本团队据此推进。**