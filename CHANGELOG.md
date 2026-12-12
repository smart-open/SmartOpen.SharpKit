# Changelog

本文件记录 KaiWu.Toolkit 的版本变更，格式参照 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)。
版本事实源：`src/KaiWu.Toolkit/KaiWu.Toolkit.csproj` 的 `<Version>`（发布由 Tag 触发 CI，Tag 与 csproj 版本动态校验一致后才打包发布）。

## [未发布]

（空）

## [1.0.0] - 2026-12-12

### 修复

- **`KwTcpClient`**：`CloseAsync`/`Dispose` 在连接存活时不再永久悬挂——主动关闭现在先释放 socket 打断在途接收等待、再等待接收循环退出（原实现"先等循环退出再释放 socket"，连接存活时双方互等，连接永远关不掉）。同时，已连接实例的首次 `Dispose` 现在会真正关闭连接——释放 socket、停止接收循环、触发 `ChannelInactive` 并翻转 `IsConnected`（此前首次 `Dispose` 被内部关闭守卫拦截而不执行任何关闭动作）。幂等语义不变：重复 `Dispose` 为无操作，`Dispose` 后调 `CloseAsync` 仍安全。
- **`ChannelPipeline`**：`SendOutboundAsync` 的出站处理器链改为在管线内部锁外执行（锁内仅取处理器快照），消除持锁同步执行用户处理器引发的潜在阻塞与死锁风险。
- **`QueuedEventBus`**：后台分发线程因队列实现缺陷异常退出时，现在会先经 `OnError` 上报异常再退出，不再静默消失；正常关闭信号的判定同步收窄为取消/通道关闭（内置队列实现的关闭信号仍以返回 null 表达）。
- **`IniHelper`**：内部解析方法代码格式修正（无行为变化）。
- **`IniHelper` 编码缺陷修复（CI 发布门禁暴露）**：原实现全部经 Win32 `WritePrivateProfileStringW`/`GetPrivateProfileStringW` 系 API 读写文件，而 W 版 API 仅对已带 UTF-16 BOM 的文件按 Unicode 处理——新建文件一律按系统 ANSI 代码页写出，非中文 Windows（CI en-US = Windows-1252）下写中文被整体替换为 `?`，内容在写入阶段即永久丢失（本地 GBK 环境测试全过，CI 才暴露）。现改为托管 INI 读写（解析口径与 Win32 PrivateProfile 实测对齐：节名/键名忽略大小写、去首尾空白/成对引号，值中的「;」按普通字符保留——Win32 不剥离行内注释）：写出一律 UTF-8 带 BOM，任意系统代码页下中文不丢失；读取按「BOM（UTF-8/UTF-16 LE）→ UTF-8 严格模式 → 系统 ANSI 代码页（`Encoding.Default`）」回退链解码，旧版本以 ANSI 写出的存量 INI 仍可读。公开 API 签名不变，仍保持「仅 Windows」平台契约。
- **`PrintHelper` 打印坐标系错配修复**：`OriginAtMargins=true` 单独启用并不能对齐坐标系——探针实测（Microsoft Print to PDF，真实 PrintPage 事件）证实 Graphics 原点平移到 `(Margins.Left, Margins.Top)`，而 `e.MarginBounds` 恒为页面系坐标不随其调整，两者叠加造成双重边距偏移（A4 内容落在约 50.8mm 处），且 PrintDocument 默认 1 英寸边距把整页位图缩至约 0.758 倍。现固定 `Margins=(0,0,0,0)`（保持 `OriginAtMargins=true`，原点=纸张左上角、MarginBounds=整页），`PrintTemplateWithDialog` 在用户确认对话框后、打印前再强制边距归零（兜底对话框改写 DefaultPageSettings）：模板毫米坐标相对纸张左上角 1:1 映射，打印与 PDF/OFD 导出版面一致；打印机硬边距（典型 2~6mm）内的内容会被物理裁切。公开 API 无签名变化。

### 文档

- `README.md`：项目目录结构补全 Base/Concurrency/Logging/Tracing/WinForms/Security/Excel 等此前缺失的目录条目。
- 补全《规则驱动开发》§8.1/§8.2 裁剪声明缺口：新增 `docs/技术设计文档.md`（技术架构图、核心模块设计要点、KwTcpClient/QueuedEventBus 状态图、异常处理策略、数据流图）与 `docs/研发计划.md`（里程碑批次史、通用验收标准与验证基线）；`README.md` 交付文档说明与 `AGENT.md` 仓库结构表同步补链。
- 新增 4 张技术图（`docs/assets/`：MultiEncrypt 多层加密管线与密文字节布局、KwTcpClient 关闭链路时序、雪花 ID 64 位位段布局、异常体系层次图）与 2 张 AI 插画（README 头图、使用手册横幅），并分别嵌入 README、使用手册与技术设计文档对应章节。

### 测试

- 补齐 `KwTcpClient` 重连/生命周期路径测试债（backlog T-2）：重复 `ConnectAsync` 拒绝且保持原连接、`CloseAsync` 与 `ConnectAsync` 并发串行化收敛（不死锁、状态二选一）、`Active` 回调窗口内 `CloseAsync` 无重入（loop-null 分支回归守护）。测试基线 473 → 476。

## [0.1.0] - 2026-12-12

首个发布版本（0.0.1 为内部快照版，未发布至 NuGet）。

### 新增

