# 🛠️ SmartOpen.SharpKit

> **极简、轻量、开箱即用的 C# 开发者工具箱。**
> 摆脱繁琐的样板代码，只留下最纯粹的开发效率。

## 📖 简介 (Introduction)

`SmartOpen.SharpKit` 是一个专为 .NET / C# 开发者打造的轻量级日常工具类集合。无论你是开发工控上位机、企业级 Web 后台，还是简单的桌面小工具，这里都为你准备好了经过实战检验的代码切片。

**设计哲学：**

* **轻量 (Lightweight)：** 零第三方依赖（或极度克制的依赖），保证高可移植性。
* **安全 (Robust)：** 内置异常隔离、线程安全处理。
* **好用 (Developer Friendly)：** 大量采用 C# 扩展方法（Extension Methods），让代码读起来像自然语言。

---

## 📦 模块与命名空间划分 (Namespace & Modules)

项目主命名空间采用 `SmartOpen.SharpKit`，内部按功能领域高度解耦，避免“大杂烩”。

| 命名空间 (Namespace) | 功能描述 (Description) | 核心组件示例 |
| :--- | :--- | :--- |
| `SmartOpen.SharpKit.EventBus` | 轻量级发布订阅总线 | `EventBus` (支持同步/异步、异常隔离) |
| `SmartOpen.SharpKit.Extensions` | 爽快的 C# 扩展方法 | `StringExtensions` (转Int, 防空), `ListExtensions` |
| `SmartOpen.SharpKit.Network` | 网络与通信辅助 | `IpHelper` (严格IPv4校验), `PingHelper` |
| `SmartOpen.SharpKit.PLC` | 工业通信底层处理 | `PlcConverter` (大端/小端转换, Float解析) |
| `SmartOpen.SharpKit.Security` | 加密、哈希与编码 | `Md5Helper`, `Base64Helper`, `AesHelper` |
| `SmartOpen.SharpKit.IO` | 文件读写与解析 | `IniHelper` (基于 Win32 API), `CsvHelper` |
| `SmartOpen.SharpKit.Helpers` | 杂项工具类 | `DateTimeHelper` (友好时间), `MathHelper` (脉冲换算) |
| `SmartOpen.SharpKit.WinForms` | WinForms 专属 UI 辅助 | `ControlExtensions` (跨线程安全更新UI) |

---

## 💻 快速开始 (Quick Start)

你可以通过 NuGet 安装整个套件，或者仅安装你需要的模块。

```bash
dotnet add package SmartOpen.SharpKit
```

### 示例 1：使用 EventBus 解耦模块 (EventBus)

告别到处传递窗体和事件，使用发布订阅进行通信。

```csharp
using SmartOpen.SharpKit.EventBus;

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
using SmartOpen.SharpKit.Network;

string ip = "192.168.0.1";
if (ip.IsStrictIPv4())
{
    Console.WriteLine("这是一个合法的 IPv4 地址");
}
```

更多 API 示例见 [docs/Usage.md](docs/Usage.md)，可运行的示例见 [samples/](samples/)。

---

## 🏗️ 架构设计规范 (Architecture & Guidelines)

为了保证 `SmartOpen.SharpKit` 的质量和可维护性，所有贡献代码必须遵循以下规范：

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
* 跨平台支持：默认使用 `BinaryPrimitives` 处理字节序，不依赖 `BitConverter` 的特定平台特性。
* 严格区分大端（Big-Endian，如西门子）和小端（Little-Endian，如三菱/欧姆龙）的处理逻辑。

---

## 📂 项目目录结构 (Directory Structure)

```text
SmartOpen.SharpKit/
│
├── src/
│   ├── SmartOpen.SharpKit/              # 核心库
│   │   ├── EventBus/                    # 事件总线
│   │   │   ├── EventBus.cs
│   │   │   └── ...
│   │   ├── Extensions/                  # 扩展方法
│   │   ├── Helpers/                     # 帮助类
│   │   ├── Network/                     # 网络相关
│   │   ├── PLC/                         # 工业控制相关
│   │   ├── IO/                          # 文件处理
│   │   └── SmartOpen.SharpKit.csproj
│   │
│   └── SmartOpen.SharpKit.Tests/        # 单元测试 (xUnit)
│       ├── EventBusTests.cs
│       └── NetworkTests.cs
│
├── docs/                                # 详细使用文档 (Wiki)
├── samples/                             # 示例项目代码
├── .github/workflows/publish.yml        # NuGet 发布工作流
├── .gitignore                           # 忽略 bin/obj/.vs
├── LICENSE                              # MIT License
└── README.md                            # 本文件
```

---

## 🚀 发布流程 (Publishing)

包 ID `SmartOpen.SharpKit` 发布至 [NuGet.org](https://www.nuget.org/packages/SmartOpen.SharpKit)。采用 **Trusted Publishing（OIDC）**，仓库中不需要保存长期 API Key。

1. 按语义化版本更新 `src/SmartOpen.SharpKit/SmartOpen.SharpKit.csproj` 中的 `<Version>`（首次发布为 `1.0.0`）。
2. 本地验证：
   ```bash
   dotnet test SmartOpen.SharpKit.sln -c Release
   dotnet pack src/SmartOpen.SharpKit/SmartOpen.SharpKit.csproj -c Release -o ./nupkgs
   ```
3. 打 Tag 并推送，触发 `.github/workflows/publish.yml`：
   ```bash
   git tag v1.0.0
   git push origin v1.0.0
   ```
   工作流会先校验 Tag 与 csproj 版本一致，再跑测试、打包，通过 `NuGet/login@v1` 用 OIDC 换取临时 Key 推送（带 `--skip-duplicate`）。

**前置配置（缺一不可）：**

- NuGet.org → Trusted Publishing 策略必须与工作流完全匹配：Repository Owner `smart-open`、Repository `SmartOpen.SharpKit`、Workflow File `publish.yml`、Environment `production`。
- GitHub 仓库 → Settings → Secrets and variables → Actions → 添加 `NUGET_USER`，值为 NuGet.org 用户名（不是邮箱）。

如需手动推送，可用具备 `Push` scope、Glob 为 `SmartOpen.*` 的 API Key：

```bash
dotnet nuget push ./nupkgs/SmartOpen.SharpKit.1.0.0.nupkg \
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
