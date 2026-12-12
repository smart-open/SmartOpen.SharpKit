# 🛠️ KaiWu.Toolkit（开物工具集）

![KaiWu.Toolkit 头图](docs/assets/banner-toolkit.png)
*工具基座头图（AI 插画：齿轮平台与环绕光带——事件流、字节流、加密光墙、流式日志）。*

> **极简、轻量、开箱即用的 C# 开发者工具箱。**
> 摆脱繁琐的样板代码，只留下最纯粹的开发效率。

## 📖 简介 (Introduction)

`KaiWu.Toolkit` 是一个专为 .NET / C# 开发者打造的轻量级日常工具类集合。无论你是开发工控上位机、企业级 Web 后台，还是简单的桌面小工具，这里都为你准备好了经过实战检验的代码切片。

**设计哲学：**

* **轻量 (Lightweight)：** 核心零依赖；仅 Excel（NPOI）、国密（BouncyCastle）、PDF 写入（PDFsharp 1.50, MIT）、PDF 读取（iTextSharp 5.5, LGPL）模块带第三方依赖，按需引用。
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
| `KaiWu.Toolkit.IO` | 文件读写与解析 | `IniHelper` (托管解析, UTF-8+BOM, 仅 Windows, 支持设备.配方管理), `CsvHelper`, `ConfigManager<T>` (JSON/XML 配置单例, 文件监听 + 更新事件) |
| `KaiWu.Toolkit.Json` | JSON 处理（System.Text.Json） | `JsonHelper` (对象/集合/字典/元组/基础类型 ↔ JSON, Try 语义不抛异常), `ValueTupleJsonConverterFactory` (元组按数组形态), `PolymorphicJsonConverterFactory` + `JsonSubTypeAttribute` (多态: 按判别值转子类, 反射成员读写防栈溢出), `SimpleJsonConverter<T>` (自定义转换器便捷基类, [JsonConverter] 注解双向), `JsonExtensions` (ToJson/FromJson 链式扩展) |
| `KaiWu.Toolkit.Logging` | 异步文件日志 | `FileLogger` (Channel 后台写入零阻塞, 按天分文件, 自动 traceId, 保留天数清理) |
| `KaiWu.Toolkit.Concurrency` | 并发控制 | `AsyncWorkerQueue<T>` (生产者-消费者, 三种队列可选), `SemaphoreHelper` (超时保护防锁死) |
| `KaiWu.Toolkit.IdGeneration` | 分布式 ID 生成器 | `SnowflakeIdGenerator` (雪花算法, 时钟回拨等待/借用双策略), `TimestampCounterIdGenerator` (时间戳+计数器, 单毫秒 104 万), `MongoObjectId` (MongoDB 兼容 ObjectId, 时间有序), `UuidHelper` (v4 / UUIDv7 / COMB 顺序 GUID) |
| `KaiWu.Toolkit.Exceptions` | 分类异常体系 | `KwException` 基类 (错误码/发生时刻, 可二进制序列化), 9 个分类异常类型 (Argument/Communication/Timeout/IO/DataFormat/Configuration/Operation/Security/Concurrency), `KwBusinessException` (业务场景维度: 设备通信/网络/文件/配方/鉴权等 11 种), `ExceptionExtensions` (BCL 异常归一化包装/根因提取/TryRun) |
| `KaiWu.Toolkit.TcpPipeline` | 管线化 TCP 设备客户端 (Netty 风格) | `KwTcpClient` (异步 IOCP 收发, 不阻塞线程), `ChannelPipeline` (入站头→尾/出站尾→头处理器链), 内置插件: 行/定长/长度字段拆包解码器, UTF8 编解码器, 行/长度字段编码器, Trace 日志插件 |
| `KaiWu.Toolkit.Printing` | 打印模板引擎 | `PrintTemplate` (mm 定位 + `{{字段}}` 数据绑定, JSON 外置保存/加载), 元素: 文本/线/矩形/图片, `PrintTemplateEngine` (统一渲染器), `PrintHelper` (打印机枚举/模板打印/对话框打印) |
| `KaiWu.Toolkit.Pdf` | PDF 读写 | `PdfWriterHelper` (位图页/打印模板 → PDF, 合并/拆分; 基于 PDFsharp 1.50 MIT), `PdfReaderHelper` (基础信息/文本提取; 基于 iTextSharp 5.5 LGPL) |
| `KaiWu.Toolkit.Ofd` | OFD 版式文档读写 (GB/T 33190) | `OfdDocument` / `OfdWriter` / `OfdReader` (多页 + 文本/图形/图片对象 + 附件 + 注释; ZIP+XML 零依赖自研) |
| `KaiWu.Toolkit.Excel` | Excel 导入导出 (NPOI) | `ExcelHelper` (支持 .xlsx 与 .xls Excel 97-2003, 列特性映射, 自定义转换器) |
| `KaiWu.Toolkit.Helpers` | 杂项工具类 | `DateTimeHelper`, `MathHelper`, `ObjectConverterHelper`, `EnumHelper` (Description/Flags 拆分组合) |
| `KaiWu.Toolkit.Tracing` | 多线程链路跟踪 | `TraceContext` (AsyncLocal traceId, 跨线程/await 自动流转, 嵌套安全) |
| `KaiWu.Toolkit.WinForms` | WinForms 专属 UI 辅助 | `ControlExtensions` (跨线程安全更新UI + SafeInvoke), `ExceptionHelper`, `DesignTokens` (设计令牌), `DataGridViewExtensions` (CSV导出/列宽/双击复制/双缓冲), `ComboBoxExtensions` (枚举/实体绑定/安全选中) |