**模块（命名空间即模块，按需引用；除注明外零第三方依赖）：**

- **Exceptions** — 分类异常体系：`KwException` 基类（错误码/发生时刻，二进制序列化完整还原）、9 个分类异常类型、`KwBusinessException`（11 种业务场景）、`ExceptionExtensions`（BCL 异常归一化/根因提取/TryRun/详情拼装）。
- **IdGeneration** — 分布式 ID 生成器：`SnowflakeIdGenerator`（时钟回拨等待/借用双策略）、`TimestampCounterIdGenerator`（单毫秒 1,048,576 个）、`MongoObjectId`（MongoDB 兼容布局）、`UuidHelper`（v4 / UUIDv7 / COMB）。
- **Json** — System.Text.Json 封装：`JsonHelper`（Try 语义不抛）、`ValueTupleJsonConverterFactory`（元组按数组形态）、`PolymorphicJsonConverterFactory` + `JsonSubTypeAttribute`（按判别值转子类）、`SimpleJsonConverter<T>`（自定义转换器便捷基类）、`JsonExtensions`。
- **Printing** — 打印模板引擎：毫米定位 + `{{字段}}` 数据绑定，一套 `PrintTemplateEngine` 统一渲染打印/图片/PDF 三路输出；模板 JSON 外置保存/加载。
- **Pdf** — PDF 读写：`PdfWriterHelper`（位图页/模板 → PDF、合并/拆分；基于 PDFsharp 1.50.5147，MIT）、`PdfReaderHelper`（信息/文本提取；基于 iTextSharp 5.5.13.4，LGPL 2.1）。
- **Ofd** — OFD 版式文档读写（GB/T 33190-2016）：`OfdDocument` / `OfdWriter` / `OfdReader`，ZIP+XML 零依赖自研，多页 + 文本/图形/图片对象 + 附件 + 注释。
- **TcpPipeline** — 管线化 TCP 设备客户端（Netty 风格）：`KwTcpClient`（异步 IOCP 收发、默认 10s 连接超时）、`ChannelPipeline`（入站头→尾/出站尾→头处理器链）、内置行/定长/长度字段拆包解码器、UTF8 编解码器、`TraceLogHandler`。

**其他：**

- 仓库、程序集、命名空间与 NuGet 包统一命名为 `KaiWu.Toolkit`。
- 第三方依赖承诺（仅 4 个，均 net48 兼容）：NPOI 2.7.2（Excel）、BouncyCastle.Cryptography 2.5.1（国密）、PDFsharp 1.50.5147（PDF 写入）、iTextSharp 5.5.13.4（PDF 读取）。

### 变更（相对 0.0.1 快照版）

- 打印对齐：`PrintHelper` 启用 `OriginAtMargins`，消除打印内容整体偏移打印机硬边距（与 PDF/图片导出同版面口径）。（1.0.0 修正：仅此不够，还需 Margins 归零消除双重边距偏移与缩放，详见 [1.0.0] 修复条目。）
- `FixedLengthFrameDecoder` 移除 `maxBufferLength` 参数（内部缓冲天然受帧长上界约束，该参数原实现不可达）。
- `KwTimeoutException` 构造拒绝负值 `elapsedMilliseconds`（`ArgumentOutOfRangeException`）——序列化以 -1 作 null 哨兵，允许负值会破坏往返恒等性。
- `PdfWriterHelper.SaveFromBitmaps` 空位图序列改为显式 `ArgumentException`（零页 PDF 无法落盘，原先行为未定义）。
- `OfdWriter.Save` 契约成文并强化：就地规范化模型（未分配 Id 自动编号、附件文件名消毒 + **同名去重**防 ZIP 条目覆盖丢失）。
- `PrintHelper.GetInstalledPrinters` 在 Print Spooler 未启动等异常场景返回空列表（与 `GetDefaultPrinter` 容错口径一致）。
- ID 生成器等待计时改用 `Stopwatch`（`Environment.TickCount` 为 int，长运行进程约 24.9 天回绕后超时判定失真）。

### 修复

- `MongoObjectId.Timestamp`：时间戳改无符号拼装，2038 年之后创建的 ID 不再因符号扩展还原成 1970 前时间。
- `LengthFieldFrameDecoder`：恶意超大长度字段全程按 long 比较（原 int 截断可被 0xFFFFFFFF 绕过上限），超限抛 `KwDataFormatException` 且清空缓冲可继续接收。
- `KwTcpClient`：`Dispose`/`CloseAsync` 真幂等（二次调用不再抛 `ObjectDisposedException`）；连接超时与用户取消在极窄竞态下也恒以 `TimeoutException`/`OperationCanceledException` 分流收场；重连不再泄漏旧代 `CancellationTokenSource`。
- `ExceptionExtensions.ToDetailedString` 补出 `AggregateException` 第 2..N 个内部异常分支；`GetRootMessage` 剥壳判定改到根节点（包装层内的壳同样剥除）。
- Ofd 颜色三元组解析容忍连续空格/制表符（与读取侧同口径，第三方 OFD 产出常见）。

### 文档

- `docs/使用手册.md` 与 `README.md` 与代码逐字对齐（默认值/边界行为/线程安全约定/API 速查表）。

### 已知限制

- TcpPipeline 重连/生命周期路径测试覆盖待补（backlog T-2）；打印 `OriginAtMargins` 修复待真实打印机目检确认（backlog T-1）。
