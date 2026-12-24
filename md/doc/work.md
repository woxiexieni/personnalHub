---

typora-copy-images-to: images

---

# work

**0721**基本概念了解

1.中位机概念：

**中位机**是位于上位机（电脑/服务器）与下位机（硬件设备）之间的中间层控制设备。它主要起到承上启下的作用，负责网络通讯、指令解析和数据转发。

2.通道概念：
“通道”就是设备里**最小、最独立的干活单元**。

3.比容量
比容量（Specific Capacity）其实就是用来衡量电池“存电能力”的一个核心指标。简单来说，它表示的是**单位质量（或单位体积）的电池能装下多少电荷**。

4下位机
“下位机”是自动化控制和计算机系统中非常常见的一个概念。简单来说，它指的是**直接控制硬件设备、采集传感器数据，并听从“上位机”指令去执行具体动作的计算机或微处理器**。

5RS-485通信

**0722对wpf进行初步的了解**

1.xaml
映射到当前程序集的语法：xmlns[:必选映射前缀]="clr-namespace:[命名空间]"

```
添加自定义控件到mainwindow中：
        xmlns:uc="clr-namespace:WpfControlLibrary1;assembly=WpfControlLibrary1"
```

2.面板：StackPanel(栈面板)、WrapPanel（环绕面板）。DockPanel（停靠面板）、Canvas（画布）、Grid（网格面板）和UniformGrid(均布网格)。
3.依赖属性：动画，以及自定义UI需要使用（不是很理解）
4.路由事件：冒泡事件，隧道事件，直接事件。
在父容器里面添加 buttonBase.click="[你定义的函数]"，可以实现一个冒泡事件，

