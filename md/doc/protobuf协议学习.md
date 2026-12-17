# protobuf协议学习

> ### 背景
>
> 他是为了解决json,xml二进制传输冗余的问题,也就是传输的过程中不需要像json那样子加字段名称。

### 是什么

> 1.wire type 
>
> wire type 0：Varint（int32/uint32/bool/sint32…）
>
> wire type 1：64 位定长（fixed64、sfixed64、double），**固定占 8 字节**
>
> wire type 2：长度前缀（string、bytes、嵌套 message）
>
> wire type 3：起始组（deprecated，废弃，不用管）
>
> wire type 4：结束组（deprecated，废弃，不用管）
>
> wire type 5：32 位定长（fixed32、sfixed32、float），**固定占 4 字节**
>
> 2.消息的特性 repeated packed 数组
>
> 3.负数（sint32 /sint64，ZigZag 编码）
>
> 4.[结合项目学习]()
>
> 

### 1.wire type |varint概念介绍

```
protobuf协议使用
他先是定义一个协议吧，
大概是这样的
message Myname
{
  string name = 2;
  int32 id = 1;
  int32 age = 3; 
}
他后面是字段编号
他的组成是：
tag+长度（可有可无）+真实数据
wire type 一共有 6 种，值可取0-5；
然后引入了一个概念是varint编码。
tag的二进制流计算是这样子（以id为例子），int32对应的是wire type 0的编码，
tag+真实数据
1.将1<<3位，1000
2.按位或|上wire type编码也就是0，1000
3.varint 规则：每次取低 7bit，最高 bit 是续位标记（1 代表还有后续字节，0 代表结束）
3.因为tag的取值单位是字节，所以其为0x08,
4.这时候在拼上id对应的数值，假如是254，得出最终传输的二进制字节为0x08,0xFE 0x01.

另外我还知道一种是tag+长度+真实数据。对应string类型。

字段编号对应的值进行二进制流转换时：只对数值进行varint编码，string字符串好像不动。

```

### 2.repeated packed 数组

```protobuf
repeated 是在定义protobuf结构体时的一个定义。
message Myname
{
  string name = 2;
  int32 id = 1;
  repeated int32 nums = 5; // nums是int32数组，可以存多个数字
}
他就是C#里的list<T>;
和什么相关？
与他相关的是tag,分两种情况：共享一个tag,还有各论各的，

情况 1：基础数值类型（int32、bool 等），默认打包 (Packed)，protobuf3 默认开启
打包模式：只出现 1 次 tag，先写总长度，后面连续放所有元素的 varint
结构：tag(varint) + 总长度(varint) + 元素1 + 元素2 + 元素3

情况 2：不打包（旧版 protobuf2，或者手动关闭 packed）
每个元素单独带一套完整 tag
结构：tag + 10，tag +20，tag +30，三个独立字段，同一个字段编号 5。
```

### 3.负数（sint32 /sint64使用ZigZag 锯齿编码）

> 异或^:相同为 0，不同为 1
> 左移，右移：不管正数、负数，左移，右边空位永远补 0，右移的时候，左边补**符号位**

```protobuf
为什么？
计算机的存储方式是用补码进行存储，对于负值，比如说是-1，值很小，但如果用varint传输时，代价确实很大。所以用ZigZag把负数映射成无符号正数，让绝对值小的负数，编码后数字也很小，varint 只需要很少字节

是什么？
ZigZag 锯齿编码：
编码（int32 → uint32）：
n是原来的有符号数
zigzag = (n << 1) ^ (n >> 31)

解码（uint32 → int32）：
n = (zigzag >> 1) ^ -(zigzag & 1)

特点：
负数 → 变成奇数；正数 → 变成偶数
-1 → 1，-2→3，-3→5……
1→2，2→4，3→6……

怎么用定义负数直接用sint32就可以了。
```

### 4.结合项目学习

> 1. 例子
>
> 2. 结合ai，打通利用protoc和protoGen（proto2.x）
>    自写proto 文件——>生成对应的C#代码。
>    对比proto编码和json编码，序列化到反序列化的时间优势
>
>    同时，proto更新迭代也是有很大的优势

###### 1.例子

> optional：这个字段**可以存在，也可以不存在**。序列化的时候，如果值等于 default 默认值，**默认不会打包进二进制流**。
>
> `required`：**必填字段**

```protobuf
时间的定义
message ProtocTime
{
    optional int32 Year=1[default=0];
    optional int32 Month=2[default=0];
    optional int32 Day=3[default=0];
    optional int32 Hour=4[default=0];
    optional int32 Minute=5[default=0];
    optional int32 Second=6[default=0];

}
工步的定义
message Step
{
    required int32 StepID=1;//工步号
    required int32 StepType=2;//工步类型
    required int32 StepIndex=3;//工步序号
    repeated int32 BitMap=4;//位图
    required bytes StepData=5;//工步数据
}
```

> ###### 2.结合ai学习，成果见github.
