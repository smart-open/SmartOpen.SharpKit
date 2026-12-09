# AGENT.md — KaiWu.Toolkit 代理协作记忆

> 本文件供 AI 代理（CodeBuddy/Claude 等）在本仓库工作时读取。记录硬约束、验证基线、编码规范与**组件调整时的文档同步清单**。改动代码前先读完本文件。

## 1. 项目定位与硬约束

- **KaiWu.Toolkit（开物工具集）**：极简轻量的 C# 工具类库，面向工控上位机/桌面工具场景。仓库目录名仍为 `SmartOpen.SharpKit`，库与 NuGet 包名为 `KaiWu.Toolkit`。
- **目标框架：net48 单 TFM + C# 8.0（LangVersion 8 锁定在 `Directory.Build.props`）。** 任何改动不得引入 C# 9+ 语法（record/init/目标类型 new/模式增强/文件范围命名空间/顶层语句/集合表达式/raw string 等），也不得使用 net48 缺失的 API（见 §5 替换对照表）。
- **不要**主动把项目升到 .NET 6/8/9——net48 是用户为工业现场 Framework 环境的明确选择。
- 设计哲学：核心零依赖（仅 Excel=NPoi 2.7.2、国密=BouncyCastle.Cryptography 2.5.1 两个第三方依赖）；大量扩展方法；Try 语义方法不抛异常。

## 2. 仓库结构与命令

```
src/KaiWu.Toolkit/            类库（单工程，模块按命名空间分目录）
src/KaiWu.Toolkit.Tests/      xUnit 单元测试（net48）
samples/KaiWu.Toolkit.Samples 上手演示（Console，纯演示不含断言；逻辑验证一律放 Tests）
docs/使用手册.md               面向用户的完整中文手册（章节带图标，中文文件名）
.github/workflows/publish.yml CI（windows-latest，Tag 触发发版 + csproj Version 动态校验）
Directory.Build.props         LangVersion 8 / ImplicitUsings disable / AutoGenerateBindingRedirects
```

**每次改动后的验证基线（两个都必须跑）：**

```bash
dotnet test src/KaiWu.Toolkit.Tests/KaiWu.Toolkit.Tests.csproj        # 当前基线 293/293 全过，不得退化
dotnet build KaiWu.Toolkit.sln -c Release                             # 必须 0 警告 0 错误
```

## 3. 组件调整同步文档清单（必做）

**改了组件，就必须同步对应文档，否则用户侧信息漂移。** 按改动类型对号入座：

| 改动类型 | 必须同步 | 说明 |
|---|---|---|
| 新增/删除/重命名公开类型、方法、重载 | `docs/使用手册.md`（章节示例 + **§API 速查表**） + `README.md` | 手册对应章节补用法示例；**速查表行同步更新**（漏更 IsZero 曾发生）；README「模块与命名空间划分」表格更新核心组件列 |
| 公开 API 行为/默认值/语义变化（如默认容差、Try 语义边界、Dispose 行为） | `docs/使用手册.md` | 手册中的行为描述与注意事项必须与代码一致，逐字核对默认值 |
| 新增/调整密文格式、密钥派生参数（Security 模块） | `docs/使用手册.md` + README + **在手册该模块节标注「破坏性变更」** | 密文格式与 PBKDF2 参数变化会导致旧密文不可解，必须显著说明迁移口径 |
| 新增 NuGet 依赖 / 版本变化 | `README.md`（轻量声明）+ `src/KaiWu.Toolkit/KaiWu.Toolkit.csproj` | 保持"仅 NPOI/BouncyCastle 两个第三方依赖"承诺的准确性 |
| 新增扩展方法（Extension Methods） | `docs/使用手册.md` 对应章节 | 扩展方法是本库核心卖点，漏写等于没发布 |
| TFM / LangVersion / 编译符号变化 | `README.md` 快速开始 + `Directory.Build.props` + `docs/使用手册.md` 环境/兼容章节 | |
| 新增模块（新命名空间目录） | `README.md` 模块表 + `docs/使用手册.md` 新章节 + `samples/Program.cs` 可选演示 | |
| 修 bug（不改行为面） | 无需动文档 | 但若 bug 源于文档描述错误，一并修正文档 |
| 版本号变化 | `src/KaiWu.Toolkit/KaiWu.Toolkit.csproj` 的 `<Version>` | CI 按 Tag 校验 csproj Version；当前 0.0.1；发布流程（OIDC Trusted Publishing）详见 README §发布流程 |

**文档风格纪律**：手册/README 为中文；`IsZero` 这类数值工具的默认参数（如容差 1e-9/1e-6f）必须在文档中写明数值与适用理由；示例代码必须是 C# 8 合法语法（事件模型用 class 不用 record）。

## 4. 编码规范（本库约定）

