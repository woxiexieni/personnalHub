# IMS_LB 接入地图（含通用 StartMode 接入模板）

> 个人学习笔记，用于以后加新模式/排障时快速定位。  
> 锚点以「类名 + 方法名」为准，行号会随提交漂移，不记录具体行号。

## 0. 先记住两条主线

这个项目几乎所有功能都挂在这两条线上，其余代码都是往线上补分支：

1. **状态机主线**：`FixtureStatus.Progress` + 两个定时器。
   - `AutoLine.Thread.MakeProgress.cs` 的 `OnTimerStatus()`：只做「状态流转」判断，通过一串 `CheckPro*` 决定当前应该是什么状态。
   - `AutoLine.Thread.RunProgress.cs` 的 `OnTimerRunProcess()`：只做「干活」，根据当前状态去下发工步、开导出线程等。
   - 两个定时器都在 `AutoLine.Thread.cs` 的 `OnTimer()` 里被调用，而且**被通道数检查挡住**（见 2.1）。

2. **模式分发主线**：`SystemSet.StartMode` 这个枚举，通过大量 `if/else` 贯穿全项目。每加一个模式，就是给这条链的每个节点补一个分支。

---

## 1. 模式分发链：`StartMode.IMS_LB` 走过了哪些文件

按「从上到下」的顺序：

| # | 文件 | 职责 | 关键成员 / 要改什么 |
|---|------|------|---------------------|
| 1 | `Common/SysSet/SystemSet.StartMode.cs` | 定义枚举和分组判断 | `enum StartMode`（`IMS_LB`）、`IsIMS()`、`IsAtl()`、`IsCATL()` |
| 2 | `AutoLine/AutoLine.cs` | 初始化业务对象 | `if (StartModee == IMS_LB) IMS_LB_Business = new CustomBusiness.ImsLb(this);` |
| 3 | `AutoLine/FixtureStatus.cs` | 夹具状态定义 | `Progress` 枚举、`DefaultProgressIMS_LB`、`IsStartingProgress()`、`Modee`（production/debug） |
| 4 | `AutoLine/AutoLine.Thread.cs` | 定时器入口 + 下发工步 | `OnTimer()`（通道数门禁）、`SendStartStep(object)`、`CheckFixEnableStart()`、`ResetFormationName()` |
| 5 | `AutoLine/AutoLine.Thread.MakeProgress.cs` | 状态流转 | `OnTimerStatus()`、`CheckProToRunning()`、`CheckProToFree()`、`CheckProRunning()`、`CheckProExport()`、`CheckProTestFinish()` |
| 6 | `AutoLine/AutoLine.Thread.RunProgress.cs` | 工作分发 | `OnTimerRunProcess()`、Starting 分支（按 `StartingTimeInterval` 下发）、Export 分支 |
| 7 | `AutoLine/AutoLine.Export.cs` | 导出分发 | `StartExportThread()`、`ExportDataThread()`（`IMS_LB` 分支）、`CheckCanExport()`、`SetExportFinish()`、`CheckNdcFile()` |
| 8 | `AutoLine/CustomBusiness/ImsLb.cs` | IMS_LB 业务逻辑 | `ExportImsLbData()`、`BuildChannelExportData()`、`JudgeStepResult()`、`SaveJsonFile()` |
| 9 | `BTS/MiniCell352/Config/*.cs` | 配置界面 | `InitShow()`、`ControlHidingSettings()`、`SetConfig()`、`GetConfig()`、`RefreshLanguage()` |
| 10 | `Base/Resource/Resource.resx` + `Resource.Designer.cs` | 多语言 | 新增条目后 `RefreshLanguage()` 里引用 |

### 1.1 配置数据的存储链（判断配置）

```text
界面展示     AutoLineConfigJudgResult        （结果判断列表，IMS 下只显示 grpParamsConfig）
编辑窗口     AutoLineConfigImsLbJudge        （一条配置的编辑）
数据模型     AutoLineConfigImsLbJudgeConfig / ImsLbJudgeItem
持久化       AutoLineSysConfig.ImsLbJudgeConfigs（Ini/JSON 序列化）
```

### 1.2 MB 启动链（手动启动）

```text
右键菜单     ChlViewRightMenu.OnMenuMBStart()  → new IMSMBStartUpWnd(...)
启动窗口     IMSMBStartUpWnd.SendStartStep()
               ├─ SetFixBarcode()            填充 fix.DicBarcode
               ├─ ResetFormationName()       生成化成名 + 建目录
               └─ SaveProgress(Starting)     切到「启动测试中」
条码规则     Barcode = 首个条码；LongRemark = 多条码用 $ 连接 + "@" + 配置名
```

