using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using KaiWu.Toolkit.Json;
using Xunit;

namespace KaiWu.Toolkit.Tests
{
public class JsonHelperTests
{
    /// <summary>含属性 + 公共字段的测试对象（验证 IncludeFields 约定）。</summary>
    private sealed class Person
    {
        public string Name { get; set; } = string.Empty;
        public int Age { get; set; }
        public string Nick = string.Empty; // 公共字段
        public DateTime Birthday { get; set; }
    }

    /// <summary>元组作为成员字段的测试对象。</summary>
    private sealed class Point
    {
        public string Label { get; set; } = string.Empty;
        public (int X, int Y) Coord;
    }

    // ---------- 基础类型 ----------

    [Fact]
    public void ToJson_Primitives()
    {
        Assert.Equal("42", 42.ToJson());
        Assert.Equal("\"abc\"", "abc".ToJson());
        Assert.Equal("true", true.ToJson());
        Assert.Equal("1.5", 1.5d.ToJson());
        Assert.Null(((object?)null).ToJson());
    }

    [Fact]
    public void ToJson_ChineseNotEscaped()
    {
        Assert.Equal("\"中文\"", "中文".ToJson());
    }

    [Fact]
    public void FromJson_Primitives_RoundTrip()
    {
        Assert.Equal(42, JsonHelper.FromJson<int>("42"));
        Assert.Equal("abc", JsonHelper.FromJson<string>("\"abc\""));
        Assert.True(JsonHelper.FromJson<bool>("true"));
        Assert.Equal(1.5d, JsonHelper.FromJson<double>("1.5"));
        // 基础类型可作对象成员
        var json = 3.14.ToJson();
        Assert.Equal(3.14d, JsonHelper.FromJson<double>(json));
    }

    // ---------- 普通对象（属性 + 公共字段） ----------

    [Fact]
    public void ToJson_Object_IncludesPropertiesAndFields()
    {
        var person = new Person { Name = "张三", Age = 20, Nick = "ZS" };
        var json = JsonHelper.ToJson(person);

        Assert.Contains("\"Name\":\"张三\"", json);
        Assert.Contains("\"Age\":20", json);
        Assert.Contains("\"Nick\":\"ZS\"", json); // 公共字段参与序列化
    }

    [Fact]
    public void FromJson_Object_RoundTrip_WithField()
    {
        var person = new Person { Name = "李四", Age = 30, Nick = "LS", Birthday = new DateTime(1996, 5, 1) };
        var json = JsonHelper.ToJson(person);
        var back = JsonHelper.FromJson<Person>(json);

        Assert.NotNull(back);
        Assert.Equal(person.Name, back!.Name);
        Assert.Equal(person.Age, back.Age);
        Assert.Equal(person.Nick, back.Nick);
        Assert.Equal(person.Birthday, back.Birthday);
    }

    [Fact]
    public void FromJson_Object_PropertyNamesCaseInsensitive()
    {
        var back = JsonHelper.FromJson<Person>("{\"name\":\"王五\",\"AGE\":25,\"Nick\":\"WW\"}");
        Assert.NotNull(back);
        Assert.Equal("王五", back!.Name);
        Assert.Equal(25, back.Age);
        Assert.Equal("WW", back.Nick);
    }

    [Fact]
    public void ToJson_AnonymousObject()
    {
        var json = JsonHelper.ToJson(new { Name = "anon", Value = 7 });
        Assert.Contains("\"Name\":\"anon\"", json);
        Assert.Contains("\"Value\":7", json);
        Assert.Equal(7, JsonHelper.FromJson<int>(JsonHelper.ToJson(7)));
    }

    // ---------- 集合 / 字典 / 数组 ----------

    [Fact]
    public void ToJson_Collections()
    {
        Assert.Equal("[1,2,3]", new List<int> { 1, 2, 3 }.ToJson());
        Assert.Equal("[\"a\",\"b\"]", new[] { "a", "b" }.ToJson());
        Assert.Equal("[1,2,3]", new[] { 1, 2, 3 }.ToJson());
    }

    [Fact]
    public void ListToJson_NullAndEmpty()
    {
        Assert.Equal("[]", JsonHelper.ListToJson<int>(null));
        Assert.Equal("[]", JsonHelper.ListToJson(new List<int>()));
        Assert.Equal("[]", ((IEnumerable<int>?)null).ToJsonList());
    }

    [Fact]
    public void ListToJson_Indented()
    {
        var json = JsonHelper.ListToJson(new[] { 1, 2 }, indented: true);
        Assert.Contains("\n", json); // 缩进输出
        Assert.Contains("1", json);
    }

    [Fact]
    public void JsonToList_RoundTrip_And_EmptyOnFailure()
    {
        Assert.Equal(new[] { 1, 2, 3 }, JsonHelper.JsonToList<int>("[1,2,3]"));
        Assert.Equal(new[] { "x" }, JsonHelper.JsonToList<string>("[\"x\"]"));

        Assert.Empty(JsonHelper.JsonToList<int>("not json"));
        Assert.Empty(JsonHelper.JsonToList<int>("{}"));          // 对象非数组
        Assert.Empty(JsonHelper.JsonToList<int>("\"abc\""));     // 元素类型不匹配
        Assert.Empty(JsonHelper.JsonToList<int>(null));
        Assert.Empty(JsonHelper.JsonToList<int>("  "));
    }

