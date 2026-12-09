using System;
using System.Collections.Generic;
namespace KaiWu.Toolkit.Base
{
/// <summary>
/// 数据模型基类：主键 + 审计时间字段，并继承 <see cref="ObservableObject"/>，
/// 属性变更自动通知（WinForms 数据绑定 / MVVM 场景直接可用）。
/// </summary>
/// <typeparam name="TId">主键类型（long / Guid / string 等）。</typeparam>
public abstract class ModelBase<TId> : ObservableObject
{
    private TId _id = default!;
    private DateTime _createdTime = DateTime.Now;
    private DateTime _updatedTime = DateTime.Now;

    /// <summary>主键。</summary>
    public TId Id
    {
        get => _id;
        set => SetProperty(ref _id, value);
    }

    /// <summary>创建时间（构造时默认取当前本地时间）。</summary>
    public DateTime CreatedTime
    {
        get => _createdTime;
        set => SetProperty(ref _createdTime, value);
    }

    /// <summary>最后更新时间（构造时默认取当前本地时间）。</summary>
    public DateTime UpdatedTime
    {
        get => _updatedTime;
        set => SetProperty(ref _updatedTime, value);
    }

    /// <summary>是否为尚未持久化的新记录（Id 为类型默认值，如 0 / null / Guid.Empty，视为新记录）。</summary>
    public bool IsNew => EqualityComparer<TId>.Default.Equals(_id, default!);

    /// <summary>标记为已更新：将 <see cref="UpdatedTime"/> 刷新为当前时间。</summary>
    public void MarkUpdated() => UpdatedTime = DateTime.Now;

    /// <summary>标记为新建：将 <see cref="CreatedTime"/> 与 <see cref="UpdatedTime"/> 一并刷新为当前时间。</summary>
    public void MarkCreated()
    {
        var now = DateTime.Now;
        CreatedTime = now;
        UpdatedTime = now;
    }

    /// <inheritdoc />
    public override string ToString() => $"{GetType().Name} [{Id}]";
}

/// <summary>
/// 数据模型基类（long 主键约定版）。常规业务模型直接继承即可：
/// <code>public class Device : ModelBase { public string Name { get; set; } = ""; }</code>
/// </summary>
public abstract class ModelBase : ModelBase<long>
{
}
}