- **命名空间即模块**：新代码放进对应模块目录与命名空间；跨模块公共底层放 `Helpers`。
- **Try 语义**：解析/解密/导出类 API 用 `TryXxx(..., out T? result)` 返回 bool，失败原因可写 `Trace`/`LastError`，不抛异常；`ParseXxx` 风格才抛。
- **异常策略**：公共 API 的参数校验抛 `ArgumentException`/`ArgumentNullException` 系；运行期失败按 Try 语义。catch 必须覆盖真实的异常谱系（BouncyCastle 对畸形输入可能抛 `ArgumentException`/`CryptoException` 而非文档异常，写 catch 时查证）。
- **XML 注释全中文**，写清默认值、边界行为（NaN/∞/null）、线程安全约定与 UI 死锁警告（同步 Dispose 禁止 UI 线程调用）。
- **异步纪律**：库内 await 一律 `ConfigureAwait(false)`；后台单线程组件（FileLogger/AsyncWorkerQueue/QueuedEventBus）的循环等待不带取消令牌以保证关闭时排空存量。
- **跨线程 UI**：唯一入口 `ControlExtensions`（InvokeIfRequired/BeginInvokeIfRequired/TryInvoke），自带 IsHandleCreated 守卫——新 WinForms 辅助一律经它编组，勿直接 `control.Invoke`。
- **并发组件容量语义**：有界队列的 `TryEnqueue` 满时必须返回 false（背压传导），内部缓冲不得再囤积同容量副本（参考 BlockingCollectionEventQueue 内部通道容量=1 的注释）。

## 5. net48 缺失 API 替换对照（新增代码必查）

| 禁用（.NET Core/5+） | 本库等价 |
|---|---|
| `Convert.ToHexString/FromHexString` | `CryptoCompat.ToHexLower/FromHex` |
| `SHA256.HashData` 等静态摘要 / `HMAC*.HashData` | `CryptoCompat.Sha256/Sha512/HmacSha256/...`（注意批量替换的子串顺序陷阱） |
| `Rfc2898DeriveBytes.Pbkdf2` 静态 / `RandomNumberGenerator.GetBytes` | `CryptoCompat.Pbkdf2/RandomBytes` |
| `CryptographicOperations.FixedTimeEquals` | `CryptoCompat.FixedTimeEquals` |
| `BinaryPrimitives` | `PLC/EndianCodec` |
| `ChannelReader.ReadAllAsync` | `WaitToReadAsync` + `TryRead` 双层循环（参考 FileLogger/AsyncWorkerQueue） |
| `TaskCompletionSource`（非泛型） | `TaskCompletionSource<object?>` + `TrySetResult` |
| `Task.IsCompletedSuccessfully` | `task.Status == TaskStatus.RanToCompletion` |
| `File.Move(src, dst, overwrite)` | `File.Replace`（同目录）/ `File.Move` 分支 |
| `OperatingSystem.IsWindows()` | `RuntimeInformation.IsOSPlatform(OSPlatform.Windows)` |
| 字符串切片 `s[..i]` / `s[^2..]` | `Substring`（**net48 编译器不做降级，直接 CS0518/语义错误**） |
| `Enum.GetValues<T>()` | `EnumHelper.GetValues` |
| C# 9+ record/init/required/目标类型 new | class + `{ get; set; } = 默认值` |

BCL 补齐包（csproj 已固定 8.0.x，勿随意升）：System.Text.Json、System.Threading.Channels、Microsoft.Bcl.AsyncInterfaces、System.Threading.Tasks.Extensions、System.Memory。

## 6. 测试约定

- 时序敏感断言禁令：**包装线程/泵的搬运时序不可入断言**（用确定性断言，如"有界性"而不是"第 N 条失败"）；异步事件等待用 `TaskCompletionSource` 事件驱动，勿 `Thread.Sleep`/`Task.Delay` 猜时延（确需等待时钟前进，Sleep ≥35ms——Windows 时钟分辨率约 15.6ms）。
- `Task.Wait` 阻塞式等待已 NoWarn xUnit1031（net48 无 `Task.WaitAsync`），测试内安全。
- 测试类按模块对应命名（HelpersTests/SecurityTests/...）；跨模块回归收口在 `ReviewRegressionTests.cs`。
- Samples 不写断言逻辑；发现 Samples 演示的功能缺测试时补到对应测试类。

## 7. 已定设计决策（勿"顺手"改回）

- PBKDF2-SHA256 统一迭代 **210_000**（`CryptoCompat.DefaultPbkdf2Iterations`）；调整会破坏既有密文可解性。
- `QueuedEventBus` 默认队列 = **容量 10 万的有界** `ChannelEventQueue`；`FileLogger` 默认无界（`maxPendingEntries` 可选有界 + PendingCount/DroppedCount 观测）。
- AES/SM4 密文格式 = `salt(16)+iv(16)+cipher`；MultiEncrypt 层序强制 HMAC 末位（verify-then-decrypt）。
- `ConfigManager.Reload`：解析失败保留旧 Config（防半截 JSON 重置用户配置）；写入走 `File.Replace` 原子替换。
- `ControlExtensions`：句柄未创建时跳过 + Trace（InvokeRequired 恒 false 的 .NET Framework 已知行为）。
- `MathHelper.IsZero`：double 1e-9 / float 1e-6f / decimal 1e-9m 三重载（float 默认容差按其精度放宽）。

## 8. 操作坑记录（历史教训，勿重蹈）

- PowerShell 批处理脚本必须 **ASCII-only**，中文经参数/UTF-8 文件传入（内嵌中文会 GBK 乱码）；批量正则替换注意子串顺序（`SHA256.HashData` 曾被误伤 `HMACSHA256.HashData`）。
- 编辑既有文件一律用精确替换，**严禁整文件重写**（曾把 2100 行文件覆盖丢失）。
- 本机 PowerShell 包装层下 `git credential fill` 不可用；GitHub 写操作走临时 .ps1 + Win32 CredReadW 读 "git:https://github.com" 凭据（脚本 ASCII-only，用完即删，凭据不回显）。
- git push 前先 `git ls-remote` 轻量实测代理/直连哪条可用（两条路径历史上都失效过，照抄上次结论会失败）。
