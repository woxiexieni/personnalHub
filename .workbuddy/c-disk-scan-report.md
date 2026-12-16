# C 盘空间扫描报告（2026-12-03 18:30，只读扫描，未删除任何文件）

## 总体

- C 盘总容量 **150 GB**，已用 **143.7 GB**，剩余 **6.3 GB（96%）**
- 扫描方式：Python os.walk 只读统计，已剔除 Windows 历史 junction 链接避免重复计数

## 大头分布

| 项目 | 大小 | 说明 | 可清理性 |
|---|---|---|---|
| C:\pagefile.sys | **18.5 GB** | 虚拟内存页面文件 | 可改小或迁到 D 盘（⚠️ 你编译时本来就有 OOM 前科，动它要谨慎） |
| C:\Windows | **28.6 GB** | 系统本体 | 正常水位；可用 DISM 清 WinSxS，一般能挤出 1~3 GB |
| C:\Users\Administrator\AppData\Local\Temp | **9.7 GB** | 用户临时文件 | ✅ 最大可清理项，删旧文件/跳过占用中 |
| C:\hiberfil.sys | **6.2 GB** | 休眠文件 | 不用休眠可关（powercfg /h off），顺带省 6.2 GB |
| C:\Program Files + (x86) | **25.8 GB** | 已装软件 | 卸载不用的软件 |
| Kingsoft/WPS（Local 3.0 + Roaming 1.8） | **4.8 GB** | WPS Office 及其缓存 | 建议 WPS 内置清理，不要盲删 |
| AppData\Local\Microsoft | **3.0 GB** | Edge 缓存 1.4 + VS 缓存 1.4 | 缓存可清，会重建 |
| C:\Users\Administrator\.workbuddy | **2.4 GB** | WorkBuddy 工作数据 | ❌ 不动 |
| Tencent/DingTalk（Roaming 1.7+1.2 + Local 0.6） | **3.5 GB** | 微信/QQ/钉钉聊天缓存 | 应用内清理 |
| C:\ProgramData\Package Cache | **1.2 GB** | VS/安装器修复缓存 | ⚠️ 别删，删了卸载修复会失效 |
| AppData\Local\CrashDumps | **994 MB** | 程序崩溃转储 | ✅ 可清 |
| NuGet 缓存（AppData\Local\NuGet） | **1.1 GB** | 包缓存 | ✅ 可清，下次 restore 重新下载 |
| Doubao/Qianwen/OpenAI | **2.4 GB** | AI 桌面客户端缓存 | 各应用内清理 |
| npm-cache / pip | **462 MB** | 开发缓存 | ✅ 官方 CLI 清 |
| .cache / .codex | **2.6 GB** | 工具缓存 | 可清，会重建 |
| Windows\Temp | **408 MB** | 系统临时 | 可清（需管理员） |
| SoftwareDistribution\Download | **9.4 MB** | 更新缓存 | 忽略 |

## 已排除的干扰

- 上一轮扫描报出「AppData 207.5 GB」超过整盘，是扫进了 `Application Data`、`Local Settings` 等历史 junction 链接造成循环重复计数，修正后用户目录实际约 **35 GB**。
- `.android` 实际只剩几 KB（第一轮 4.3 GB 同样是重复计数）。
- Windows 目录有 128 个文件读失败（系统保护文件），正常。
- 账面合计约 115 GB，其余为 NTFS 元数据/MFT/System Volume Information，属正常开销。

## 建议清理清单（按性价比排序）

1. **用户 Temp** ≈ 9 GB（跳过占用中的文件，走回收站）
2. **CrashDumps** ≈ 1 GB（走回收站）
3. **开发缓存**（NuGet 1.1 + npm 0.43 + pip 0.03 + .cache/.codex 部分）≈ 2~2.6 GB，官方命令清，下次构建自动重建
4. **关闭休眠**（如不用）≈ 6.2 GB，`powercfg /h off`，副作用：快速启动失效
5. **pagefile 迁 D 盘或设上限** ≈ 最多 18.5 GB，⚠️ 你的 Android 打包常因内存炸（XAGJS7014），先确认 D 盘剩余空间再动
6. WPS/钉钉/微信等应用内清理 ≈ 3~5 GB（在应用里做，不盲删目录）

执行 1+2+3+4 预计可回收 **19~21 GB**，剩余空间从 6.3 GB 升到 25 GB 左右。
