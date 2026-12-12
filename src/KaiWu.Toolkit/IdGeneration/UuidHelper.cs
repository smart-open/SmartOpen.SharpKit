using System;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.IdGeneration
{
/// <summary>
/// UUID 生成辅助（零依赖，无全局状态）。
/// <para>
/// 三种形态：<see cref="New"/> = RFC 4122 v4 纯随机（默认首选）；
/// <see cref="NewUuidV7"/> = 48 位 Unix 毫秒时间戳前缀 + 74 位随机（RFC 9562，时间有序，数据库主键索引局部性最佳）；
/// <see cref="NewSequentialGuid"/> = COMB 顺序 GUID（随机主体 + 尾 6 字节毫秒时间戳，SQL Server 聚簇索引友好）。
/// 三者均可作为主键直接使用；"时间有序"仅在毫秒级别近似单调（同毫秒内顺序随机）。</para>
/// <para>线程安全：所有方法可并发调用，任何情况下不产生重复值（v4 与 COMB 主体为全局唯一随机数）。</para>
/// </summary>
public static class UuidHelper
{
    /// <summary>生成随机 UUID（RFC 4122 v4，等价 Guid.NewGuid）。</summary>
    public static Guid New() => Guid.NewGuid();

    /// <summary>生成随机 UUID 的紧凑字符串（32 位小写无连字符，适合日志/消息头）。</summary>
    public static string NewString() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// 生成 UUIDv7（RFC 9562）：48 位 Unix 毫秒时间戳（大端）+ 12 位随机 + 版本位 7 + 2 位变体 10 + 62 位随机。
    /// 前 6 字节即创建时间，按字节序排序≈按时间排序，作为 B+ 树主键时写入分散度远低于 v4。
    /// <para>注意：net48 的 <see cref="Guid"/> 字符串展示为"混合字节序"（前 3 组小端），
    /// 因此 <c>ToString("N")</c> 中版本位不在 RFC 字符串位置；校验请比对字节布局（<see cref="NewUuidV7Bytes"/>），
    /// 存取往返（<see cref="Guid.ToByteArray"/> ↔ <c>new Guid(byte[])</c>）字节完全保真。</para>
    /// </summary>
    public static Guid NewUuidV7() => new Guid(NewUuidV7Bytes());

    /// <summary>生成 UUIDv7 的 16 字节数组（RFC 9562 大端布局：字节可按序拼接/跨语言传输）。</summary>
    public static byte[] NewUuidV7Bytes()
    {
        byte[] bytes = new byte[16];
        byte[] random = CryptoCompat.RandomBytes(10); // 生成 80 位随机，其中 74 位参与 ID（12 位 rand_a + 62 位 rand_b，其余被版本/变体位占用）

        long unixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        bytes[0] = (byte)(unixMilliseconds >> 40);
        bytes[1] = (byte)(unixMilliseconds >> 32);
        bytes[2] = (byte)(unixMilliseconds >> 24);
        bytes[3] = (byte)(unixMilliseconds >> 16);
        bytes[4] = (byte)(unixMilliseconds >> 8);
        bytes[5] = (byte)unixMilliseconds;

        bytes[6] = (byte)(0x70 | (random[0] & 0x0F)); // 高 4 位 = 版本 7
        bytes[7] = random[1];
        bytes[8] = (byte)(0x80 | (random[2] & 0x3F)); // 高 2 位 = 变体 10
        bytes[9] = random[3];
        bytes[10] = random[4];
        bytes[11] = random[5];
        bytes[12] = random[6];
        bytes[13] = random[7];
        bytes[14] = random[8];
        bytes[15] = random[9];
        return bytes;
    }

    /// <summary>
    /// 生成 COMB 顺序 GUID（SQL Server 聚簇索引友好）：随机 GUID 主体不变，仅把第 10~15 字节
    /// 替换为当前 Unix 毫秒时间戳（大端）。SQL Server 按 GUID 的最后 6 字节排序，因此新 GUID
    /// 几乎总是追加到索引末尾，避免 v4 随机写入导致的页分裂。
    /// <para>唯一性由随机主体保证；同毫秒内的时间戳字段相同不影响排序正确性。</para>
    /// </summary>
    public static Guid NewSequentialGuid()
    {
        Guid random = Guid.NewGuid();
        byte[] bytes = random.ToByteArray();

        long unixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        bytes[10] = (byte)(unixMilliseconds >> 40);
        bytes[11] = (byte)(unixMilliseconds >> 32);
        bytes[12] = (byte)(unixMilliseconds >> 24);
        bytes[13] = (byte)(unixMilliseconds >> 16);
        bytes[14] = (byte)(unixMilliseconds >> 8);
        bytes[15] = (byte)unixMilliseconds;

        return new Guid(bytes);
    }
}
}
