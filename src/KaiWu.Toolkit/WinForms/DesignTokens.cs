#if WINDOWS
using System;
using System.Drawing;

namespace KaiWu.Toolkit.WinForms
{
/// <summary>
/// 统一设计令牌：颜色、字体、间距常量。界面所有控件的配色/字体/间距从此处取值，
/// 避免散落魔法数字，保证全程序视觉一致。
/// </summary>
public static class DesignTokens
{
    // —— 品牌色（主操作/状态语义）——
    /// <summary>主色：按钮、选中态。</summary>
    public static readonly Color Primary = Color.FromArgb(37, 99, 235);

    /// <summary>主色悬停态。</summary>
    public static readonly Color PrimaryHover = Color.FromArgb(29, 78, 216);

    /// <summary>成功/运行中。</summary>
    public static readonly Color Success = Color.FromArgb(22, 163, 74);

    /// <summary>警告（如报警未确认）。</summary>
    public static readonly Color Warning = Color.FromArgb(217, 119, 6);

    /// <summary>危险/故障/停止。</summary>
    public static readonly Color Danger = Color.FromArgb(220, 38, 38);

    // —— 界面底色 ——
    /// <summary>窗体背景。</summary>
    public static readonly Color Background = Color.FromArgb(245, 247, 250);

    /// <summary>面板/卡片表面。</summary>
    public static readonly Color Surface = Color.White;

    /// <summary>边框。</summary>
    public static readonly Color Border = Color.FromArgb(209, 213, 219);

    /// <summary>主文本。</summary>
    public static readonly Color TextPrimary = Color.FromArgb(17, 24, 39);

    /// <summary>次级文本（标签、说明）。</summary>
    public static readonly Color TextSecondary = Color.FromArgb(107, 114, 128);

    // —— 字体（统一微软雅黑，工控屏显清晰）——
    /// <summary>正文（9pt）。</summary>
    public static readonly Font FontBody = new Font("Microsoft YaHei UI", 9F);

    /// <summary>标题/分组标题（10.5pt 加粗）。</summary>
    public static readonly Font FontTitle = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);

    /// <summary>等宽（PLC 地址、数值、日志）。</summary>
    public static readonly Font FontMonospace = new Font("Consolas", 9F);

    // —— 间距（px）——
    public const int SpaceXs = 4;
    public const int SpaceSm = 8;
    public const int SpaceMd = 12;
    public const int SpaceLg = 16;
    public const int SpaceXl = 24;

    // —— 控件统一尺寸 ——
    /// <summary>按钮高度。</summary>
    public const int ButtonHeight = 30;

    /// <summary>输入框高度。</summary>
    public const int InputHeight = 28;

    /// <summary>表格行高。</summary>
    public const int RowHeight = 34;
}
}
#endif