### 1.3 导出链（测试完成后）

```text
ExportDataThread()（IMS_LB 分支）
  → ImsLb.ExportImsLbData()
      → CheckCanExport()            化成名/完成标志检查
      → BuildChannelExportData()    读 NDC、按工步取值
      → JudgeStepResult()           按 ImsLbJudgeItem 判 OK/NG
      → SaveJsonFile()              写 JSON（目录取 Config.BackUpPath）
      → SetExportFinish()           置 Exported
  → CheckProExport()                 Export → TestFinish
```

---

## 2. 夹具生命周期状态机

IMS_LB 允许的状态：`Free / Starting / Running / Export / TestFinish`。

```text
获取条码(GetBarcode)
   │  MB 启动：SaveProgress(Starting)
   ▼
启动测试中(Starting)
   │  OnTimerRunProcess 的 Starting 分支（等 StartingTimeInterval=60s）
   │  → SendStartStep() 下发工步 → 设备确认 → DicStartFlag 全 true
   │  CheckProToRunning()：Starting → Running
   ▼
测试中(Running)
   │  设备跑完：bRunning=false 且完成标志满足
   │  CheckProRunning()：Running → Export
   ▼
导出(Export)
   │  OnTimerRunProcess 的 Export 分支 → ExportDataThread()
   │  → ImsLb.ExportImsLbData()
   │  CheckProExport()：Exported=true → TestFinish
   ▼
测试完成(TestFinish)
   │  CheckProTestFinish() → 回到 Free
   ▼
空闲(Free)
```

关键字段：

- `fix.DicStartFlag`：各设备是否启动成功，全 true 才 `Starting → Running`。
- `bRunning`：通道是否还在跑，false 才可能 `Running → Export`。
- `fix.Exported`：导出是否完成，true 才 `Export → TestFinish`。

---

## 3. 常见改动 playbook

### 3.1 给配置页加一个控件并持久化

1. `Designer.cs` 加控件。
2. `RefreshLanguage()` 加文案（`Resource.*`）。
3. `SetConfig()` 从 `SysConfigParam` 读值回填。
4. `GetConfig()` 把控件值写回 `SysConfigParam`。
5. `SysConfigParam` 加字段（注意序列化特性）。
6. `InitShow()` / `ControlHidingSettings()` 里按模式控制 `Visible`。

### 3.2 加一个判断条件

1. `ImsLbJudgeItem` 加字段。
2. 编辑窗口 `AutoLineConfigImsLbJudge` 加列/下拉。
3. `ImsLb.JudgeStepResult()` 里加取值 + 比较逻辑。

### 3.3 加一个导出字段

1. `ImsLbExportData` / `ImsLbStepData` 加属性。
2. `ImsLb.BuildChannelExportData()` 里赋值。

---

## 4. 排障技巧

1. 这个项目大量使用**静默 `return`**，且很多不弹提示、不写 UI 日志。状态「不动/秒变」时，第一反应是：

   ```csharp
   LogFile.LogHit("IMS_LB 到达 XXX 检查");
   ```

   在可疑的 `return false;` 前各插一行，用日志把卡点揪出来，比逐行读快。

2. 「启动测试中秒变空闲」：去看 `CheckProToFree()` 的默认 `else` 分支——手动模式没有夹紧/有料信号，`!bClose && !bHaveMaterial` 会直接 `SaveProgress(Free)`。新模式必须加「只允许在 `DefaultProgressXXX` 集合内」的分支拦截。

3. 「状态一直不跳」：先查 `OnTimer()` 的通道数门禁——`GetChlConfig(0).Count != TotalChlCountEachFix` 时，`OnTimerStatus/OnTimerRunProcess` 根本不执行，工步不会下发。

4. `SendStartStep()` 前面有一段静默检查链（`GetPief112Req2 / CheckXwjGuidChange / CheckChlDisconnected / RangeIsZero / VoltPolarityJudge`），非相关模式直接返回 true，IMS_LB 真正可能拦你的是 `RangeIsZero()` 和后面的 `CheckChlEnableStart() / CheckFixEnableStart()`。

## 0924我干了啥

