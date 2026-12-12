# 产品规划 backlog · KaiWu.Toolkit

> 按《规则驱动开发》§8.1 维护：MVP 之外的功能与改进项，按优先级排序，注明来源与决策状态。
> 优先级：P0（立即）> P1（近期）> P2（待定）；决策状态：待裁决 / 已裁决 / 已完成。
> 本文件只记录 KaiWu.Toolkit 子项目自身的事项；家族级事项见根 `docs/总体设计.md` 及基座侧 backlog。

### T-1 · 打印坐标系错配修复（Margins 置 0 方案）的真机目检 — P1 · 已裁决并修复落地（2026-12-12，待真机目检确认）

- **来源**：二轮复核 M3（[审查报告-2026-12-12-规则挂载首批二轮复核.md](archive/审查报告-2026-12-12-规则挂载首批二轮复核.md)）。
- **背景**：审查证实 `PrintHelper` 原实现 `OriginAtMargins=false` 时 Graphics 原点（可打印区系）与 `MarginBounds`（页面系）叠加，打印内容整体偏移打印机硬边距 2~6mm，破坏毫米定位承诺（PDF/OFD 导出无此偏移）。已修：`PrintBitmaps`/`PrintTemplateWithDialog` 两处改 `OriginAtMargins=true`，依据 MSDN 明文行为，但无打印环境未实测。
- **待办**：真机目检最终确认——打印同一模板（Samples 目检入口），核对打印件与 PDF 对照件版面一致（四角十字与标尺刻度直尺量取，允差 ±2mm）、无内容被推入不可打印区。（原「回评 DrawFit 按 VisibleClipBounds 收敛」备选方案已被 Margins 置 0 方案取代，探针实测证明无需回评。）
- **决策状态**：已裁决并修复落地（待真机目检确认）。
- **2026-12-12 实测进展**：原「`OriginAtMargins=true` 单独修复」经探针在真实 PrintPage 事件实测（Microsoft Print to PDF，HardMargin=0，A4 827x1169，1/100 inch）证实**无效**：true 模式下 Graphics 原点平移到 `(Margins.Left, Margins.Top)=(100,100)`，而 `e.MarginBounds` 恒为页面系 (100,100,627,969) 不随其调整——双重边距叠加使内容落在约 50.8mm 处，且 PrintDocument 默认 1 英寸边距把 A4 位图缩至约 0.758 倍。已按用户批准的 Margins 置 0 方案修复：`PrintBitmaps`/`PrintTemplateWithDialog` 固定 `Margins=(0,0,0,0)`（保持 `OriginAtMargins=true`），`PrintTemplateWithDialog` 在用户确认对话框后、`Print()` 前再强制归零一次（兜底对话框改写 DefaultPageSettings；WinForms PrintDialog 无 AllowMargins 属性，其 UI 本身不含边距项）——true 模式原点=纸张角、MarginBounds=整页 (0,0,827,1169)、DrawFit ≈1:1，模板毫米坐标与 PDF/OFD 逐点一致；硬边距内内容会被物理裁切（模板内容距纸边 ≥ 硬边距即可安全）。Samples 新增目检入口（`print` / `print <打印机名>` / `print-dialog`，PDF 对照件在 %TEMP%\kaiwu-print-inspection\）。最终真机目检待执行。

### T-2 · TcpPipeline 重连/生命周期路径测试债 — P1 · 已完成（2026-12-12）

- **来源**：首轮审查 M-2（[审查报告-2026-12-11-规则挂载首批.md](archive/审查报告-2026-12-11-规则挂载首批.md)），二轮复核维持原判。
- **完成情况（2026-12-12，随 1.0.0 出包前补齐）**：余下三条全部补齐并经独立复审收口——重复 `ConnectAsync`（`KwTcpClient_SecondConnectWhileConnected_ThrowsInvalidOperation_KeepsOriginalConnection`，锚定 KwTcpClient.cs:101-102：抛 `InvalidOperationException` 且原连接不受影响）、`CloseAsync` 与 `ConnectAsync` 并发（`KwTcpClient_ConcurrentConnectAndClose_Serialized_NoDeadlock_ConvergesToConsistentState`，生命周期锁串行化，收敛 connected/closed 二选一且事件计数严格对应）、Active 回调窗口内 `CloseAsync`（`KwTcpClient_CloseAsyncDuringActiveCallback_LoopNullBranch_ClosesWithoutReentryOrDeadlock`，loop-null 分支回归守护）。此前已补的条目：Dispose 后 `CloseAsync` 无操作（二轮）、已连接实例 Dispose 关闭链路（2026-12-12 早批）。审查结论：可收口，1 条 Low 注释措辞已修、1 条 Low（失败路径 server 未显式释放，仅测试失败时发生）有理由不修。测试基线 473 → 476。
- **决策状态**：已完成（2026-12-12）。

### T-3 · 发布落版：CHANGELOG 建档 + 版本号推进 — P1 · 已完成建档与落版（2026-12-12，用户裁决 1.0.0）；发布动作待执行

- **来源**：首轮审查 §2 规则落地结论（§10 版本纪律：仓库无 CHANGELOG、Toolkit 仍 0.0.1）+ 二轮复核遗留待办。
- **已完成（2026-12-12，用户裁决版本号 1.0.0，初裁 0.1.0 后经用户批准改判正式版）**：
  1. `CHANGELOG.md` 建档（Keep a Changelog 格式），1.0.0 段落账 7 新模块 / 命名统一 / 两轮审查修复与行为变化 / 已知限制；
  2. `<Version>` 0.0.1 → **1.0.0**（csproj 单一事实源），AGENT.md §3 版本行、README 发布流程示例、本地陈旧 0.0.1 nupkg 已同步清理；
  3. CI 发布链路此前已就位（Tag↔Version 动态校验 + 0 警告门禁 + concurrency）。
- **待执行（发布动作，已获用户批准出包，2026-12-12）**：提交本批改动 → `git tag v1.0.0 && git push origin v1.0.0` 触发 CI 发布至 NuGet.org；T-1 打印目检未完成不阻塞本版出包（作为已知限制随 1.0.0 发布）。
- **决策状态**：已裁决（2026-12-12，用户指令：CHANGELOG 建档 + 版本推进 1.0.0；发布动作已获用户批准）。
