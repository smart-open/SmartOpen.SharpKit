using System;
using System.Collections.Generic;
using System.Linq;
namespace KaiWu.Toolkit.Base
{
/// <summary>
/// 分页结果基类。可直接实例化，也可让业务分页 DTO 继承以复用分页元数据。
/// </summary>
/// <typeparam name="T">记录类型。</typeparam>
public class PagedResult<T>
{
    /// <summary>当前页数据（无数据时为空集合，不为 null）。</summary>
    public IReadOnlyList<T> Items { get; set; } = Array.Empty<T>();

    /// <summary>总记录数。</summary>
    public long TotalCount { get; set; }

    /// <summary>当前页码（从 1 开始）。</summary>
    public int PageIndex { get; set; } = 1;

    /// <summary>每页条数。</summary>
    public int PageSize { get; set; } = 20;

    /// <summary>总页数（至少按 1 页计算）。</summary>
    public long TotalPages
        => PageSize <= 0 ? 0 : Math.Max(1, (TotalCount + PageSize - 1) / PageSize);

    /// <summary>是否还有上一页。</summary>
    public bool HasPrevious => PageIndex > 1;

    /// <summary>是否还有下一页。</summary>
    public bool HasNext => PageIndex < TotalPages;

    /// <summary>
    /// 由查询参数与当前页数据构造分页结果（分页元数据取自 query）。
    /// </summary>
    public static PagedResult<T> Create(IReadOnlyList<T> items, long totalCount, PagedQuery query)
    {
        if (query is null) throw new ArgumentNullException(nameof(query));
        return new PagedResult<T>
        {
            Items = items ?? Array.Empty<T>(),
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>构造一个空结果（页码/页大小可选，默认第 1 页 20 条）。</summary>
    public static PagedResult<T> Empty(PagedQuery? query = null)
        => query is null
            ? new PagedResult<T>()
            : Create(Array.Empty<T>(), 0, query);
}
}
