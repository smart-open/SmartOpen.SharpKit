# 🛠️ KaiWu.Toolkit（开物工具集）

> **极简、轻量、开箱即用的 C# 开发者工具箱。**
> 摆脱繁琐的样板代码，只留下最纯粹的开发效率。

## 📖 简介 (Introduction)

`KaiWu.Toolkit` 是一个专为 .NET / C# 开发者打造的轻量级日常工具类集合。无论你是开发工控上位机、企业级 Web 后台，还是简单的桌面小工具，这里都为你准备好了经过实战检验的代码切片。

**设计哲学：**

* **轻量 (Lightweight)：** 核心零依赖；仅 Excel（NPOI）与国密（BouncyCastle）模块带第三方依赖，按需引用。
* **安全 (Robust)：** 内置异常隔离、线程安全处理。
* **好用 (Developer Friendly)：** 大量采用 C# 扩展方法（Extension Methods），让代码读起来像自然语言。

---

## 📦 模块与命名空间划分 (Namespace & Modules)

项目主命名空间采用 `KaiWu.Toolkit`，内部按功能领域高度解耦，避免“大杂烩”。

| 命名空间 (Namespace) | 功能描述 (Description) | 核心组件示例 |
| :--- | :--- | :--- |
| `KaiWu.Toolkit.EventBus` | 轻量级发布订阅总线 | `EventBus` (同步/异步、异常隔离), `QueuedEventBus` (后台顺序分发, 三种队列实现可选: BlockingCollection/ConcurrentQueue+SemaphoreSlim/Channel) |
| `KaiWu.Toolkit.Base` | 通用基类 | `ObservableObject` (通知基类), `ModelBase`/`ModelBase<TId>` (模型基类: 主键+审计字段), `PagedQuery`/`PagedResult<T>` (分页) |
| `KaiWu.Toolkit.Extensions` | 爽快的 C# 扩展方法 | `StringExtensions` (转Int, 防空), `ListExtensions` |
| `KaiWu.Toolkit.Network` | 网络与通信辅助 | `IpHelper` (严格IPv4校验), `PingHelper`, `NetHelper` (端口校验) |
| `KaiWu.Toolkit.PLC` | 工业通信底层处理 | `PlcConverter` (Read/TryRead/Write 全类型, 大端/小端), `PlcAddressParser` (VD20/M10.0/DB1.DBX2.3 地址解析), `PlcStatusParser` (位状态解析/变频器状态字) |
| `KaiWu.Toolkit.Security` | 加密、哈希与编码（含国密） | `Md5Helper`, `ShaHelper`, `Base64Helper`, `AesHelper`, `Sm3Helper`, `Sm4Helper`, `Sm2Helper`, `MultiEncryptHelper` (多层加密: SM4→AES→HMAC 校验, PBKDF2 口令派生) |
| `KaiWu.Toolkit.IO` | 文件读写与解析 | `IniHelper` (基于 Win32 API, 支持设备.配方管理), `CsvHelper`, `ConfigManager<T>` (JSON/XML 配置单例, 文件监听 + 更新事件) |
| `KaiWu.Toolkit.Logging` | 异步文件日志 | `FileLogger` (Channel 后台写入零阻塞, 按天分文件, 自动 traceId, 保留天数清理) |
| `KaiWu.Toolkit.Concurrency` | 并发控制 | `AsyncWorkerQueue<T>` (生产者-消费者, 三种队列可选), `SemaphoreHelper` (超时保护防锁死) |
| `KaiWu.Toolkit.Excel` | Excel 导入导出 (NPOI) | `ExcelHelper` (支持 .xlsx 与 .xls Excel 97-2003, 列特性映射, 自定义转换器) |
| `KaiWu.Toolkit.Helpers` | 杂项工具类 | `DateTimeHelper`, `MathHelper`, `ObjectConverterHelper`, `EnumHelper` (Description/Flags 拆分组合) |
| `KaiWu.Toolkit.Tracing` | 多线程链路跟踪 | `TraceContext` (AsyncLocal traceId, 跨线程/await 自动流转, 嵌套安全) |
| `KaiWu.Toolkit.WinForms` | WinForms 专属 UI 辅助 | `ControlExtensions` (跨线程安全更新UI + SafeInvoke), `ExceptionHelper`, `DesignTokens` (设计令牌), `DataGridViewExtensions` (CSV导出/列宽/双击复制/双缓冲), `ComboBoxExtensions` (枚举/实体绑定/安全选中) |

---

## 💻 快速开始 (Quick Start)

通过 NuGet 安装整个套件后，按命名空间按需引用（NPOI/BouncyCastle 依赖已随包带入，无需额外安装）。

```bash
dotnet add package KaiWu.Toolkit
```

### 示例 1：使用 EventBus 解耦模块 (EventBus)

告别到处传递窗体和事件，使用发布订阅进行通信。

```csharp
using KaiWu.Toolkit.EventBus;

// 1. 定义事件模型
public class PlcAlarmEvent { public string Message { get; set; } }

// 2. 订阅者 A (UI 更新)
EventBus.Subscribe<PlcAlarmEvent>(evt => 
{
    Console.WriteLine($"UI 收到报警: {evt.Message}");
});

// 3. 订阅者 B (异步记录日志)
EventBus.SubscribeAsync<PlcAlarmEvent>(async evt => 
{
    await File.AppendAllTextAsync("log.txt", evt.Message);
});

// 4. 发布者
await EventBus.PublishAsync(new PlcAlarmEvent { Message = "超温警告！" });
```

### 示例 2：严格校验 IPv4 地址 (Network)

