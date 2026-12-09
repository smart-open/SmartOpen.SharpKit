using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using KaiWu.Toolkit.Tracing;

namespace KaiWu.Toolkit.Tests
{
public class TraceContextTests
{
    [Fact]
    public void Begin_SetsAndRestores()
    {
        Assert.Null(TraceContext.TraceId); // 初始无链路

        string id;
        var scope = TraceContext.Begin();
        try
        {
            id = TraceContext.TraceId!;
            Assert.False(string.IsNullOrEmpty(id));
        }
        finally
        {
            scope.Dispose();
        }

        Assert.Null(TraceContext.TraceId); // Dispose 后恢复
    }

    [Fact]
    public void Begin_ExplicitTraceId_IsUsed()
    {
        using var scope = TraceContext.Begin("custom-trace-001");
        Assert.Equal("custom-trace-001", TraceContext.TraceId);
    }

    [Fact]
    public void Begin_NullOrWhitespace_GeneratesNewId()
    {
        string? id1;
        using (var s1 = TraceContext.Begin(null))
        {
            id1 = TraceContext.TraceId;
            using (var s2 = TraceContext.Begin("  "))
            {
                Assert.False(string.IsNullOrEmpty(TraceContext.TraceId));
                // 两个作用域各自生成了不同的 TraceId（原"对象引用不等"断言恒真，无验证价值）
                Assert.NotEqual(id1, TraceContext.TraceId);
            }
        }
    }

    [Fact]
    public void NestedScopes_RestoreInOrder()
    {
        using var outer = TraceContext.Begin();
        var outerId = TraceContext.TraceId!;

        string innerId;
        using (var inner = TraceContext.Begin())
        {
            innerId = TraceContext.TraceId!;
            Assert.NotEqual(outerId, innerId);
        }

        Assert.Equal(outerId, TraceContext.TraceId); // 内层 Dispose 恢复外层 ID
        outer.Dispose();
        Assert.Null(TraceContext.TraceId);
    }

    [Fact]
    public void DoubleDispose_IsSafe_AndRestoresOnlyOnce()
    {
        using var outer = TraceContext.Begin("outer");

        var scope = TraceContext.Begin("inner");
        scope.Dispose();
        scope.Dispose(); // 第二次 Dispose 不应把 Current 打回 null

        Assert.Equal("outer", TraceContext.TraceId);
    }

    [Fact]
    public void NewId_IsUnique32HexChars()
    {
        var ids = Enumerable.Range(0, 100).Select(_ => TraceContext.NewId()).ToList();
        Assert.All(ids, id => Assert.Matches("^[0-9a-f]{32}$", id));
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task TraceId_FlowsAcrossAwait()
    {
        string id;
        using (var scope = TraceContext.Begin())
        {
            id = TraceContext.TraceId!;
            await Task.Yield();          // await 之后仍在同一逻辑链路
            Assert.Equal(id, TraceContext.TraceId);

            await Task.Delay(20);        // 线程池切换后依然保持
            Assert.Equal(id, TraceContext.TraceId);
        }

        Assert.Null(TraceContext.TraceId);
    }

    [Fact]
    public async Task TraceId_FlowsIntoTaskRunChildThreads()
    {
        using var scope = TraceContext.Begin("flow-test");
        var parent = TraceContext.TraceId!;

        // 多个子线程/子任务全部继承父上下文的 traceId
        var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() => TraceContext.TraceId)).ToList();
        var observed = await Task.WhenAll(tasks);

        Assert.All(observed, id => Assert.Equal(parent, id));
    }

    [Fact]
    public async Task TraceId_ChildThreadSet_DoesNotFlowBack()
    {
        using var scope = TraceContext.Begin("parent");

        await Task.Run(() => TraceContext.Begin("child")); // 子线程里开启的作用域不会回传父线程

        Assert.Equal("parent", TraceContext.TraceId); // 印证 XML 注释：请在入口处设置 ID
    }

    [Fact]
    public void BeginIfAbsent_KeepsExistingId()
    {
        using var outer = TraceContext.Begin("from-upstream");
        using var fallback = TraceContext.BeginIfAbsent();

        Assert.Equal("from-upstream", TraceContext.TraceId); // 已有 ID，兜底不覆盖
        fallback.Dispose();
        Assert.Equal("from-upstream", TraceContext.TraceId);
    }

    [Fact]
    public void BeginIfAbsent_CreatesWhenAbsent()
    {
        using var scope = TraceContext.BeginIfAbsent();
        Assert.False(string.IsNullOrEmpty(TraceContext.TraceId));
    }
}
}
