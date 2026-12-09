using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace KaiWu.Toolkit.Base
{
/// <summary>
/// 实现 <see cref="INotifyPropertyChanged"/> 的属性通知基类。
/// 适用于 WinForms 数据绑定、MVVM ViewModel 等需要属性变更通知的场景。
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 设置支持字段的值；值发生变化时触发 <see cref="PropertyChanged"/> 通知。
    /// 返回是否发生了变更（未变更返回 false，且不触发通知）。
    /// </summary>
    /// <typeparam name="T">属性类型。</typeparam>
    /// <param name="field">属性的支持字段（按引用传入）。</param>
    /// <param name="value">新值。</param>
    /// <param name="propertyName">属性名（编译器自动填充，一般无需显式指定）。</param>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>
    /// 手动触发属性变更通知（用于计算属性依赖其他属性变化的场景）。
    /// propertyName 为 null 时通知所有绑定刷新（对应 string.Empty 语义）。
    /// </summary>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName ?? string.Empty));
}
}
