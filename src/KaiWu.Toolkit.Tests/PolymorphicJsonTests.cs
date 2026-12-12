using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using KaiWu.Toolkit.Json;
using Xunit;
namespace KaiWu.Toolkit.Tests
{
public class PolymorphicJsonTests
{
    // ---------- 测试模型：自定义判别键 ----------

    [JsonDiscriminator("kind")]
    [JsonSubType(typeof(Cat), "cat")]
    [JsonSubType(typeof(Dog), "dog")]
    private abstract class Animal
    {
        public string Name = ""; // 父类公共字段（子类继承）
    }

    private class Cat : Animal
    {
        public int Lives { get; set; } = 9;
    }

    private sealed class Dog : Animal
    {
        public string Breed { get; set; } = "";
        public Animal? Friend; // 嵌套多态字段
    }

    // ---------- 测试模型：接口多态 + 默认判别键 ----------

    [JsonSubType(typeof(Circle), "circle")]
    [JsonSubType(typeof(Rect), "rect")]
    private interface IShape
    {
    }

    private sealed class Circle : IShape
    {
        public double Radius { get; set; }
    }

    private sealed class Rect : IShape
    {
        public double Width { get; set; }
    }

    // ---------- 测试模型：自定义 [JsonConverter] 注解 ----------

    private sealed class TagConverter : JsonConverter<Tag>
    {
        public override Tag Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using (var doc = JsonDocument.ParseValue(ref reader))
                return new Tag { Value = doc.RootElement.GetProperty("v").GetString()!.TrimEnd('!') };
        }

        public override void Write(Utf8JsonWriter writer, Tag value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("v", value.Value + "!");
            writer.WriteEndObject();
        }
    }

    [JsonConverter(typeof(TagConverter))]
    private sealed class Tag
    {
        public string Value = "";
    }

    // ---------- 序列化：判别键 + 继承成员 ----------