```
添加D:\work\src\develop\BTS\RigthMenuView\StepEditAndView\IMSMBStartUpWnd.cs启动窗体
添加D:\work\src\develop\BTS\RigthMenuView\StepEditAndView\IMSMBStartUpBarcodeEntry.cs 条码录入窗体
添加D:\work\src\develop\AutoLine\CustomBusiness\ImsLb.cs Ims的逻辑层

```

| 操作                                                         | 作用                                                         |
| :----------------------------------------------------------- | ------------------------------------------------------------ |
| 添加D:\work\src\develop\BTS\RigthMenuView\StepEditAndView\IMSMBStartUpWnd.cs启动窗体 | 添加D:\work\src\develop\BTS\RigthMenuView\<br /><StepEditAndView\IMSMBStartUpWnd.cs启动窗体 |
| 添加D:\work\src\develop\BTS\RigthMenuView\StepEditAndView\IMSMBStartUpBarcodeEntry.cs 条码录入窗体 | 接线IMSMBStartUpWnd                                          |
| 添加D:\work\src\develop\AutoLine\CustomBusiness\ImsLb.cs //Ims的逻辑层 |                                                              |
| 添加D:\work\src\develop\BTS\MiniCell352\Config\AutoLineConfigDevInfo.cs //配置逻辑 |                                                              |
| 复用D:\work\src\develop\BTS\MiniCell352\Config\AutoLineConfigJudgResult.cs 窗体 //添加参数配置 |                                                              |
| 复用D:\work\src\develop\BTS\MiniCell352\Config\AutoLineConfigDevInfo.cs 窗体 |                                                              |
| 复用D:\work\src\develop\BTS\MiniCell352\Config\AutoLineConfigParam.cs |                                                              |

| #    | 文件\|位置                                                   | 接线                                                         | 备注 |
| ---- | ------------------------------------------------------------ | ------------------------------------------------------------ | ---- |
| 1    | D:\work\src\develop\Common\SysSet\SystemSet.StartMode.cs \|enum StartMode, | 枚举类启动模式末尾添加IMS_LB                                 |      |
| 2    | D:\work\src\develop\BTS\MenuBarView\Config\ConfigWnd.Default.cs<br />OnCheckedChanged<br />SetDefaultIMS_LBConfig | SystemSet.ListDisplayRightMenu添加MB启动这个菜单项<br />右键菜单MB启动模式接线 |      |
| 3    | D:\work\src\develop\BTS\MainFrame.cs\|MiniCellWndInit        | 这里面是对Minicell（窗体）针对不同的启动模式初始化不同的Mini窗口<br /> _miniCellWnd =  newMiniCell352.MiniCell<br />(nameof(SystemSet.StartMode.IMS_LB), _sysConfig); |      |
| 4    | D:\work\src\develop\BTS\MiniCell352\MiniCell.cs <br />\|GetstatusAndmergeStatus_autoline | Mini窗口 dataGridViewFixtureStatus表格初始化接线。<br />IMS表格只需要四列，需要将设备号进行合并。 |      |
| 5    | D:\work\src\develop\Common\PlcStatus.cs \|  AllIMS_LB_Status | 添加表格要显示的列：四列来着。<br />type.DevID,   type.FixID,  <br />type.LineMode, type.LineStatus, |      |
| 6    | D:\work\src\develop\BTS\MiniCell352\MiniCell.HX4_DCR.cs <br />\|DataGridViewFixtureView_IMS_LB_ValueNeeded | 添加表格对应的cellNeeded函数                                 |      |
| 7    | D:\work\src\develop\BTS\MiniCell352\MiniCell.cs<br />InitViewControlDisplay | Mini主界面界面那个tabpage显示那几个，夹具状态，层板温度这些接线。他是在初始化函数里面写的 |      |
| 8    | D:\work\src\develop\BTS\MiniCell352\MiniCell.cs<br />LoadPlcStatusDisplay_AutoLine | Mini窗口 _listPlcStatusDisplay字段添加AllIMS_LB_Status       |      |
| 9    | D:\work\src\develop\AutoLine\FixtureStatus.cs<br />DefaultProgressIMS_LB | 夹具状态集合定义分为五种：            Progress.Free,<br/>            Progress.Starting,<br/>            Progress.Running,<br/>            Progress.Export,<br/>            Progress.TestFinish, |      |
| 10   | D:\work\src\develop\BTS\MiniCell352\CustomStatus.cs\|CustomStatus_Load | DefaultProgressIMS_LB接线                                    |      |
| 11   | D:\work\src\develop\AutoLine\AutoLine.cs<br />AutoLine       | 业务逻辑接线<br />    IMS_LB_Business = new CustomBusiness.ImsLb(this); |      |
| 12   | D:\work\src\develop\AutoLine\AutoLine.Export.cs<br />ExportDataThread | 导出数据线程接线<br />IMS_LB_Business.ExportImsLbData(fix);  |      |
| 13   | D:\work\src\develop\BTS\CurrentView\ChlViewRightMenu.cs<br />OnMenuMBStartOpening | 检测右键MB启动防呆                                           |      |
| 14   | D:\work\src\develop\BTS\CurrentView\ChlViewRightMenu.cs<br /> | 右键MB启动与我的IMSMBStartUpWnd接线                          |      |
| 15   | D:\work\src\develop\AutoLine\AutoLine.cs <br />IsFixOnLine   | 中位机在线检验判断                                           |      |
| 16   |                                                              |                                                              |      |
| 17   |                                                              |                                                              |      |
| 18   |                                                              |                                                              |      |

