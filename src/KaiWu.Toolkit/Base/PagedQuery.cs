using System;
namespace KaiWu.Toolkit.Base
{
/// <summary>
/// 分页查询基类（页码从 1 开始）。
/// 属性 setter 对非法值自动修正，保证 <see cref="Skip"/> / <see cref="Take"/> 始终可用于拼 SQL/接口参数。
/// </summary>
public class PagedQuery
{
    private const int MaxPageSize = 1000;

    private int _pageIndex = 1;
    private int _pageSize = 20;

    /// <summary>页码（从 1 开始；小于 1 自动修正为 1）。</summary>
    public int PageIndex
    {
        get => _pageIndex;
        set => _pageIndex = value < 1 ? 1 : value;
    }

    /// <summary>每页条数（1 ~ 1000，越界自动修正）。</summary>
    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = value < 1 ? 1 : value > MaxPageSize ? MaxPageSize : value;
    }

    /// <summary>跳过的记录数（对应 SQL 的 OFFSET；long 计算避免页码极大时 int 溢出为负）。</summary>
    public long Skip => (long)(PageIndex - 1) * PageSize;

    /// <summary>本页取的记录数（对应 SQL 的 LIMIT）。</summary>
    public int Take => PageSize;

    /// <summary>跳转到下一页（页码上限受 <see cref="MaxPageIndex"/> 约束，避免溢出回绕到第 1 页）。</summary>
    public void NextPage()
    {
        if (PageIndex < MaxPageIndex)
            PageIndex++;
    }

    /// <summary>页码安全上限（保证 Skip 不溢出 long/int）。</summary>
    public static int MaxPageIndex => int.MaxValue / MaxPageSize;

    /// <summary>跳转到上一页（已在第 1 页时保持不变）。</summary>
    public void PreviousPage()
    {
        if (PageIndex > 1)
            PageIndex--;
    }

    /// <summary>重置到第一页（切换筛选条件后常用）。</summary>
    public void Reset() => PageIndex = 1;
}
}
