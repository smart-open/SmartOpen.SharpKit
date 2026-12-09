#if WINDOWS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.ComponentModel;
using System.Reflection;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.WinForms
{
/// <summary>
/// ComboBox 辅助扩展：绑定枚举（显示 Description 文本）、绑定实体列表、
/// 按文本/值安全选中、重绑定时挂起选择事件防止重复触发。
/// </summary>
public static class ComboBoxExtensions
{
    private sealed class ComboItem
    {
        public string Text { get; set; } = "";
        public object? Value { get; set; }
        public object? Source { get; set; }
    }

    /// <summary>绑定枚举（显示 Description 特性文本，无则枚举名；SelectedValue 即枚举值本身）。</summary>
    public static void BindEnum<TEnum>(this ComboBox combo, bool sortByName = false)
        where TEnum : struct, Enum
    {
        var items = EnumHelper.GetValues<TEnum>()
            .Select(v => new ComboItem { Text = EnumHelper.GetDescription(v), Value = v, Source = v })
            .ToList();
        if (sortByName)
            items = items.OrderBy(i => i.Text, StringComparer.OrdinalIgnoreCase).ToList();

        Bind(combo, items);
    }

    /// <summary>绑定实体列表（值即实体本身）；重绑定时恢复原选中项、挂起选择事件。</summary>
    public static void BindList<T>(this ComboBox combo, IEnumerable<T> items, Func<T, string> textSelector)
        where T : notnull
        => BindList(combo, items, textSelector, item => item);

    /// <summary>绑定实体列表并指定取值函数；重绑定时恢复原选中值（由 <see cref="Bind"/> 内部实现）、挂起选择事件。</summary>
    public static void BindList<T>(this ComboBox combo, IEnumerable<T> items, Func<T, string> textSelector, Func<T, object?> valueSelector)
        => Bind(combo, items
            .Select(i => new ComboItem { Text = textSelector(i), Value = valueSelector(i), Source = i })
            .ToList());

    /// <summary>按值选中（枚举绑定/自定义取值函数场景）；未找到返回 false 且不改变当前选择。</summary>
    public static bool SelectByValue(this ComboBox combo, object? value)
    {
        if (!(combo.DataSource is List<ComboItem> list))
            return false;
        var match = list.FirstOrDefault(i => Equals(i.Value, value));
        if (match is null)
            return false;
        combo.SelectedItem = match;
        return true;
    }

    /// <summary>按显示文本选中（默认忽略大小写）；未找到返回 false 且不改变当前选择。</summary>
    public static bool SelectByText(this ComboBox combo, string? text, bool ignoreCase = true)
    {
        if (text is null || !(combo.DataSource is List<ComboItem> list))
            return false;
        var match = list.FirstOrDefault(i => string.Equals(i.Text, text,
            ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        if (match is null)
            return false;
        combo.SelectedItem = match;
        return true;
    }

    /// <summary>取当前选中的枚举值（未选中或不匹配返回 null）。</summary>
    public static TEnum? GetSelectedEnum<TEnum>(this ComboBox combo) where TEnum : struct, Enum
        => combo.SelectedValue is TEnum value ? (TEnum?)value : null;

    /// <summary>取当前选中的实体（BindList 绑定时 Source 即原实体；未选中返回 default）。</summary>
    public static T? GetSelectedSource<T>(this ComboBox combo) where T : class
        => combo.SelectedItem is ComboItem { Source: T source } ? source : default;

    /// <summary>解除绑定。</summary>
    public static void Unbind(this ComboBox combo)
        => SuspendSelectionEvents(combo, () => combo.DataSource = null);

    private static void Bind(ComboBox combo, List<ComboItem> items)
    {
        var restoreValue = combo.SelectedValue;
        SuspendSelectionEvents(combo, () =>
        {
            combo.DataSource = null;
            combo.DisplayMember = nameof(ComboItem.Text);
            combo.ValueMember = nameof(ComboItem.Value);
            combo.DataSource = items;
            if (restoreValue != null)
                combo.SelectedItem = items.FirstOrDefault(i => Equals(i.Value, restoreValue));
        });
    }

    /// <summary>
    /// 挂起 SelectedIndexChanged / SelectedValueChanged 事件执行动作后再挂回
    /// （重绑定时防事件重复触发；反射失败且动作尚未执行时才直接执行兜底，绝不重复执行动作）。
    /// </summary>
    private static void SuspendSelectionEvents(ComboBox combo, Action action)
    {
        var executed = false; // 动作是否已执行过：异常兜底路径据此避免双份副作用
        try
        {
            var events = (EventHandlerList?)typeof(Component)
                .GetProperty("Events", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.GetValue(combo);
            if (events is null)
            {
                executed = true;
                action();
                return;
            }

            var suspendedKeys = new List<object>();
            var suspendedHandlers = new List<Delegate>();

            foreach (var keyName in new[] { "EventSelectedIndexChanged", "EventSelectedValueChanged" })
            {
                var key = typeof(ListControl).GetField(keyName, BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
                          ?? typeof(Control).GetField(keyName, BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
                if (key is null)
                    continue;
                var handler = events[key];
                if (handler is null)
                    continue;
                events.RemoveHandler(key, handler);
                suspendedKeys.Add(key);
                suspendedHandlers.Add(handler);
            }

            executed = true;
            try
            {
                action();
            }
            finally
            {
                for (var i = 0; i < suspendedKeys.Count; i++)
                    events.AddHandler(suspendedKeys[i], suspendedHandlers[i]);
            }
        }
        catch when (!executed)
        {
            action(); // 仅反射阶段失败（动作尚未执行）才兜底直接执行
        }
    }
}
}
#endif