## 5.常用的函数

| 作用                 | 函数                                                         |
| -------------------- | ------------------------------------------------------------ |
| 产线模式下启动通道： | _autoLine.SaveProgress(fixture, FixtureStatus.Progress.Starting, true); |
| 获取夹具配置         | _autoline.GetlistFixtureConfig(fix.FixtureID - 1);我都不知道为什么要-1<br />FixtureID：夹具ID,<br />item：夹具配置 |
| 查找通道             | _autoline.LookForChl(fix.FixtureID, item);<br />             |
| 获取测试ID           | _autoline.GetTestID(fix, item)                               |
|                      |                                                              |
|                      |                                                              |
|                      |                                                              |
|                      |                                                              |
|                      |                                                              |

## 6.获取测试信息并且转json文件的流程

| #    | 流程             | 函数                                                         |
| ---- | ---------------- | ------------------------------------------------------------ |
| 1    | 获取测试ID       | ,_autoline.CheckNdcFile(fix, ndc, item, out uint nTestID)<br />夹具，夹具配置，ndc空对象<br />最根本的方法是：UInt32 GetTestID(FixtureStatus fix, FixtureConfig item)D:\work\src\develop\AutoLine\AutoLine.Export.cs<br />也是从数据库表里面读的 |
| 2    | 查询通道         | autoline.LookForChl(fix.FixtureID, item);<br />FixtureID：夹具ID,<br />item：夹具配置 |
| 3    | 数据跳转         | ndc.Seek(0, 1);                                              |
| 4    | 构建循环统计条件 | cnd = new Common.Ndc.NdcFile.CycleStatisticsCnd              |
| 5    | 构建通道工步     | step = Common.MySql.GetStepChlInfo（<br />                chl.SvrIP,//服务器IP<br/>                (byte)chl.DevType,//设备类型<br/>                chl.DevID,//设备号<br/>                chl.UnitID,<br/>                chl.ChlID,<br/>                chl.RtTestID)<br />通过通道去构建工步（也是从数据库里面读到的） |
| 6    | 获取工步数据     | Common.MySql.GetStepInfo(<br/>                chl.SvrIP,<br/>                (byte)chl.DevType,<br/>                chl.DevID,<br/>                chl.UnitID,<br/>                chl.ChlID,<br/>                nTestID);//测试ID<br />通过通道和测试ID，结合数据库查询sqlSteps列表 |
| 7    | DBC解包<br />    | Proto.BmsDecode.Decode(<br/>                chl.DevType,<br/>                Common.MySql.GetSqlDBCdata(chl.SvrIP, (byte)chl.DevType, chl.DevID, chl.UnitID, chl.ChlID, chl.RtTestID),<br/>                step.Bms,<br/>                true);<br />GetSqlDBCdata获取一个byte[]数组。<br />我感觉这个函数，就是从数据库读到这个byte[]数组，然后解包，把协议给step.Bms赋值。 |
|      |                  | **BMS 设备**通过 CAN 总线发出报文； 程序把报文或相关数据存到数据库里； `GetSqlDBCdata` 从数据库取出 BMS 的 DBC/报文数据； `Proto.BmsDecode.Decode` 按 DBC 规则解包，把电压、电流、温度、SOC 等字段解析出来； 解析结果填进 `step.Bms`，返回值用 `_` 丢弃。<br />DBC 全称 **Database CAN**，是 CAN 总线通信里常用的**协议描述文件**，可以理解成“CAN 报文词典”。 |
| 8    |                  |                                                              |
|      |                  |                                                              |

