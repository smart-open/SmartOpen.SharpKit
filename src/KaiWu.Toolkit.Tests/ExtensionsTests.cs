using System;
using System.Collections.Generic;
using Xunit;
using KaiWu.Toolkit.Extensions;

namespace KaiWu.Toolkit.Tests
{
public class ExtensionsTests
{
    private enum LogLevel
    {
        Info,
        Verbose
    }

    [Theory]
    [InlineData("8080", 80, 8080)]
    [InlineData("abc", 80, 80)]
    [InlineData(null, 80, 80)]
    [InlineData("", 0, 0)]
    public void ToIntOrDefault_Works(string? value, int fallback, int expected)
        => Assert.Equal(expected, value.ToIntOrDefault(fallback));

    [Fact]
    public void String_NullChecks_Work()
    {
        Assert.True(((string?)null).IsNullOrEmpty());
        Assert.True("".IsNullOrEmpty());
        Assert.False(" ".IsNullOrEmpty());
        Assert.True(" \t".IsNullOrWhiteSpace());
        Assert.False("a".IsNullOrWhiteSpace());
    }

    [Fact]
    public void Truncate_AppendsSuffixOnlyWhenNeeded()
    {
        Assert.Equal("一二...", "一二三四五六".Truncate(5));
        Assert.Equal("abc", "abc".Truncate(5));
        Assert.Null(((string?)null).Truncate(5));
        Assert.Equal("ab", "abcdef".Truncate(2, ""));
        Assert.Equal("", "abcdef".Truncate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => "abc".Truncate(-1));
    }

    [Fact]
    public void Truncate_And_SafeSubstring_DoNotSplitSurrogatePairs()
    {
        // "𝕏" 是代理对（2 char，U+1D54F 数学字母）：截断点落在中间会产生孤立代理项
        var s = "a𝕏bcd"; // a,𝕏(2char),b,c,d → 6 char

        // maxLength=5 → cut=2 恰落在代理对中间 → 回退 1 char，尾字符不得是孤立代理项
        var truncated = s.Truncate(5)!;
        Assert.Equal("a...", truncated);
        Assert.False(char.IsSurrogate(truncated[truncated.Length - 1]));

        // 完整代理对正常保留
        var pair = s.SafeSubstring(1, 2);
        Assert.True(char.IsHighSurrogate(pair[0]));
        Assert.True(char.IsLowSurrogate(pair[1]));
        Assert.Equal(2, pair.Length);
    }

    [Fact]
    public void SafeSubstring_ClampsOutOfRange()
    {
        Assert.Equal("bc", "abcd".SafeSubstring(1, 2));
        Assert.Equal("cd", "abcd".SafeSubstring(2, 100));
        Assert.Equal("ab", "abcd".SafeSubstring(-5, 2));
        Assert.Equal("", "abcd".SafeSubstring(10, 2));
        Assert.Equal("", "abcd".SafeSubstring(0, 0));
        Assert.Equal("", ((string?)null).SafeSubstring(0, 2));
    }

    [Fact]
    public void ToEnum_ParsesCaseInsensitiveAndFallsBack()
    {
        Assert.Equal(LogLevel.Verbose, "verbose".ToEnum<LogLevel>());
        Assert.Equal(LogLevel.Info, "unknown".ToEnum<LogLevel>(LogLevel.Info));
        Assert.Null("unknown".ToEnum<LogLevel>());
    }

    [Fact]
    public void ListExtensions_Work()
    {
        Assert.True(((string[]?)null).IsNullOrEmpty());
        Assert.True(Array.Empty<string>().IsNullOrEmpty());
        Assert.False(new[] { "a" }.IsNullOrEmpty());

        var visited = new List<int>();
        var errors = new List<int>();
        new[] { 1, 2, 3, 4 }.ForEachSafe(
            i =>
            {
                if (i == 2)
                    throw new InvalidOperationException();
                visited.Add(i);
            },
            (i, _) => errors.Add(i));

        Assert.Equal(new[] { 1, 3, 4 }, visited);
        Assert.Equal(new[] { 2 }, errors);

        var copy = new[] { 1, 2 }.AsReadOnlyCopy();
        Assert.Equal(2, copy.Count);
        Assert.Empty(((int[]?)null).AsReadOnlyCopy());
    }
}
}