    [Fact]
    public void TryJsonToList_Behavior()
    {
        Assert.True(JsonHelper.TryJsonToList<int>("[1,2]", out var ok));
        Assert.Equal(new[] { 1, 2 }, ok);

        Assert.False(JsonHelper.TryJsonToList<int>("bad", out var bad));
        Assert.Empty(bad);
    }

    [Fact]
    public void Dictionary_RoundTrip()
    {
        var dict = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
        var json = JsonHelper.ToJson(dict);
        Assert.Equal("{\"a\":1,\"b\":2}", json);

        var back = JsonHelper.JsonToDictionary<int>(json);
        Assert.Equal(2, back.Count);
        Assert.Equal(1, back["a"]);
        Assert.Equal(2, back["b"]);
    }

    [Fact]
    public void JsonToDictionary_EmptyOnFailure()
    {
        Assert.Empty(JsonHelper.JsonToDictionary<int>("[]"));
        Assert.Empty(JsonHelper.JsonToDictionary<int>("bad"));
        Assert.Empty(JsonHelper.JsonToDictionary<int>(null));

        var back = JsonHelper.JsonToDictionary<string>("{\"k\":\"v\",\"n\":null}");
        Assert.Equal(2, back.Count);
        Assert.Null(back["n"]); // null 值原样保留
    }

    // ---------- 元组（ValueTuple ↔ JSON 数组） ----------

    [Fact]
    public void ToJson_Tuple_IsArrayForm()
    {
        Assert.Equal("[1,\"a\"]", JsonHelper.ToJson((1, "a")));
        Assert.Equal("[1,\"a\",3.5]", JsonHelper.ToJson((1, "a", 3.5d)));
    }

    [Fact]
    public void FromJson_Tuple_RoundTrip()
    {
        var back = JsonHelper.FromJson<(int, string)>("[1,\"a\"]");
        Assert.Equal((1, "a"), back);
    }

    [Fact]
    public void Tuple_EightElements_RoundTrip()
    {
        var tuple = (1, 2, 3, 4, 5, 6, 7, 8);
        var json = JsonHelper.ToJson(tuple);
        Assert.Equal("[1,2,3,4,5,6,7,8]", json); // 8 元嵌套 Rest 展平
        Assert.Equal(tuple, JsonHelper.FromJson<(int, int, int, int, int, int, int, int)>(json));
    }

    [Fact]
    public void Tuple_Nested_RoundTrip()
    {
        var nested = ((1, "a"), 2.5d);
        var json = JsonHelper.ToJson(nested);
        Assert.Equal("[[1,\"a\"],2.5]", json);
        Assert.Equal(nested, JsonHelper.FromJson<((int, string), double)>(json));
    }

    [Fact]
    public void Tuple_InCollections_RoundTrip()
    {
        var list = new List<(int, string)> { (1, "a"), (2, "b") };
        var json = JsonHelper.ListToJson(list);
        Assert.Equal("[[1,\"a\"],[2,\"b\"]]", json);

        var back = JsonHelper.JsonToList<(int, string)>(json);
        Assert.Equal(list, back);
    }

    [Fact]
    public void Tuple_AsClassField_RoundTrip()
    {
        var point = new Point { Label = "P1", Coord = (3, 4) };
        var json = JsonHelper.ToJson(point);
        Assert.Contains("\"Coord\":[3,4]", json);

        var back = JsonHelper.FromJson<Point>(json);
        Assert.NotNull(back);
        Assert.Equal("P1", back!.Label);
        Assert.Equal((3, 4), back.Coord);
    }

    [Fact]
    public void FromJson_Tuple_MismatchedArray_Fails()
    {
        // 元素个数不符 → 失败返回默认值，不抛异常
        Assert.Equal(default((int, string)), JsonHelper.FromJson<(int, string)>("[1]"));
        Assert.Equal(default((int, string)), JsonHelper.FromJson<(int, string)>("[1,\"a\",true]"));
        Assert.Equal(default((int, string)), JsonHelper.FromJson<(int, string)>("{\"item1\":1}")); // 对象形态不支持
    }

    // ---------- Try / Parse / 校验 ----------

    [Fact]
    public void FromJson_Failure_ReturnsDefaultValue()
    {
        Assert.Equal(0, JsonHelper.FromJson<int>("abc"));
        Assert.Equal(99, JsonHelper.FromJson<int>("abc", 99));        // 自定义默认值
        Assert.Null(JsonHelper.FromJson<string>("123"));               // 类型不匹配 → null
        Assert.Null(JsonHelper.FromJson<string>(null));
        Assert.Equal("x", JsonHelper.FromJson<string>(null, "x"));
    }