告别手写复杂的正则表达式。

```csharp
using KaiWu.Toolkit.Network;

string ip = "192.168.0.1";
if (ip.IsStrictIPv4())
{
    Console.WriteLine("这是一个合法的 IPv4 地址");
}
```

完整使用手册见 [docs/使用手册.md](docs/使用手册.md)（覆盖全部模块 API 与从旧版本迁移指南），可运行的示例见 [samples/](samples/)。

---

## 🏗️ 架构设计规范 (Architecture & Guidelines)

为了保证 `KaiWu.Toolkit` 的质量和可维护性，所有贡献代码必须遵循以下规范：

### 1. 静态类与扩展方法优先
对于无状态的工具，一律使用 `static class`。对于输入验证和转换，优先使用 **扩展方法** 封装。
```csharp
// 推荐
public static bool IsValidEmail(this string str) => ...;

// 避免
public static bool ValidateEmail(string str) => ...;
```

### 2. 防御性编程 (Defensive Programming)
* **绝不吞掉致命异常**：凡是涉及 IO、网络、数据库的操作，必须捕获异常并返回明确的 `Result` 或布尔值，或者重新包装抛出。
* **永远处理 NULL**：所有 public 方法的入参，必须校验是否为 `null`（推荐使用 C# 8.0 的 `is null` 模式匹配）。

### 3. EventBus 设计要点
* 必须使用 `try-catch` 包裹每一个订阅者，防止单个订阅者崩溃导致整个事件链断裂。
* 在 `Subscribe` 和 `Publish` 时，必须对集合进行快照（如使用 `ToArray()`），防止在遍历过程中因动态订阅/退订抛出 `InvalidOperationException`。

### 4. 工业通信 (PLC) 注意事项
* 跨平台支持：net48 下通过自研的 `EndianCodec`（`BinaryPrimitives` 等价实现）处理字节序，不依赖 `BitConverter` 的特定平台特性。
* 严格区分大端（Big-Endian，如西门子）和小端（Little-Endian，如三菱/欧姆龙）的处理逻辑。

---

## 📂 项目目录结构 (Directory Structure)

```text
KaiWu.Toolkit/
│
├── src/
│   ├── KaiWu.Toolkit/              # 核心库
│   │   ├── EventBus/                    # 事件总线
│   │   │   ├── EventBus.cs
│   │   │   └── ...
│   │   ├── Extensions/                  # 扩展方法
│   │   ├── Helpers/                     # 帮助类
│   │   ├── Network/                     # 网络相关
│   │   ├── PLC/                         # 工业控制相关
│   │   ├── IO/                          # 文件处理
│   │   └── KaiWu.Toolkit.csproj
│   │
│   └── KaiWu.Toolkit.Tests/        # 单元测试 (xUnit)
│       ├── EventBusTests.cs
│       └── NetworkTests.cs
│
├── docs/                                # 使用手册 (docs/使用手册.md)
├── samples/                             # 示例项目代码
├── AGENT.md                             # AI 代理协作约定（硬约束/文档同步清单/net48 替换对照）
├── .github/workflows/publish.yml        # NuGet 发布工作流
├── .gitignore                           # 忽略 bin/obj/.vs
├── LICENSE                              # MIT License
└── README.md                            # 本文件
```

---

## 🚀 发布流程 (Publishing)

包 ID `KaiWu.Toolkit` 发布至 [NuGet.org](https://www.nuget.org/packages/KaiWu.Toolkit)。采用 **Trusted Publishing（OIDC）**，仓库中不需要保存长期 API Key。

1. 按语义化版本更新 `src/KaiWu.Toolkit/KaiWu.Toolkit.csproj` 中的 `<Version>`（首个快照版为 `0.0.1`，正式版从 `1.0.0` 开始）。
2. 本地验证：
   ```bash
   dotnet test KaiWu.Toolkit.sln -c Release
   dotnet pack src/KaiWu.Toolkit/KaiWu.Toolkit.csproj -c Release -o ./nupkgs
   ```
3. 打 Tag 并推送，触发 `.github/workflows/publish.yml`：
   ```bash
   git tag v0.0.1
   git push origin v0.0.1
   ```
   工作流会先校验 Tag 与 csproj 版本一致，再跑测试、打包，通过 `NuGet/login@v1` 用 OIDC 换取临时 Key 推送（带 `--skip-duplicate`）。

**前置配置（缺一不可）：**

- NuGet.org → Trusted Publishing 策略必须与工作流完全匹配：Repository Owner `smart-open`、Repository `KaiWu.Toolkit`、Workflow File `publish.yml`、Environment `production`。
- GitHub 仓库 → Settings → Secrets and variables → Actions → 添加 `NUGET_USER`，值为 NuGet.org 用户名（不是邮箱）。

如需手动推送，可用具备 `Push` scope、Glob 为 `KaiWu.Toolkit.*` 的 API Key：

```bash
dotnet nuget push ./nupkgs/KaiWu.Toolkit.0.0.1.nupkg \
  --api-key <你的API密钥> \
  --source https://api.nuget.org/v3/index.json
```

---

## 🤝 如何贡献 (Contributing)

1. 提交 Issue 描述你期望的工具类或发现的 Bug。
2. Fork 本仓库并创建新分支 (`git checkout -b feature/CoolHelper`)。
3. **务必编写单元测试**（覆盖率 > 80%）。
4. 提交 Pull Request。

## 📄 开源协议 (License)

本项目采用 [MIT License](https://opensource.org/licenses/MIT) 开源。你可以随意使用、修改、商用，保留版权声明即可。
