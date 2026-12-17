# BTSAPI增加迁移指令

> 1. [. 客户端如何与服务器通信](#客户端如何与服务器通信)
> 2. [迁移指令的定义](#迁移指令的定义)
> 3. [CommonInterface.onMove()到下发迁移命令的第一个指令sendMap(#CommonInterface.onMove()到下发迁移命令的第一个指令sendMap(););](#CommonInterface.onMove()到下发迁移命令的第一个指令sendMap();)
> 4. [解析服务器迁移回应回应包](#解析服务器迁移回应回应包。)
> 5. [online如何处理_listMsgToParent网络消息队列](#online如何处理_listMsgToParent网络消息队列)
> 6. xml解析
> 7. 事件订阅
> 8. 网络包的定义
> 9. [多播](#多播)
> 10. [命令模式（设计模式）](#命令模式)
> 11. 网络信息class NetEventArgs : EventArgs

#### #客户端如何与服务器通信

```
//定义PipeStremManager自定义类。内有一个NamedPipeServerStream字段，
// 两个状态读和写。

//解包：D:\work\src\develop\BTSAPI\AipManager.cs 的Decode（object client, string str）
//str就是传入的xml文件，解包后根据cmd命令类型走switch分支
                    case "move":
                        {
                            LogMessage(str, true);
                            PacketMove cmd = new PacketMove(pack);
                            cmd.Decode();//xml映射到PacketMove的字段上
                            strResult = _baseFun.OnMove(cmd);
                            Write(strResult, true, client);
                        }
//这里就是固定格式：自己去定义一个PacketMove的类映射协议定好的xmlg格式（继承PacketBase类）。
//D:\work\src\develop\BTSAPI\CommonInterface.cs _baseFun就是要进行的api的各种操作函数。
.OnMove(cmd)返回字符串。
---------------------我卡是卡在了OnMove怎么写了
具体是Move这个指令是分为什么子指令，他是怎么和客户端通信的？如何去确定------------------



D:\work\src\develop\NetworkBase\ClientCmd.cs
CmdToSvr命令基类：CmdMove继承它。然后它abstract了好几个方法，发送命令，重发命令，发送下一条命令，
D:\work\src\develop\Network\Client.cs 这个类写了一个发送函数protected void SaveCmd(DevType.type devType, int nDevID, CmdToSvr cmd)
本质上就是往一个 Dictionary<uint, List<CmdToSvr>> _dicSendCmdList 发送队列里面加元素，
  if (_dicSendCmdList[nDevUid].Count == 1)
  {
      _dicSendCmdList[nDevUid][0].SendCmd();
  }
然后这个SendCmd还是CmdToSvr基类的发送命令函数。所以我的这里会调用CmdMove重写的sendCmd.就是不知道为什么要加命令数量为1的判断。
```

#### #迁移指令的定义

```
先介绍基类CmdToSvr：
定义31种流程类型，+抽象函数
   /// <summary>
   /// 发送命令
   /// </summary>
   public abstract void SendCmd();
   /// <summary>
   /// 重发命令
   /// </summary>
   public abstract void ResendCmd();
   /// <summary>
   /// 发送下一个命令
   /// </summary>
   public abstract bool SendNextCmd();
   
   //------------------------//
   
public class CmdMove : CmdToSvr //继承CmdToSvr
 private enum Progress
 {
     /// <summary>
     /// 停止测试
     /// </summary>
     StopTest,
     /// <summary>
     /// 拷贝辅助通道映射到新通道(迁移辅助通道模式下)
     /// </summary>
     CopyMap,
     /// <summary>
     /// 重新获取映射
     /// </summary>
     GetMap,
     /// <summary>
     /// 发送迁移后通道映射关系到中位机
     /// </summary>
     SendMap,
     /// <summary>
     /// 设置迁移关系
     /// </summary>
     SetMove,
     /// <summary>
     /// 迁移接续
     /// </summary>
     SetContinue,
     /// <summary>
     /// 删除原有辅助通道映射
     /// </summary>
     DelMap,
     /// <summary>
     /// 重新获取映射
     /// </summary>
     GetMap2,
 }8个子命令。
```

#### #CommonInterface.onMove()到下发迁移命令的第一个指令sendMap();

```
D:\work\src\develop\BTSAPI\CommonInterface.cs
.OnMove(PacketMove pack)
. client.SendMoveChl(from, to, false);//真正的执行迁移指令函数
{
CommonInterface维护一个列表：string是服务器ip,键值是客户端。
private readonly Dictionary<string, Client> _dicClient;
}

//----------------\\

D:\work\src\develop\Network\Client.cs
.SendMoveChl(Channel chlMoveFrom, Channel chlMoveTo, bool bMoveAux)
.{
			//构建cmd命令（他就是2中的CmdMove : CmdToSvr）
            CmdMove cmd = new CmdMove(this, chlMoveFrom, chlMoveTo)
            {
                XmlInfo = Common.MySql.GetXmlInfoFromSql(chlMoveFrom.SvrIP, (byte)chlMoveFrom.DevType, chlMoveFrom.DevID, chlMoveFrom.UnitID, chlMoveFrom.ChlID),
                IsMoveAux = bMoveAux
            };
            SaveCmd(chlMoveFrom.DevType, chlMoveFrom.DevID, cmd);
}
//----------------\\调用client下面的发送命令：其实就是将指令挂到发送队列里面去。
D:\work\src\develop\Network\Client.cs
.SaveCmd(DevType.type devType, int nDevID, CmdToSvr cmd)
{
//_dicSendCmdList：readonly Dictionary<uint, List<CmdToSvr>>
            _dicSendCmdList[nDevUid].Add(cmd);
            if (_dicSendCmdList[nDevUid].Count == 1)
            {
                _dicSendCmdList[nDevUid][0].SendCmd();//发送窗口为1.
            }
}
//这里的sendCmd要跳到他就是2中的CmdMove下面的SendCmd()
{
            SendCurrCmd(_currProgress);
            LastSendTime = DateTime.UtcNow;
            ResendTimes = 0;
}

//SendCurrCmd(_currProgress);//最开始他应该是_currProgress==SendMap
//D:\work\src\develop\NetworkBase\ClientCmd.Plus.cs 的SendCurrCmd(_currProgress)是从sendMove开始的

{
//这里面就是根据当前流程状态去进行不同的操作了。
	_ = SendNetWork.SendCmd(cmd);
}
```

#### #解析服务器迁移回应回应包。

```


D:\work\src\develop\Network\Client.cs
.OnRespSendMoveMap(List<byte> data)
{
 BTSCS.PacketSendMoveMapResp resp = new BTSCS.PacketSendMoveMapResp();
 if (resp.Decode(data.ToArray()) < 0)//解包，解码。
 
List<CmdToSvr.CmdType> listCmdType = new List<CmdToSvr.CmdType>() { CmdToSvr.CmdType.Move, CmdToSvr.CmdType.UpgradeMove };
CmdToSvr cmdToSvr = SendNextCmd((DevType.type)resp.DevType, resp.DevID,
listCmdType, resp.Result);//不明白为什么这里迁移指令只有两个

SendMsgToParent(cmdToSvr, resp, NetEventArgs.type.failedMove, resp.Result, 0, 0); 
}

D:\work\src\develop\Network\OnLine.cs
.SendMsgToParent(CmdToSvr cmd, Packet packet, NetEventArgs.type t,
{
//将网络信息挂到网络消息队列上
 _listMsgToParent.Add(e);
}

```

#### #online如何处理_listMsgToParent网络消息队列

```
现在要搞懂的是给服务器发送指令的流程：
Online.cs
构造函数 开启RunSendMsgParent线程。

RunSendMsgParent：循环调用SendMsgToParent（），
SendMsgToParent：深拷贝_listMsgToParent的网络信息到listMsgToParent，
遍历listMsgToParent所有网络消息。逐个调用this.OnLineMsg(e);

OnLine 内部维护：_listMsgToParent = new List<NetEventArgs>()
构造函数 → 启动线程 RunSendMsgParent()
RunSendMsgParent 死循环：
    1. 锁，把 _listMsgToParent 里面的消息深拷贝出来，得到 listMsgToParent
    2. 清空原队列 _listMsgToParent
    3. 遍历拷贝出来的每一条 e（NetEventArgs）
    4. 执行 this.OnLineMsg(e);
    
然后就是：
OnLineMsg函数绑定的函数是：OnApiNetMsg函数，
{


}
里面就是根据网络消息类型对应的各种操作了。
```

#### #多播

```
D:\work\src\develop\Network\NetEventArgs.cs// 定义一个委托

.public delegate void NetMsg (NetEventArgs e);// 传入一个 NetEventArgs 网络信息参数

//public abstract class OnLine : IDisposable  OnLine 去实例化这个事件

D:\work\src\develop\Network\OnLine.cs

.        public event NetMsg OnLineMsg;

// 不同的子类继承 Online 这个接口给这个事件绑定不同的函数

client.OnLineMsg += OnApiNetMsg;
public static void OnApiNetMsg (NetEventArgs e)

{switch:
case：这种结构
}


他这个网络信息 NetEventArgs 的定义很有意思：

{
枚举消息类型；
服务器，
设备类型，
网络连接对象：public OnLine Client {get; set;} = null; 这种写法不是循环引用了？
        public object Msg1 { get; set; } = null;

        /// <summary>
        /// 消息参数2
        /// </summary>
        public object Msg2 { get; set; } = null;

        /// <summary>
        /// 消息参数3
        /// </summary>
        public object Msg3 { get; set; } = null;

        /// <summary>
        /// 消息参数4
        /// </summary>
        public object Msg4 { get; set; } = null;

        /// <summary>
        /// 消息参数5
        /// </summary>
        public object Msg5 { get; set; } = null;
全是 object
}
一个类是可以在自己内部定义一个自己的对象。
```

#### #命令模式

```
命令模式有4个参与角色

Command
是一个接口，定义一个命令

ConcreteCommand
具体的执行命令，他们需要实现Command接口

Receiver
真正执行命令的角色，那些具体的命令引用它，让它完成命令的执行

Invoker
负责按照客户端的指令设置并执行命令，像命令的撤销，日志的记录等功能都要在此类中完成
```

### 服务器通信这块解析

> #### 委托和事件之间的关系|如何定义一个委托
>
> ```
> 委托=类型，事件是委托的示例
> 两种定义方法
> 1.
> public event Action<NetMsgEventArgs> OnLineMsg;
> 2.
> //声明委托
> public delegate void NetMsg(NetMsgEventArgs e);
> 
> 
> //定义方法
> public event NetMsg OnLineMsg;
> 
> //调用
> OnLineMsg?.Invoke(e);
> ```
>
> **为什么BTS要搞一个public event NetMsg OnLineMsg;委托**
> public delegate void NetMsg (NetEventArgs e);// 传入一个 NetEventArgs 网络信息参数
>
> ```
> BTS现在是这样子搞的?
> 定义OnLineMsg委托。
> 根据业务层逻辑，订阅到不同的动作函数。
> //调用时机
> 将通信过程产生的所有NetEventArgs 信息加入到_listMsgToParent列表里面然后开循环去一个一个去调用。
> foreach (var e in listMsgToParent)                // ← e 就是这里
> {
>     this.OnLineMsg(e);                            // 逐条派发给订阅者
> }
> ```
>
> **调用之后去干什么？以BTSAPI的获取预约暂停和下发迁移指令为例子**
>
> ```
> //背景 客户端订阅api消息
>  client.OnLineMsg += OnApiNetMsg;
>  //this.OnLineMsg(e); 调用后
> BTS的OnApiNetMsg是一个switch 分支，不同的网络消息对应不同处理函数。
> //以获取预约暂停为例子
> 
> if (e.Msg2 is PipeAPI.ApiManagerBase api)
> {
>     api.OnActionResultObject(listChl, reserve);//将获取预约暂停执行结果写回到DicActionFinished，
>                                                        //DicActionResultObject 
>                       
> }
> 因为调用线程还在阻塞着等待服务器的回复结果
> ```
>
> 