    [Fact]
    public void TryFromJson_Behavior()
    {
        Assert.True(JsonHelper.TryFromJson<int>("42", out var ok));
        Assert.Equal(42, ok);

        Assert.False(JsonHelper.TryFromJson<int>("abc", out var bad));
        Assert.Equal(0, bad);
        Assert.False(JsonHelper.TryFromJson<Person>(null, out var nullCase));
        Assert.Null(nullCase);
    }

    [Fact]
    public void ParseJson_StrictThrows()
    {
        Assert.Equal(42, JsonHelper.ParseJson<int>("42"));
        Assert.ThrowsAny<Exception>(() => JsonHelper.ParseJson<int>("abc"));
        Assert.ThrowsAny<Exception>(() => JsonHelper.ParseJson<int>(string.Empty));
    }

    [Fact]
    public void IsValidJson_And_ToJsonElement()
    {
        Assert.True(JsonHelper.IsValidJson("{\"a\":1}"));
        Assert.True(JsonHelper.IsValidJson("[1,2]"));
        Assert.True(JsonHelper.IsValidJson("42"));
        Assert.False(JsonHelper.IsValidJson("{a:1}"));
        Assert.False(JsonHelper.IsValidJson(""));
        Assert.False(JsonHelper.IsValidJson(null));

        var element = JsonHelper.ToJsonElement("{\"a\":1,\"b\":\"中文\"}");
        Assert.NotNull(element);
        Assert.Equal(1, element!.Value.GetProperty("a").GetInt32());
        Assert.Equal("中文", element.Value.GetProperty("b").GetString());
        Assert.Null(JsonHelper.ToJsonElement("bad"));
    }

    [Fact]
    public void TryToJson_CycleReference_ReturnsFalse()
    {
        var a = new Node();
        var b = new Node { Peer = a };
        a.Peer = b; // 循环引用

        Assert.False(JsonHelper.TryToJson(a, out var json));
        Assert.Null(json);
        Assert.True(JsonHelper.TryToJson(new Node(), out var ok));
        Assert.Contains("\"Peer\":null", ok);
    }

    [Fact]
    public void ToJson_Indented()
    {
        var person = new Person { Name = "a", Age = 1 };
        var json = JsonHelper.ToJson(person, indented: true);
        Assert.Contains("\n", json);
        Assert.Contains("\"Name\": \"a\"", json); // 缩进格式冒号后带空格

        var compact = JsonHelper.ToJson(person);
        Assert.DoesNotContain("\n", compact);
    }

    [Fact]
    public void TryToJson_UserConverterThrows_ReturnsFalse_NotThrows()
    {
        // STJ 对转换器内部抛出的非 JsonException 异常原样穿透（不包装）；
        // Try 系列必须 catch 兜底而不是只筛 JsonException（历史 bug：用户 getter/转换器抛 NRE 会穿透 Try）
        Assert.False(JsonHelper.TryToJson(new ThrowingObject(), out string? json));
        Assert.Null(json);
        Assert.True(JsonHelper.IsValidJson(JsonHelper.ToJson(new Person { Name = "a" }))); // 正常路径不受影响
    }

    [Fact]
    public void ValueTuple_DeepRestChain_RoundTrip()
    {
        // 9 元链：C# 编译器对"第 8 元本身是元组"会额外包一层 ValueTuple`1（往返保真），故 JSON 为嵌套数组
        // [1..7,[8,9]]——转换器须按名称查找 Rest（不依赖字段序号）并递归展开任意深度
        var value = (1, 2, 3, 4, 5, 6, 7, (8, 9));
        string json = JsonHelper.ToJson(value)!; // 非空对象序列化结果非 null
        Assert.Equal("[1,2,3,4,5,6,7,[8,9]]", json);
        var restored = JsonHelper.FromJson(json, defaultValue: value);
        Assert.Equal(value, restored);

        // 纯平 9 元（编译器规范化为 ValueTuple`8 + Rest=ValueTuple`2，Rest 层装第 8/9 两元）：JSON 为平铺数组
        var flat = (1, 2, 3, 4, 5, 6, 7, 8, 9);
        Assert.Equal("[1,2,3,4,5,6,7,8,9]", JsonHelper.ToJson(flat));
        Assert.Equal(flat, JsonHelper.FromJson("[1,2,3,4,5,6,7,8,9]", defaultValue: flat));
    }

    /// <summary>序列化时抛非 JsonException 异常的测试对象（经 [JsonConverter] 注解的自定义转换器）。</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(ThrowingObjectConverter))]
    private sealed class ThrowingObject
    {
        public string Name { get; set; } = "boom";
    }

    private sealed class ThrowingObjectConverter : SimpleJsonConverter<ThrowingObject>
    {
        protected override object? WriteValue(ThrowingObject value)
            => throw new NullReferenceException("用户转换器内部异常（模拟属性 getter 抛 NRE）");

        protected override bool TryReadValue(JsonElement element, out ThrowingObject value)
        {
            value = new ThrowingObject();
            return true;
        }
    }

    private sealed class Node
    {
        public Node? Peer { get; set; }
    }
}
}
