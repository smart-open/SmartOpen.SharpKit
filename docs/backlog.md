# 产品规划 backlog · KaiWu.Toolkit

> 按《规则驱动开发》§8.1 维护：MVP 之外的功能与改进项，按优先级排序，注明来源与决策状态。
> 优先级：P0（立即）> P1（近期）> P2（待定）；决策状态：待裁决 / 已裁决 / 已完成。
> 本文件只记录 KaiWu.Toolkit 子项目自身的事项；家族级事项见根 `docs/总体设计.md` 及基座侧 backlog。

### T-1 · 打印 OriginAtMargins 修复的真实打印机目检 — P1 · 已裁决（2026-12-12，待打印机环境执行）

- **来源**：二轮复核 M3（[审查报告-2026-12-12-规则挂载首批二轮复核.md](archive/审查报告-2026-12-12-规则挂载首批二轮复核.md)）。
- **背景**：审查证实 `PrintHelper` 原实现 `OriginAtMargins=false` 时 Graphics 原点（可打印区系）与 `MarginBounds`（页面系）叠加，打印内容整体偏移打印机硬边距 2~6mm，破坏毫米定位承诺（PDF/OFD 导出无此偏移）。已修：`PrintBitmaps`/`PrintTemplateWithDialog` 两处改 `OriginAtMargins=true`，依据 MSDN 明文行为，但无打印环境未实测。
- **待办**：在有真实打印机的环境打印同一模板，目检打印输出与 PDF/OFD 导出的版面一致性（重点：位置对齐、无内容被推入不可打印区）。注意 `OriginAtMargins=true` 在用户边距小于硬边距时可能裁切——若实测发现问题，回评 `DrawFit` 按 `e.Graphics.VisibleClipBounds` 收敛的备选方案。
- **决策状态**：已裁决（修复方案已定并落地，目检为交付前确认动作）。

### T-2 · TcpPipeline 重连/生命周期路径测试债 — P1 · 已完成（2026-12-12）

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