5.成功配置codex.
6.wpf常用控件：控件什么的先不了解了。
7.数据绑定。（今天就看这么多吧）
8.sql复习；多表查询(联表查询需要sc.no=s.no，GROUPBY,HAVING,LIKE,



**0723 接触devops**

1. **充放电倍率C**: 1C代表电池在1小时内完全放完其额定容量所需的电流。
1. 相当于公司BTS系统有3个部分，客户端，服务端，还有BTSDA文件支持。
1. 客户端，服务端
1. 如何实现版本更新
1. 好奇的是他这些截止条件，（时间，容量，截至电压，什么的）下位机获取的值吧

**0724**

1. 实现C#与Nmodbus库与modbus slave进行通信。实现简单的ui数据更新。

2. 跑通**接口 + 事件 + 订阅”**三重逻辑，定义一个IBattery接口，其中包含事件

   ```
         public  event EventHandler<BatteryStatus> Changed;
   ```

   然后就是实现类：LiBattery，AcidBattery 继承类中 RaiseStatusChanged 方法触发事件。

3. 多态与订阅：建立充电桩，接收接口，然后充电桩用+=方法把事件订阅到自己的处理方法上。

4. 想实现电压ui实时渲染到界面上：失败。

**MAC版本0724版测试**

![image-20260727135515845](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260727135515845.png)

1. 今天继续进行MACb版本的软件测试：遇到一个问题，就是没开服务器就去连接虚拟中位机，发现连接不上，看了一下这个图。懂了，client与中位机通信，必须要经过服务器server.

**0728**想打通从modbus slave 修改寄存器值到我的上位机直接访问然更新显示值这个东西。(OK)

```c#
这次学到一个新的东西：回调
        public Action<ushort[]> OnDataUpdated {  get; set; }
        ushort[] registers = await _master.ReadHoldingRegistersAsync(slaveId, startAddress, numberOfPoints);
        
        //回调绑定
         OnDataUpdated?.Invoke(registers);
        //回调事件（中断函数）
            _slave.OnDataUpdated = (data) =>
            {
                if (data.Length > 0)
                {
                    BtnProperty1 = data[0].ToString();
                    MyProperty2 = data[1].ToString();
                }
            };

```

## **0730** 查看代码逻辑，修改代码

![image-20260730094149476](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260730094149476.png)

需求是 根据中位机的条件，我们上位机这边加一些参数，给中位机进行调用，什么的，
我需要先看懂如何与中位机进行通信，以及后续搞明白需求是具体什么。

```
dockContainerItemMain
```

#### 新概念Protocol(协议层)

**Protobuf（全称 Protocol Buffers）是 Google 开发的一种高效、跨语言的数据交换格式**。

你可以把它理解成一种**“二进制版的 JSON”**。它的核心作用就是：定义好数据的结构，然后把这些数据变成非常紧凑的二进制格式，方便在网络上传输或存入数据库。

了解需求，不同记录条件的的逻辑处理，以及代码实现。

# 0731 最小目标 

1. 把具体需求结合代码搞清楚

概念：EIS（电化学阻抗谱）控制工步

独立基准 — 各条件独立维护基准值 
zwjRecordLogicIndependent
同步基准 — 触发后三个基准同步更新
zwjRecordLogicSynchronized
电压&电流&时间间隔记录条件执行逻辑
zwjRecordLogicTitle

![image-20260731134949030](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260731134949030.png)

lbZwjRecordLogicTitle
checkBoxzwjRecordLogicIndependent
checkBoxzwjRecordLogicSynchronized

1. 修改UI,添加控件，

2. 从ui到C#数据对象

   待完成的功能：

   工步保存信息，保存到里面去。

   <img src="C:\Users\Administrator\AppData\Roaming\DingTalk\d571cafa570ac2ed3145_v3\resource_cache\71\71729e09d64c692899888e8ea11f7540.png" alt="71729e09d64c692899888e8ea11f7540" style="zoom:200%;" />

   

   依照上面的proto字段，加一个打包时是否要加的字段

   还有就是回写，(这部分功能没怎么弄明白)

   

   ![3607d0093a1e565d5bb1e4043c4a1783](C:\Users\Administrator\AppData\Roaming\DingTalk\d571cafa570ac2ed3145_v3\resource_cache\36\3607d0093a1e565d5bb1e4043c4a1783.png)

   加了一个中位机版本是否适配，

   **0803 总结**
   **protobuf 编码解码，记录条件判断逻辑回显，**单工步检测条件增加功能中位机版本检测，

   1. resource加字段，
   2. configStep4.RefreshLanguage 绑定控件text属性到resource字段。
   3. SetConfigToDisplay(SystemSet sysSet) 与 GetConfigFromDisplay(SystemSet sysSet)方法实现控件状态读写。
   4. systemSet.define定义enum RecordMethod枚举Record.
   5. systemSet里面增加RecordMethod属性。
   
   [IniConventionalAttribute]
   
   
   
   ![image-20260804100222768](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260804100222768.png)
   
   **protobuf打包**
   
   1. StemItem添加RecordMethod属性
   
   2. FROMCommonStep.EncodeRecordCommon中
   
      ```c#
      //RecordMethod记录条件下发
      build.SetRecordMethod(google.protobuf.UInt32Value.CreateBuilder().SetValue((uint)prt.recordMethod).Build());
      ```
   
      > #### 这里我不是很理解，这个打包的具体实现是什么样的，目前只是理解为转二进制，然后，这个打包，有标志位？
      
      
   
   ![image-20260804143438976](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260804143438976.png)
   
   
   
   相当于之前与mes通信，利用C#构造JSON数据一样。
   
   **protobuf解包**
   
   1. ToCommonStep.DecodeRecordCommon(BTSPLUS.TProtoStepRecord pro, StepPrtItem Prt)中
   
      ```c#
              //解包 RecordMethod
              if (pro.HasRecordMethod)
                  Prt.recordMethod = (SystemSet.RecordMethod)pro.RecordMethod.Value;
      ```
   
      > #### **这里的标志位pro.HasRecordMethod我也不知道是什么，**
      
      ```
      就是中位机给回复的字段，用于判断当前中位机是否支持这个功能。封装在proto.dll包里
      ```
   
   
   
   **回显**
   
   1. StepHead.listView1_MouseDoubleClick中
   
      ```c#
                                  string recordMethodText = Step.WholePrt?.recordMethod == SystemSet.RecordMethod.Sync
                                      ? "同步基准" : "独立基准";
                                  wnd.ListPrt.Add(string.Format("记录条件模式:\t{0}", recordMethodText));
      ```
   
      这里其实应该这个把东西封装到otherValue.GetAllParamStr()里的。
   
   
   ### 单工步检测条件增加功能中位机版本检测
   
   1. device.zwjFunc 的enum EnumZwjVer中添加
   
      ```
                  /// <summary>
                  /// 电压/电流/时间间隔记录条件执行逻辑  
                  /// </summary>
                  Ver72,
      ```
   
      ```
       /// <summary>
       /// 电压/电流/时间间隔记录条件执行逻辑
       /// </summary>
       public bool EnableVoltCurrTimeRecordLogic
       {
           get
           {
               return EnableVer(EnumZwjVer.Ver72);
           }
       }
      
      private bool EnableVer(EnumZwjVer v)
      {
          if (v < EnumZwjVer.Ver24 && Common.DevType.IsPlus(DevType))                
              return true;//从24开始，8.X开始添加兼容标识
          if (_bitVer.Count > (int)v && _bitVer[(int)v])
              return true;
      
          return false;
      }
      ```
   
      > #### 这里我也不是很清楚。*OK*
   
      ```
              public List<byte> ListZwjFunc
              {
                  get { return _listZwjFunc; }
                  set
                  {
                      _listZwjFunc = value;
                      _bitVer = new BitArray(value.ToArray());
                  }
              }
      这个是device.zwjFunc下的一个list,然后就是跟中位机通信的时候他对这个表进行更新。
      
      dev.ListZwjFunc = listZwjFunc;
      
      右键启动的时候，进入step.check里面对工步进行检测。把记录条件判断映射到工步中。
      ```
   
   2. Step.check工步检测中新加函数
   
      ```c#
              /// <summary>
              /// 电压/电流/时间间隔记录条件执行逻辑：配了 Sync 模式必须 V72
              /// </summary>
              private static void CheckZwjVerVoltCurrTimeRecordLogic(Step step, StepItem stepItem, Device dev, List<int> listSubStep)
              {
                  if (dev == null || dev.EnableVoltCurrTimeRecordLogic)
                      return;  // 中位机支持 V72，不需要告警
      
                  if (stepItem.Prt == null || stepItem.Prt.recordMethod != SystemSet.RecordMethod.Sync)
                      return;//独立模式
      
                  step.ListCheckErr.Add(new StepErr(true, SysStepLimit.type.VoltCurrTimeRecordLogic,
                      GetStepIDStr(listSubStep, stepItem.StepID), stepItem.StepTypee));
              }
      ```

   3. #pragma warning restore IDE1006 // 命名样式
              {
   
      中添加
   
      ```c#
                  /// <summary>
                  /// 电压/电流/时间间隔记录条件执行逻辑
                  /// </summary>
                  VoltCurrTimeRecordLogic,
      ```
   
      > #### 这个什么命名格式我也是蒙蔽的|屏蔽编码器报错用的
   
          ```c#
          #pragma warning disable IDE1006 // 命名样式
          // 这里可以写不符合命名规范的代码
          var myVar = 123;
          #pragma warning restore IDE1006 // 命名样式
      
      
      ​    
      
          ```
      
   4. Step.check Debug 发现**`stepItem.Prt.recordMethod` 在检测阶段永远是 Independent**，
   
      因为赋值只在 `StepToProt`（发送阶段），而 Check 跑在更早的开始前阶段。
   
      经过多轮方案对比，最终找到**零侵入最优解**：
   
      - 项目已有现成同步模板 `MergeSysSetStepGlobalPrtToStepItem`（Step.Merge.cs:2171），已遍历 ListStep + 递归 SubStep，就在做 `stepItem.XXX = sysSet.YYY`
      - **只需在它的 foreach 里加一行**：`stepItem.Prt.recordMethod = sysSet.recordMethod;`
   
        
   
      > 画出右键启动到与虚拟中位机通信的图示：MainFrame.Chlview OnRigthMenu  OnMenuStartSingle
   
      一直卡在OnTimer这个方法里面循环。
   
      主线程
   
              protected override void WndProc(ref Message m)
              {
                  base.WndProc(ref m);
                  switch (m.Msg)
                  {
                      case NativeMethods.WM_SYSCOMMAND:
                          WmSyscommand(ref m);
                          break;
                  }
              }
      
      
      
      Program.cs里面构建NamedPipeClientStream结合StreamWriter进行write("show")
      在mainForm里面对通道进行监听。
      
      
      
      # 0812MAC版本测试
      
      > ### UI界面未显示问题 以下三个按钮未显示。
      
      功率，
      容量保持率
      实时曲线。
      ![image-20260812134256460](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812134256460.png)



> ### 窗口最小化失败

![image-20260812134411882](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812134411882.png)

> ### 中位机搜索 窗口点击关闭窗口 界面卡死

![image-20260812134722304](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812134722304.png)



> ### MAC导出工步文件  回显异常 +设置值回写不对

记录条件写入异常：
仅有时间记录条件且值恒为30s.初步判断是UI设置的值无效。

![image-20260812144303368](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812144303368.png)

![image-20260812135739848](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812135739848.png)

![image-20260812140736777](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812140736777.png)

​			时间间隔，我设置的为10，它这里显示为30，其他几个就不显示。

导出xml文件用window客户端打开同。
![image-20260812142209985](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812142209985.png)



> ### MAC客户端添加Win服务器UI显示异常

![image-20260812154756468](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812154756468.png)



> - [x] #### 多端 通道信息参数对比  （正常）

![image-20260812161817724](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812161817724.png)

​	![image-20260812161847561](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260812161847561.png)

#### DBC 如果DBC 用于检测接收到的CAN报文是否符合某种逻辑。

> # 0817任务 售前需求SJ-011681 S6-庄丽虹 深圳安培时代  IMS对接

```c#
描述：每个通道一个夹具
从IMS获取启动信息，测试结果上抛，过站
```

![需求图](C:\Users\Administrator\AppData\Roaming\DingTalk\d571cafa570ac2ed3145_v3\resource_cache\de\de7b18c248e093644e6e386de83af61b.png)

1. D:\work\BTSClient8.0_BTS83\Common\SysSet\SystemSet.StartMode.cs 

![image-20260817103046099](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260817103046099.png)

![image-20260817114623192](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260817114623192.png)

> 待完成的项：设计安培时代的UI，完成UI到数据模型的绑定。以及用户切换界面我可以正常显示。
>
> 看懂如何添加PLC,mes消息配置，如何设备信息上报，上传测试消息这些等等。

> # 0818学习一个如何看代码：

**先别碰代码：No Code First**

直接扎进代码如同跳进黑洞。正确的顺序是：

> **技术简介 → 使用 → 原理 → 代码 → 实践**

比如你接手一个 BTS 测试系统，先搞清楚：

- 它整体是干什么的？（设备测试 + 数据上报）
- 有哪些核心模块？（客户端、IMS服务端、通信协议）
- 数据从哪来、到哪去？

这一步花 10-20 分钟看 README、设计文档或问同事，能省后面几小时的迷茫。

------

### 代码走读六步法

这是从"上帝视角"到"庖丁解牛"的渐进过程：

#### Step 1：画"地形图"（模块框架）

打开项目，第一件事不是看代码，而是：

- 看顶层目录结构，圈出核心模块
- 读构建配置文件（如 `.sln`、`pom.xml`、`Makefile`），依赖链就是阅读的"高速公路"
- 用 `tree` 命令输出目录树，快速建立全局认知

#### Step 2：三明治架构分析

从两侧向中间层靠近：

- **外层**：入口点（按钮事件、API接口、定时任务）
- **内层**：核心数据结构和业务模型
- **中间层**：连接两端的业务逻辑（最后再看）

#### Step 3：理清线程与通信

搞清楚程序是单线程还是多线程，模块之间怎么通信（HTTP、消息队列、共享内存等）。

#### Step 4：解剖数据结构

**数据结构是系统的"骨架"，函数只是操作骨架的"肌肉"。** 把核心结构体的字段查清楚，你已经读懂了系统一半的设计意图。

#### Step 5：跟踪数据流

选一个最典型的业务场景（比如"设备开机上报"），用 IDE 的"跳转到定义"和"查找引用"功能，在纸上画出调用链。深度控制在 3-4 层，先画主干，叶子节点留待以后填充。

#### Step 6：破解核心流程

重点狙击**异常处理**和**日志**。正常路径往往被过度设计模式包装得晦涩，但 `catch` 块和日志字符串里藏着最直白的业务约束。

------

### 两个学习心法

| 心法       | 适用场景                     | 做法                             |
| :--------- | :--------------------------- | :------------------------------- |
| **海绵式** | 初期没认知，需要建立全局理解 | 广泛阅读，不求甚解，先建立印象   |
| **沙漏式** | 有了一定认知后，带着问题深入 | 聚焦某个问题，深挖到底，再收回来 |

初期用海绵式建立认知，问题进阶后用沙漏式精准突破。

------

### 实用小技巧

- **带着问题读**：比如"这个设备开机后到底发了什么请求？"，比漫无目的地看效率高 10 倍
- **善用 Git 历史**：`git log --oneline` 看哪些文件改动最频繁，那些就是核心文件
- **5 分钟法则**：如果你无法在 5 分钟内说出"这段程序读取什么输入，产生什么输出"，说明你还没找到正确的入口
- **借助 AI**：把看不懂的代码段贴给 Codex 或 ChatGPT，让它帮你解释逻辑和调用关系，比自己硬啃快很多

------

### 一句话总结

> 从大到小，从外到内，从数据到逻辑，带着问题读，画着图读。
> 我发现从前往后读一段后，也得从后往前读查看调用层次。
> 从前往后读是从UI开始，ui到动作函数的绑定逻辑。
>
> 从后往前具体的实现函数到他的调用。
> 



> **启动到产线窗口显示：** 

D:\work\BTSClient8.0_BTS83\BTS\MainFrame.cs     .MainFrame()构造函数中没找到如何进行产线模式的界面加载。

D:\work\BTSClient8.0_BTS83\BTS\MainFrame.cs   .      private void InitWnd()的InitWndMiniCell（）函数加MiniCellWndInit（）初始化产线窗口显示。


D:\work\BTSClient8.0_BTS83\BTS\MiniCell352\MiniCellConfigWnd.cs   ._listAllParms 保存产线模式的窗口信息。

> autolineUI逻辑到函数：  

UI界面的
![image-20260818143152604](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260818143152604.png)
点击后：
进入D:\work\BTSClient8.0_BTS83\BTS\MiniCell352\MiniCell.cs  的 BtnConfigSetting_Click中 进入 BtnConfigSetting_Autoline（) 界面会卡在if (wnd.ShowDialog() == DialogResult.OK)等待用户把信息输入进去，然后会把窗口的配置信息保存到AutoLinee里面

```csharp
                if (wnd.ShowDialog() == DialogResult.OK)
                {
                    AutoLinee.Config = wnd.SysConfig;
                    ConfigVariable.Instance.ConfigPlus = wnd.ConfigPlus;
```


MainFrame.cs中MiniCellWndInit()实现 _miniCellWnd = new MiniCell352.MiniCell("6_1", _sysConfig);窗口初始化。

> ## 0819BTS复用MiniCell窗口的流程。//形成一个config文件

1. 在D:\demo\Common\SysSet\SystemSet.StartMode.cs  .StartMode枚举里添加IMS_LB之后。

2. 在D:\demo\Common\SysSet\SystemSet.StartMode.cs . Text()函数添加分支，返回值。

3. ```c#
   D:\demo\BTS\MainFrame.cs .InitWnd()中如果当前产线是自动产线模式后:
   
   . InitWndMiniCell() 
   
   .MiniCellWndInit() 会根据当前启动模式启动不同的MiniCell构造函数
   
   .Init()
   .InitAutoLine()
   .AutoLinee = new AutoLine.AutoLine(_configFileName, _sysConfig)
   . _config = AutoLineSysConfig.LoadConfig(_configFileName);//形成最终形成的实际文件"AutoLineSysConfig.iconf"
   ```

4. > ### 流程2：UI根据启动模式在D:\demo\BTS\MiniCell352\MiniCellConfigWnd.cs 中加载不同的配置UI.

   ```c#
   ConfingWnd_Load//窗口加载文件
   .InitVisbleByStartMode()
   /////根据不同的启动模式加载不同的窗口。
   . AddTable(Resource.DevicePara, _configDevInfo);
     
   //.private void AddTable(string strName, AutoLineConfigForm wnd)//传入str,和一个窗口。
   ```

> 搞懂mes通信的流程

我想尝试一下之前学的那个理论，由UI读到DTO,然后从DTO顺着调用到UI.



工位：会更加启动模式加载不同的窗口。MiPostListConfig 和SelectCatlParam

![image-20260819150307710](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260819150307710.png)

双击URLtextbox,设置MES网址：

```
D:\demo\BTS\MiniCell352\Config\MESURL\SelectMesUrl.cs
SelectMesUrl_Load
.UpdateTable()//根据启动模式 来配置不同的MES接口结合。并且实例化第一列字符串显示到UI上。

D:\demo\BTS\MiniCell352\Config\MESURL\SelectMesUrl.cs
.btnXOK_Click（）实现输入ui信息的绑定。
```

![image-20260819165036139](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260819165036139.png)









> 今天靠自己解决了一个BUG：DirSelectMesUrl是一个字典，对他赋值的时候一直报错，报DirSelectMesUrl为NULL,未将对象引用到他的示例。原因是  public Dictionary<string, string> DirSelectMesUrl { get; set; } 实例字段定义的时候未初始化。建议就是下次可以直接初始化。



> 0824摸清为什么表格上没显示状态：



> <img src="C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260824093929641.png" alt="image-20260824093929641" style="zoom:50%;" />

自己看了好一会，感觉还是有点懵逼。
打算从UI路线去出发。

```
控件容器：
-->panelFixtureStatus
包含：dataGridViewFixtureStatus
```

![image-20260824112251625](C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260824112251625.png)

刷新窗口，

```c#
            if (panelFixtureStatus.Visible)
                dataGridViewFixtureStatus.Invalidate(dataGridViewFixtureStatus.ClientRectangle);
//control的Invalidate方法我还没用过。
```

刷新窗口到下面，代码不知道怎么执行了。

不能太执着于细节，看的我头很晕。

我之前窗口没刷新是因为：

```
D:\demo\BTS\MiniCell352\MiniCell.cs
.DataGridViewFixtureView_CellValueNeeded_Autoline
添加一个
            else if(SystemSet.IsIMS(_sysConfig.sysSet.StartModee))
            {
                dataGridViewFixtureView_6_1ValueNeeded(cell, col, e);
            }直接复用6_1项目的函数。
            
       
```

这个功能分了两部分：

```c#
定时器刷新+CellValueNeeded 事件

1.定时器刷新功能：
D:\demo\BTS\MiniCell352\MiniCell.cs
.RunThread（）
.RefreshView()
.if (panelFixtureStatus.Visible)
  dataGridViewFixtureStatus.Invalidate(dataGridViewFixtureStatus.ClientRectangle);
Invalidate它只是标记控件需要重绘，触发 Paint 事件。

2.CellValueNeeded处理程序：

D:\demo\BTS\MiniCell352\MiniCell.Designer.cs 
.this.dataGridViewFixtureStatus.CellValueNeeded+= new      System.Windows.Forms.DataGridViewCellValueEventHandler(this.DataGridViewFixtureView_CellValueNeeded);//绑定DataGridViewFixtureView_CellValueNeeded处理程序。

. DataGridViewFixtureView_CellValueNeeded_Autoline(e, col, cell);//产线模式分支


.dataGridViewFixtureView_MiniCellValueNeeded(cell, col, e);//状态机根据不同启动模式，进入不同的CellValueNeeded事件预处理函数

. switch (col.ColType)
 {
  case PlcStatus.type.PlcConnectStatus: OnMiniCellFixOnlineCellValueNeed(cell, e); break;
//这里感觉要多写一些，
//col这里的col 是一个FixDataGridViewCol类，继承DataGridViewTextBoxColumn，且多了一个ColType，相当于列属性。
//然后switch这块，根据不同的ColType，也就是列属性进入不同的处理函数，

.e.Value = Resource.disconnect;//最后在OnMiniCellFixOnlineCellValueNeed对e.value赋值。

```

待搞懂的第二件事：就是这个列名是怎么来的



<img src="C:\Users\Administrator\AppData\Roaming\Typora\typora-user-images\image-20260825111026501.png" alt="image-20260825111026501" style="zoom:50%;" />

> ## 0825刚刚看到一个手写一个事件通知类去通知PLC状态更新：

```c#
1.先定义一个事件类继承EventArgs

 public class PlcStatusChangedEventArgs : EventArgs
 {
     public PlcStatusChangedEventArgs()//构造函数
     {

     }
     public PlcStatusChangedEventArgs(int nFixID)
     {
         FixID = nFixID;
     }

     /// <summary>
     /// 夹具号
     /// </summary>
     public int FixID { get; set; } = 0;
 }
 //继承EventArgs类的同时，添加int属性代表加的是那个夹具号。
 
 2.定义一个委托，去承接这个事件类。：

 public delegate void PlcStatusChangedEventHandle(object sender, PlcStatusChangedEventArgs e);
//这个我也不是很理解，

3.在使用类里添加这个属性

public event PlcStatusChangedEventHandle PlcStatusChanged;

4.事件绑定PLC状态更新函数（就是一个线程来开一个while循环，一直去查询plc的状态）；

 AutoLinee.PlcStatusChanged += AutoLine_PlcStatusChanged;

```

> ## 0826pratise 想结合事件通知和CellValueNeeded事件去实现一个表格和一个按钮。按钮点击一下，表格里的一列数字都加1；使用Invalidate。

```c#
//已经实现
三个部分组成：
1.dataStore:数据模型：定义一个 Dictionary<string, int> _dataStore 类型的字典，Key代表列名。

2.MyEventArgs 继承EventArgs，添加一段 MyCoulumns 列名属性。
//MyCoulumns方便后续直接按照列名去传入参数。

3.public delegate void MyButtonClickEventHandle(object sender, MyEventArgs e);
//定义一个委托，去定义事件传递的信息是什么

在form.cs中，添加表格，和绑定事件后，主要干了这几件事。
1.绑定cellvalueNeeded事件：这里只做数值绑定，根据DataGridViewCellValueEventArgs.参数的columnIndex属性对每一列进行绑定值。
2.委托绑定函数Dowork：对数据源对应列的值进行++操作。
3.btn_click实现激活委托：这里根据cb_box下拉框的选择，选择不同的字符串作为列名参数去构造MyEventArgs。然后//MyButtonClickEventHandle.invoke(this,MyEventArgs);

    
0831设计思想就是：
定义一个数据层。
    然后用户端就是winform的UI,
接下来就是执行逻辑层。
UI操作到数据层更新的通知靠自定义事件MyEventArgs完成。
    接下来就是细节问题，要思考的是这个数据层怎么去定义，
    UI层摆那些控件：一个按钮和一个表格一个下拉框。（优先级最高）：
    逻辑层如何构建？如何沟通UI层和数据层。
我现在要实现的功能就是下拉框来选择列，按钮来实现每一列的数值递增。
数据层：
    就可以用dic<string,int> 的字典
UI层：
    就是下拉框和按钮需要弄。
    按钮：button_click利用实例化EventsArg(e.MyCoulumns),利用下拉框的选择，去实例化不同的MyCoulumns列参数。然后传入委托绑定函数dowork()里面去更新数据层的值。dataStore._dataStore[e.MyCoulumns]++;
    

逻辑层：
    定义委托events事件
    委托事件绑定函数。switch 实现e.value的赋值。(这里我才发现他跟我想的不太一样，本质上他会一直对每个列进行遍历，只不过加了switch是对e.value的值赋值不同而已)
    
    
```



> 0827BTS如何进行MES接口进行通信。我目前只看到了配置mes接口的UI相关的东西。还没看到mes通信相关的函数。
>
> 还有plc进行通信配置的地方。
>
> 还有mes信息日志窗口未配置。



```
害，超级乱呀，
```

![image-20260828171921990](C:\Users\Administrator\Desktop\work\doc\image-20260828171921990.png)

> ## 0831 回顾一下之前写的那个单一入口程序启动以及程序多开使主程序窗口置顶。

```csharp
目标就是实现避免程序多开。
这里分层就全是逻辑层。
程序启动时，先利用固定管道名称实例化一个NamedPipeServerStream管道开启服务器，监听连接，并展开通信。
	如果实例化成功说明是第一次打开程序。就创建窗口对象，进行主程序。
	如果实例化失败，说明这个管道已经被使用，将主窗体置顶即可。
我感觉那个读取字节流，show命令的根本不需要就行。
但是可以进行扩展。在这个地方进行命令扩展，扩展关闭软件什么的命令。
主要就是管道通信以及如何读取字节流，并且转为string,
```

> 0831 MES配置信息这个窗口未显示；

```c#
解决了，
D:\demo\BTS\MiniCell352\MiniCell.cs
.dockContainerItemMES.Visible = SystemSet.IsCATL(_sysConfig.sysSet.StartModee)
.IsCATL中添加 mode == StartMode.IMS_LB
我有点担心，这个IsCATL好多地方引用他，不知道会不会影响什么。
```

> 0831很多表格数值未显示

<img src="C:\Users\Administrator\Desktop\work\doc\images\image-20260831153641161.png" alt="image-20260831153641161" style="zoom:50%;" />

<img src="C:\Users\Administrator\Desktop\work\doc\images\image-20260831153721064.png" alt="image-20260831153721064" style="zoom:50%;" />

> 0901学习别人是如何修改添加产线模式godaduster产线模式

Goda_Pack;
UI显示：
<img src="C:\Users\Administrator\Desktop\work\doc\images\image-20260901105523411.png" alt="image-20260901105523411" style="zoom: 67%;" />

配置PLC IP和端口号：(已经添加)
<img src="C:\Users\Administrator\Desktop\work\doc\images\image-20260901105225048.png" alt="image-20260901105225048" style="zoom: 50%;" />

工站配置：（添加）
<img src="C:\Users\Administrator\Desktop\work\doc\images\image-20260901105317700.png" alt="image-20260901105317700" style="zoom:50%;" />

MES设置：（添加）
<img src="C:\Users\Administrator\Desktop\work\doc\images\image-20260901105343285.png" alt="image-20260901105343285" style="zoom:50%;" />

测试项目配置：（添加）
<img src="C:\Users\Administrator\Desktop\work\doc\images\image-20260901105420244.png" alt="image-20260901105420244" style="zoom:50%;" />

```
D:\demo\BTS\MiniCell352\MiniCellConfigWnd.cs
.InitVisbleByStartMode()//通过添加AddTable 来添加代码。

```

> 0901的需求
>
> 获取的信息要填表16项  

![image-20260901143102479](C:\Users\Administrator\Desktop\work\doc\images\image-20260901143102479.png)

```
台账编号（用户输入）；
操作类型（这里是要用户自己选择）是2.1.9.4得请求头参数
通道状态：如何获取？
工步名称(从2.1.9.3获取)


```

```c#
//获取设备绑定接口    获取的信息：
温箱设备编号
测试柜设备编号
样品条码
通道号
```

```c#
//2.1.9.3获取测试名接口 根据台账编号、电芯条码和测试柜设备编号，获取当前可用的测试名列表，用于手动下发测试前的工步选择。
返回：
"id": "1871723746852196354",
            "processCode": "code1871723746852196354",
            "processName": "全流程验证测试",
            "type": "0"
                
工步名称（填表）:
```

```
//2.1.9.4获取测试信息接口
手动向温箱和测试柜下发测试任务，支持开始测试和下发工步两种操作模式；同时获取测试相关信息，用于于条码进行绑定，后续数据上传时进行同步上传。
返回：

流程编号ID
申请单号
测试项ID
样品申请单ID
台账ID
测试信息ID
测试信息层ID
测试项目名称
```

问题点：

> BTS列表模式是什么?
>
> 他这个token已获取时间，我们这边进行判断超过24小时就NG。（是的）
>
> 工步文件是干嘛的？我看后续没用他，（启动测试用的）
>
> 这个操作类型就单纯的进行选择就行。（是的）
>
> 还有这个更新信息与启动测试;启动测试的UI应该干什么，（跟单点启动一样。）
>
> 通道的状态怎么获取？（跟界面上的一样。）

我需要做的事：添加那个UI界面，实现各个接口功能。
如何去构建一个界面，上面有那些功能。

```
//需要做的界面
主界面
登录界面
条码录入界面

//能掌握的功能
右键功能
表格更新
json通信


```

> 处理codex，cc配置问题，老实出问题他。

![image-20260901182931390](C:\Users\Administrator\Desktop\work\doc\images\image-20260901182931390.png)

![image-20260901182940266](C:\Users\Administrator\Desktop\work\doc\images\image-20260901182940266.png)

![image-20260901182947523](C:\Users\Administrator\Desktop\work\doc\images\image-20260901182947523.png)

路由界面：
![image-20260901183016183](C:\Users\Administrator\Desktop\work\doc\images\image-20260901183016183.png)

```
为什么我的本地路由停了还可以，codex还是正常的。可能这才是问题点吧。
```

> 0902上午 
>
> 完成功能：HC模式下，右键菜单栏添加Lims手动启动按钮。

```c#
//添加定义
D:\demo\Common\SysSet\SysConfigParam.RightMenuDefine.cs
定义StartLimsManualHC,
._AllRigthMenuTypes//
添加RightMenuType.StartLimsManualHC,

//字符串与右键点击类型互相映射
 public static string Text(RightMenuType t)
 . case RightMenuType.StartLimsManualHC: str = Resource.Resource.LimsStart + Resource.Resource.Manual; break;
 
  public static RightMenuType TextToRightMenuType(string str)
. case var s when s == Resource.Resource.LimsStart + Resource.Resource.Manual: t = RightMenuType.StartLimsManualHC; break;

//添加右键响应
D:\demo\BTS\CurrentView\ChlViewRightMenu.cs
.OnMenuChlViewOpening
.添加 case RightMenuType.StartLimsManualHC: menuItem.Enabled = OnMenuStartLimsManualHCOpening(sysConfig, client, currChl, listChl, menuItem); break;


//HC模式下修改右键后的右键响应菜单有哪些子项
D:\demo\BTS\MenuBarView\Config\ConfigWnd.Default.cs
.SetDefaultHcConfig()
. sysSet.ListDisplayRightMenu.Add(SysConfigParam.RightMenuType.StartLimsManualHC);//函数中LIMS手动启动子项添加进去。



//响应右键菜单 
D:\demo\BTS\MainFrame.ChlView.cs
.OnRigthMenu
添加
                case SysConfigParam.RightMenuType.StartLimsManualHC:
                    ChlViewRightMenu.OnMenuStartLimsYWDLManual(_sysConfig, _backupUploadConfig, _currentClient, currChl,
                       listChl, listAllChl, _currNode, bProduction);//状态机根据选择的右键子项进入不同分支。
                    break;
.OnMenuStartLimsYWDLManual（启动HC的窗口）。

```

> 0902下午 设计LIMS_HC手动启动模式的3个窗口。
>
> 需要注意的点是：右键时那个单点启动是不是应该隐藏起来。

```c#

//任务进度
startwnd窗口主体(已经完成)
还有登录，以及录入条码窗口。（主体UI已经完成）
就是一些细节需要调整。

//UI待完成的事项：
工步文件导入，显示到UI上，
三个窗体逻辑功能完善
LIMS启动窗口，窗口全窗大时，其他控件随便变大，右键功能。
数据层对接
sql数据存储。

//待完成的事项：
HCLogin：实现员工工号 + 密码登录，调用 /api/login，处理返回 Token，登录成功/失败提示，并把 Token 交回主窗体。
HCBarcodeEntry：支持手输和 txt/csv 导入，做条码格式/重复校验，确定后把条码列表返回主窗体并回填表格。
HcLimsStartWnd：从右键菜单创建时传入当前 Client、SysConfig、选中通道等参数，目前是 new HcLimsStartWnd() 无参创建。
HcLimsStartWnd 登录区：登录/退出状态显示，绿色/红色状态，24 小时 Token 过期检查，未登录时禁用或拦截操作。
HcLimsStartWnd 工步文件选择：调用 Windows 资源管理器，记录本地工步文件路径供启动使用。
HcLimsStartWnd 查询/更新流程：对接 getEffectiveEquipmentRelation、getStepList、startTest/manual，把设备通道、工步下拉、baseInfoId/testDataFilePath/applyId 等回填表格。
行右键“更新/删除”、通道状态显示、启动前字段校验和错误弹窗。
“启动测试”：使用本地工步文件真正调用 BTS 启动，并把 LIMS 绑定信息接入 HC 数据上传链路。
命名整理与编译联调：部分控件还是 textBoxX1/button1 等默认名，后续建议改语义化名称，最后跑一次 BTSClient8.0.sln 编译确认。

```

> 0903 上午把demo修改值文件夹搬到work文件夹里
>
> 完成登录界面的逻辑设计。并且尝试用apifox进行测试（测试成功）；

```
D:\work\BTSClient8.0_BTS83\BTS\Manual\HC\UpChlStatus.cs
.InitHCConfig()
添加登录接口。
 _ = IniFile.Write(strIniPath, "BTS", "LimsLoginUrl", "http://127.0.0.1:4523/m1/8791848-8582605-default/api/login");
```

![image-20260903143212975](C:\Users\Administrator\Desktop\work\doc\images\image-20260903143212975.png)

> 0904下午 这里还要有东西显示：





<img src="C:\Users\Administrator\Desktop\work\doc\images\image-20260903182221750.png" alt="image-20260903182221750" style="zoom:25%;" />



```
//已发现问题，ai待完成任务
HCBarcodeEntry 逻辑
- 手输条码/批量添加
- txt/csv 导入
- 空值、格式、重复校验
- 确定后把条码列表返回给主窗体并回填表格
- 右键删除已录入条码
这里面有些不符合需求文档的地方。
1.不需要在条码录入界面加一个导入文件按钮。（删了）
2.条码的右键功能里要加入：复制，粘贴，删除，导入（对应1中的导入文件功能）。
3.HcLimsStartWnd  也不需要查询设备这个按钮（删了），他应该是用户点击条码录入的按钮之后，直接自动调用接口去把查询信息填进表中，
4.表格信息里好像少了一个序号列（放到第一列）》
5.你录入条码文件的格式是什么？在桌面输出一份让我看一下。
```







<img src="C:\Users\Administrator\Desktop\work\doc\images\image-20260903181131996.png" alt="image-20260903181131996" style="zoom:50%;" />

> 0904 上午对昨天的ai代码。
>
> 他那种设计数据结构的思路需要学习，我自己都想不到。
>
> 还有那个泛型接收回去HC API接口的写法，感觉这种能力是需要锻炼的。

```c#
//利用hashset对元素实现判重
HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
                    if (!set.Add(barcode))
                    {
                        row.Selected = true;
                        dataGridViewNF1.CurrentCell = row.Cells[colBarcode.Index];
                        _ = MessageBox.Show($"条码重复：{barcode}", Resource.error, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
```

> 0904下午：主要功能全部实现，就是一些小功能的优化与确认。
> 主体UI还要改
>
> resource 字段添加
>
> 打通启动测试这部分
>
> 下拉框
>
> 配置文件界面
>
> 



> 0907 上午
>
> 打通了从LIMS启动，到启动测试，到下发工步这一流程。
>
> 待完成：
> 配置UI,
> 主界面UI登录界面移到图标那。
> 下拉框
> 配置测试表格显示那些东西（右键显示那些列）
>
> 还有resource字段多语言显示兼容
> 就是登录禁用其他按钮
>
> 先保证基本功能没问题。

```
            _ = IniFile.Write(strIniPath, "BTS", "LimsLoginUrl", txtLoginCheck.Text);
            _ = IniFile.Write(strIniPath, "BTS", "getEffectiveEquipmentRelation", txtGetEffectiveEquipmentRelationCheck.Text);
            _ = IniFile.Write(strIniPath, "BTS", "getStepList", txtgetStepListCheck.Text);
            _ = IniFile.Write(strIniPath, "BTS", "startTestManual", txtgetStepListInfoCheck.Text);
```

> 0907下午 我感觉现在基本的功能都已经实现完了。
> 剩下就是UI调整。

> 0910 任务完成。