    [Fact]
    public void Write_DiscriminatorAndInheritedMembers()
    {
        Animal a = new Cat { Name = "咪", Lives = 7 };
        var json = JsonHelper.ToJson(a);

        Assert.Contains("\"kind\":\"cat\"", json);      // 自定义判别键
        Assert.Contains("\"Name\":\"咪\"", json);       // 父类公共字段（继承）
        Assert.Contains("\"Lives\":7", json);           // 子类属性
        Assert.DoesNotContain("\"$type\"", json);       // 默认键未被使用（自定义键生效）
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json!, "\"Name\"")); // 继承成员只写一次
    }

    [Fact]
    public void Read_ToConcreteSubclass()
    {
        var back = JsonHelper.FromJson<Animal>("{\"kind\":\"cat\",\"Name\":\"咪\",\"Lives\":7}");
        Assert.IsType<Cat>(back);
        Assert.Equal("咪", back!.Name);
        Assert.Equal(7, ((Cat)back).Lives);
    }

    [Fact]
    public void NestedPolymorphicField_RoundTrip()
    {
        Animal dog = new Dog { Name = "d", Breed = "柴", Friend = new Cat { Name = "c", Lives = 8 } };
        var back = JsonHelper.FromJson<Animal>(JsonHelper.ToJson(dog));

        Assert.IsType<Dog>(back);
        var d = (Dog)back!;
        Assert.Equal("柴", d.Breed);
        Assert.IsType<Cat>(d.Friend); // 嵌套递归解析
        Assert.Equal(8, ((Cat)d.Friend!).Lives);
    }

    [Fact]
    public void InterfacePolymorphic_RoundTrip()
    {
        IShape shape = new Circle { Radius = 1.5 };
        var json = JsonHelper.ToJson(shape);
        Assert.Contains("\"circle\"", json);

        var back = JsonHelper.FromJson<IShape>(json);
        Assert.IsType<Circle>(back);
        Assert.Equal(1.5, ((Circle)back!).Radius);

        var rect = JsonHelper.FromJson<IShape>("{\"circle_or_rect\":\"rect\",\"Width\":3}");
        Assert.Null(rect); // 判别键为默认 "$type"，"circle_or_rect" 未注册 → 失败返回 null
        rect = JsonHelper.FromJson<IShape>("{\"$type\":\"rect\",\"Width\":3}");
        Assert.IsType<Rect>(rect);
        Assert.Equal(3, ((Rect)rect!).Width);
    }

    [Fact]
    public void SubclassDeclaredType_RoundTrip()
    {
        var cat = new Cat { Name = "x", Lives = 2 };
        var json = JsonHelper.ToJson(cat);              // 子类直接序列化同样带判别键（基类链回溯）
        Assert.Contains("\"kind\":\"cat\"", json);

        var back = JsonHelper.FromJson<Cat>(json);
        Assert.IsType<Cat>(back);
        Assert.Equal(2, back!.Lives);
    }

    [Fact]
    public void ListMixedSubtypes_RoundTrip()
    {
        var list = new List<Animal> { new Cat { Name = "a", Lives = 1 }, new Dog { Name = "b", Breed = "x" } };
        var json = JsonHelper.ListToJson(list);
        var back = JsonHelper.JsonToList<Animal>(json);

        Assert.Equal(2, back.Count);
        Assert.IsType<Cat>(back[0]);
        Assert.IsType<Dog>(back[1]);
    }

    // ---------- 失败语义（Try 不抛，Parse 抛） ----------

    [Fact]
    public void UnknownDiscriminator_Fails()
    {
        Assert.Null(JsonHelper.FromJson<Animal>("{\"kind\":\"bird\"}"));
        Assert.False(JsonHelper.TryFromJson<Animal>("{\"kind\":\"bird\"}", out _));
        Assert.Throws<JsonException>(() => JsonHelper.ParseJson<Animal>("{\"kind\":\"bird\"}"));
    }

    [Fact]
    public void MissingDiscriminator_AbstractFails_ConcreteFallsBack()
    {
        // 抽象基类无判别键 → 失败
        Assert.Null(JsonHelper.FromJson<Animal>("{\"Name\":\"x\"}"));

        // 具体子类声明类型无判别键 → 按声明类型反射填充（子类字段初始化器生效）
        var back = JsonHelper.FromJson<Cat>("{\"Name\":\"x\"}");
        Assert.IsType<Cat>(back);
        Assert.Equal("x", back!.Name);
        Assert.Equal(9, back.Lives);
    }

    [Fact]
    public void UnregisteredRuntimeType_Fails()
    {
        Animal kitten = new Kitten { Name = "k", Lives = 1 };
        Assert.False(JsonHelper.TryToJson(kitten, out _)); // 运行时类型未注册 → JsonException 被 Try 收敛
    }

    [Fact]
    public void CycleReference_NoStackOverflow()
    {
        var dog = new Dog { Name = "d" };
        dog.Friend = dog; // 循环引用
        Assert.False(JsonHelper.TryToJson(dog, out _)); // 由 STJ 深度上限抛 JsonException，不栈溢出崩溃
    }

    // ---------- 原生 [JsonConverter] 注解 ----------

    [Fact]
    public void JsonConverterAttribute_Supported()
    {
        var tag = new Tag { Value = "x" };
        var json = JsonHelper.ToJson(tag);
        Assert.Equal("{\"v\":\"x!\"}", json);

        var back = JsonHelper.FromJson<Tag>(json);
        Assert.NotNull(back);
        Assert.Equal("x", back!.Value);
    }

    private sealed class Kitten : Cat
    {
    }

    // ---------- SimpleJsonConverter：[JsonConverter] 注解双向便捷转换 ----------

    [JsonConverter(typeof(Color3Converter))]
    private struct Color3
    {
        public byte R;
        public byte G;
        public byte B;
    }

    private sealed class Color3Converter : SimpleJsonConverter<Color3>
    {
        protected override object? WriteValue(Color3 value) => $"#{value.R:X2}{value.G:X2}{value.B:X2}";

        protected override bool TryReadValue(JsonElement element, out Color3 value)
        {
            value = default;
            var text = element.GetString();
            if (text == null || text.Length != 7 || text[0] != '#')
                return false;
            try
            {
                value = new Color3
                {
                    R = Convert.ToByte(text.Substring(1, 2), 16),
                    G = Convert.ToByte(text.Substring(3, 2), 16),
                    B = Convert.ToByte(text.Substring(5, 2), 16),
                };
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }

    private sealed class Theme
    {
        public Color3 Primary;
    }

    [Fact]
    public void SimpleJsonConverter_SerializeAndDeserialize()
    {
        var theme = new Theme { Primary = new Color3 { R = 255, G = 0, B = 16 } };
        var json = JsonHelper.ToJson(theme);
        Assert.Equal("{\"Primary\":\"#FF0010\"}", json); // 序列化走 WriteValue

        var back = JsonHelper.FromJson<Theme>(json);    // 反序列化走 TryReadValue
        Assert.NotNull(back);
        Assert.Equal(255, back!.Primary.R);
        Assert.Equal(16, back.Primary.B);
    }

    [Fact]
    public void SimpleJsonConverter_InvalidValue_Fails()
    {
        Assert.Null(JsonHelper.FromJson<Theme>("{\"Primary\":\"bad\"}"));  // TryReadValue false → Try 语义收敛
        Assert.Throws<JsonException>(() => JsonHelper.ParseJson<Theme>("{\"Primary\":\"bad\"}"));
    }

    // ---------- 多态子类标注 [JsonConverter]：双向委托 ----------

    [JsonDiscriminator("kind")]
    [JsonSubType(typeof(Robot), "robot")]
    [JsonSubType(typeof(Sensor), "sensor")]
    private abstract class Device
    {
        public string Name = "";
    }

    [JsonConverter(typeof(RobotConverter))]
    private class Robot : Device
    {
        public string Model = "";
    }

    private sealed class RobotConverter : JsonConverter<Robot>
    {
        public override Robot Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using (var doc = JsonDocument.ParseValue(ref reader))
                return new Robot { Model = doc.RootElement.GetProperty("model").GetString() ?? "" };
        }

        public override void Write(Utf8JsonWriter writer, Robot value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", "robot"); // 自定义形态子类自行负责判别键
            writer.WriteString("model", value.Model);
            writer.WriteEndObject();
        }
    }

    private sealed class Sensor : Device
    {
        public int Value { get; set; }
    }

    [Fact]
    public void PolymorphicSubtypeWithJsonConverter_BothDirections()
    {
        Device d = new Robot { Name = "r1", Model = "X100" };
        var json = JsonHelper.ToJson(d); // 序列化委托给 RobotConverter
        Assert.Contains("\"kind\":\"robot\"", json);
        Assert.Contains("\"model\":\"X100\"", json);

        var back = JsonHelper.FromJson<Device>(json); // 反序列化委托给 RobotConverter
        Assert.IsType<Robot>(back);
        Assert.Equal("X100", ((Robot)back!).Model);
    }

    [Fact]
    public void PolymorphicList_MixedCustomAndReflectionSubtypes()
    {
        var list = new List<Device> { new Robot { Name = "r", Model = "M" }, new Sensor { Name = "s", Value = 42 } };
        var back = JsonHelper.JsonToList<Device>(JsonHelper.ListToJson(list));

        Assert.Equal(2, back.Count);
        Assert.IsType<Robot>(back[0]);   // [JsonConverter] 子类走委托
        Assert.Equal("M", ((Robot)back[0]).Model);
        Assert.IsType<Sensor>(back[1]);  // 普通子类走反射成员填充
        Assert.Equal(42, ((Sensor)back[1]).Value);
    }
}
}
