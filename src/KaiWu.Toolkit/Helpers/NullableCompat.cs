// net48 的 BCL 不含 System.Diagnostics.CodeAnalysis.MaybeNullAttribute（.NET Core 3.0+/netstandard2.1 才引入），
// 而 C# 8 不允许无约束泛型参数写作 T?（CS8627）。此处内部补齐该特性仅用于编译期可空性标注，
// 运行期无任何行为；若未来目标框架升级自带同名特性，删除本文件即可。
namespace System.Diagnostics.CodeAnalysis
{
/// <summary>标注输出可能为 null（供无约束泛型返回值/out 参数使用），仅编译期可空性分析有效。</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.ReturnValue, AllowMultiple = false)]
internal sealed class MaybeNullAttribute : Attribute
{
}
}
