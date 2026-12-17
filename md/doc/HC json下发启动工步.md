# HC json下发启动工步

> [本次bug](#bug)
>
> [下发json转工步流程](#下发json转工步流程)

##### #bug

```
问题原因：
D:\work\src\develop\Common\Step\ExpressionParam.cs
 

 public bool RecompileExpression()
 {
     try
     {
         if (ExpParam == null || string.IsNullOrWhiteSpace(ExpParam.DisplayExp))
             return true;

         return ExpParam.CompileExpression();
     }
     catch (Exception ex)
     {
         LogFile.LogErr(ex.ToString());
         return false;
     }
 }
  /// <summary>
  /// 获取编译表达式
  /// </summary>
  /// <returns></returns>
  public bool CompileExpression()
  {
      try
      {

          Exp = GetExpression(ListItem, StepEnum.ExpressionTextTypes.CompileText);
          return true;
      }
      catch (Exception ex)
      {
          LogFile.LogErr(ex.ToString());
          return false;
      }
  }
        /// <summary>
        /// 获取表达式
        /// </summary>
        /// <param name="listItem"></param>
        /// <param name="t">表达式文本类型</param>
        /// <returns></returns>
        private static string GetExpression(List<ExpressionJoinItem> listItem, StepEnum.ExpressionTextTypes t)
        {
            try
            {
                if (!listItem.Any())
                    return string.Empty;

                StringBuilder strExpression = new StringBuilder();
                foreach (ExpressionJoinItem item in listItem)
                {
                    switch (t)
                    {
                        case StepEnum.ExpressionTextTypes.DisplayText: strExpression.Append(item.GetDisplayName()); break;
                        case StepEnum.ExpressionTextTypes.CompileText: strExpression.Append(item.GetCompileName()); break;
                        case StepEnum.ExpressionTextTypes.PrecompileText: strExpression.Append(item.GetPrecompileName()); break;
                    }
                }

                return strExpression.ToString();
            }
            catch (Exception ex)
            {
                LogFile.LogErr(ex.ToString());
                return string.Empty;
           
如果ExpParam为非空，而listItem为空，则直接复制Exp为空。
```

### #下发json转工步流程

> 目前看了一天代码就是分为下面几个部分
>
> 1：json约定
>
> 2：DTO
>
> 3:hcjson转工步
>
> 4：工步检测
>
> 5：client下发

#### hcjson转工步

> 主要是参考这个工步配置的防呆逻辑：
> 设备是否存在防呆
>
> 流程：
>
> | 序号 | 函数                                                         | 作用                                                         |
> | ---- | ------------------------------------------------------------ | ------------------------------------------------------------ |
> | 1    | Common.Step step = new Common.Step();                        | 定义新工步                                                   |
> | 2    | step.Scale = 10;                                             |                                                              |
> | 3    | LoadJsonStepForHC(hC_JsonStep, step, out string strErrMsg)<br />.LoadGlobalConfig(hC_JsonStep.globalConfigList, step);<br />.LoadRealStep(hC_JsonStep.stepInfoList, hC_JsonStep.globalVariablesList, step, out strErrMsg); | json解析全局保护配置,<br />解析全部工步信息                  |
> | 4    | step.StepFileName = _processName;                            | 工步名字赋值                                                 |
> | 5    | step.SaveXmlInfo();                                          | 我理解是工步转xml,<br />保存xml信息,在合并保护参数之前执行   |
> | 6    | step.MergeWholePrt();                                        | /// <summary><br/>        /// 合并保护参数<    /// 合并全局高级保护参数到单工步保护参数\       优先级顺序：       <br />/// 1 单工步高级保护参数<br/>        /// 2 单工步保护参数<br/>        /// 3 全局保护参数<br/>        /// 4 全局高级保护参数          </summary> |
> | 7    | step.AllDevTypeStepMerge(congfig.sysSet); ////1.X 2.X 4.X 5.X 8.x所有设备类型都需要合并的工步参数及保护 | /// 适用于1.X 2.X 4.X 5.X 8.x设备类型<br/>        /// 合并工步参数及保护<br/>        /// 合并真正意义上的全局保护<br/>        /// 合并外部设备转换器保护参数 |
> | 8    | if (step.StepGlobalPrt != null)<br/>            {<br/>                step.StepGlobalPrt.CycleType = new StepGlobalPrt.CycleStatistics<br/>                {<br/>                    T = Common.Nda.Curve.CycleMode.CC_DC<br/>                };<br/>            } | 修改循环统计方式                                             |
> | 9    | 定义                    BarcodeDefine bar = new BarcodeDefine();<br/>                    StepDefine spd = new StepDefine(); |                                                              |
> | 10   | bar.Barcode = item.barcode;<br/>                    spd.DevID = bar.DevID = ushort.Parse(devKey[0].Split('_')[2]);<br/>                    spd.DevType = bar.DevType = (byte)type;<br/>                    spd.UnitID = bar.UnitID = byte.Parse(item.alleyway.Split('-')[0]);<br/>                    spd.ChlID = bar.ChlID = byte.Parse(item.alleyway.Split('-')[1]); | 设备号，通道号，单元号赋值                                   |
> | 12   | string strStart = CheckChlStart(type, bar.DevID, bar.UnitID, bar.ChlID, out Channel chl); | 检测通道                                                     |
> | 11   | !CheckStep(chlStep, chList, client, _sysConfig, out strFailmsg)<br />chlStep：就是下发json对应的工步<br />chList一个工步对应的通道列表 | 工步检测                                                     |
>
> 

| ***\*参数名\****         | ***\*数据类型\**** | ***\*参数类型\**** | ***\*是否必填\**** | ***\*说明\****                                               |
| ------------------------ | ------------------ | ------------------ | ------------------ | ------------------------------------------------------------ |
| 1.req                    | body:入参对象      | body               | Y                  | req                                                          |
| 1.1.equipmentControlList | array:入参基础对象 |                    | Y                  | 设备控制对象list                                             |
| 1.1.1.eleEquipmentCode   | string             |                    | N                  | 测试柜设备编号                                               |
| 1.1.2.actType            | string             |                    | Y                  | 动作 11-上柜 12下柜 13入炉 14出炉 20-暂停测试 30-接续 40-重测 50-测试完成 |

```
                var listresReq = from f in resReq.equipmentControlList
                                 group f by f.actType into newtable
                                 select newtable;
 foreach (var Info in listresReq)
 {
     int nType = int.Parse(Info.Key);
     if (nType == (int)StartInfo.Start)
     {
         if (resReq.equipmentControlList == null || resReq.equipmentControlList.Count == 0)
             return str;
         using (FuncTime funcTime = new FuncTime(nameof(SendStart), 100, true))
             SendStart(Info, resReq.busNo, listStartInfo);
     }
     else if (nType == (int)StartInfo.Continue)
     
     就这个linq表达式还是有点东西。
```