---

## 💻 快速开始 (Quick Start)

通过 NuGet 安装整个套件后，按命名空间按需引用（NPOI/BouncyCastle/PDFsharp/iTextSharp 依赖已随包带入，无需额外安装）。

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
│   ├── KaiWu.Toolkit/              # 核心库（模块即目录，命名空间与目录一一对应）
│   │   ├── Base/                        # 基础模型（ModelBase/ObservableObject/分页模型）
│   │   ├── Concurrency/                 # 并发组件（AsyncWorkerQueue/SemaphoreHelper）
│   │   ├── Logging/                     # 日志（FileLogger）
│   │   ├── Tracing/                     # 链路追踪（TraceContext）
│   │   ├── EventBus/                    # 事件总线
│   │   │   ├── EventBus.cs
│   │   │   └── ...
│   │   ├── Extensions/                  # 扩展方法
│   │   ├── Helpers/                     # 帮助类
│   │   ├── Network/                     # 网络相关
│   │   ├── PLC/                         # 工业控制相关
│   │   ├── IO/                          # 文件处理（INI/CSV/ConfigManager）
│   │   ├── Json/                        # JSON 处理
│   │   ├── IdGeneration/                # 分布式 ID 生成器
│   │   ├── Security/                    # 加解密（AES/SM2/SM3/SM4/MultiEncrypt）
│   │   ├── Excel/                       # Excel 读写
│   │   ├── Exceptions/                  # 分类异常体系
│   │   ├── TcpPipeline/                 # 管线化 TCP 设备客户端
│   │   ├── Printing/                    # 打印模板引擎
│   │   ├── WinForms/                    # WinForms 辅助（ControlExtensions 跨线程编组）
│   │   ├── Pdf/                         # PDF 读写
│   │   ├── Ofd/                         # OFD 版式文档读写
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

1. 按语义化版本更新 `src/KaiWu.Toolkit/KaiWu.Toolkit.csproj` 中的 `<Version>`，并在 `CHANGELOG.md` 落账（首个发布版为 `1.0.0`）。
2. 本地验证：
   ```bash
   dotnet test KaiWu.Toolkit.sln -c Release
   dotnet pack src/KaiWu.Toolkit/KaiWu.Toolkit.csproj -c Release -o ./nupkgs
   ```
3. 打 Tag 并推送，触发 `.github/workflows/publish.yml`：
   ```bash
   git tag v1.0.0
   git push origin v1.0.0
   ```
   工作流会先校验 Tag 与 csproj 版本一致，再跑测试、打包，通过 `NuGet/login@v1` 用 OIDC 换取临时 Key 推送（带 `--skip-duplicate`）。

**前置配置（缺一不可）：**

- NuGet.org → Trusted Publishing 策略必须与工作流完全匹配：Repository Owner `smart-open`、Repository `KaiWu.Toolkit`、Workflow File `publish.yml`、Environment `production`。
- GitHub 仓库 → Settings → Secrets and variables → Actions → 添加 `NUGET_USER`，值为 NuGet.org 用户名（不是邮箱）。

如需手动推送，可用具备 `Push` scope、Glob 为 `KaiWu.Toolkit.*` 的 API Key：

```bash
dotnet nuget push ./nupkgs/KaiWu.Toolkit.1.0.0.nupkg \
  --api-key <你的API密钥> \
  --source https://api.nuget.org/v3/index.json
```

---

## 📚 交付文档说明

按《规则驱动开发》§8.1 裁剪声明：

- **维护知识**由 [`AGENT.md`](AGENT.md) 承载（硬约束、验证基线、编码规范、文档同步清单与坑记录）——本项目为纯类库，无部署运维面，故不单独维护部署/运维文档。
- **研发计划**见 [`docs/研发计划.md`](docs/研发计划.md)（里程碑批次史、验收标准与验证基线）；**产品规划 backlog** 以 [`docs/backlog.md`](docs/backlog.md) 各条目的决策状态承载，不散落会话记录。
- **技术设计文档与状态图**见 [`docs/技术设计文档.md`](docs/技术设计文档.md)（技术架构、核心模块设计要点、KwTcpClient/QueuedEventBus 状态机、异常处理策略与数据流图）。

---

## 🤝 如何贡献 (Contributing)

1. 提交 Issue 描述你期望的工具类或发现的 Bug。
2. Fork 本仓库并创建新分支 (`git checkout -b feature/CoolHelper`)。
3. **务必编写单元测试**（覆盖率 > 80%）。
4. 提交 Pull Request。

## 📄 开源协议 (License)

本项目采用 [MIT License](https://opensource.org/licenses/MIT) 开源。你可以随意使用、修改、商用，保留版权声明即可。
