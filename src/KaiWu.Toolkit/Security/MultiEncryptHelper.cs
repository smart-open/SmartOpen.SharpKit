using System;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.Security
{
/// <summary>多重加密的加密层。</summary>
public enum EncryptLayer
{
    /// <summary>国密 SM4（CBC + PKCS7，口令经 PBKDF2-SHA256 + 随机盐派生密钥，随机 IV 前置）。</summary>
    Sm4,

    /// <summary>AES-256（CBC + PKCS7，口令经 PBKDF2-SHA256 + 随机盐派生密钥，随机 IV 前置）。</summary>
    Aes,

    /// <summary>
    /// HMAC-SHA256 完整性校验层：密文尾部附加**有密钥**的 MAC（口令经 PBKDF2+随机盐派生 MAC 密钥，
    /// 盐存储在 MAC 载荷内），解密前固定时间比较校验——能同时防意外损坏与主动篡改。
    /// </summary>
    HmacSha256
}

/// <summary>
/// 密码多重加密工具类：把多个加密层按序叠加到同一段数据上，任意单层被破解不致泄露明文。
/// <para>
/// 默认管线：SM4 → AES → HMAC-SHA256 完整性校验（解密逆序剥离）。
/// 亮点：同一口令在 SM4/AES 两层各自用独立随机盐经 PBKDF2 派生出不同密钥，
/// HMAC 层再用口令独立派生 MAC 密钥；加密各层使用随机 IV，相同明文每次密文都不同。
/// </para>
/// </summary>
public static class MultiEncryptHelper
{
    private const int MacSize = 32;     // HMAC-SHA256 摘要长度
    private const int MacSaltSize = 16; // MAC 密钥派生盐长度

    /// <summary>默认加密层顺序：SM4 → AES → HMAC-SHA256 完整性校验。</summary>
    public static readonly EncryptLayer[] DefaultLayers =
        { EncryptLayer.Sm4, EncryptLayer.Aes, EncryptLayer.HmacSha256 };

    /// <summary>
    /// 多重加密：按 layers 顺序逐层加密（缺省为 <see cref="DefaultLayers"/>），输出 Base64。
    /// 层可重复（如连续两层 AES 也合法），但 <see cref="EncryptLayer.HmacSha256"/> 完整性层
    /// 必须位于层序末位（否则解密先于验签，CBC 填充 oracle 防线失效）——违规抛 <see cref="ArgumentException"/>。
    /// </summary>
    public static string Encrypt(string plainText, string password, EncryptLayer[]? layers = null)
    {
        if (plainText is null) throw new ArgumentNullException(nameof(plainText));
        ValidatePassword(password);
        ValidateLayerOrder(layers);

        var data = Encoding.UTF8.GetBytes(plainText);
        foreach (var layer in Normalize(layers))
            data = ApplyLayer(data, layer, password, forEncryption: true);

        return Convert.ToBase64String(data);
    }

    /// <summary>
    /// 多重解密：按加密时的层序逆序剥离；任何一层失败（口令错误、密文被篡改、层序不符）返回 false。
    /// </summary>
    public static bool TryDecrypt(string cipherText, string password, out string? plainText, EncryptLayer[]? layers = null)
    {
        plainText = null;
        if (string.IsNullOrWhiteSpace(cipherText) || string.IsNullOrEmpty(password))
            return false;
        if (!IsLayerOrderValid(layers))
            return false; // 层序违规（HMAC 不在末位）属于无法安全解密的形态，按失败处理（Try 语义不抛）

        try
        {
            var data = Convert.FromBase64String(cipherText);
            foreach (var layer in Normalize(layers).Reverse())
                data = ApplyLayer(data, layer, password, forEncryption: false);

            plainText = Encoding.UTF8.GetString(data);
            return true;
        }
        catch (FormatException)
        {
            return false; // 密文不是合法 Base64
        }
        catch (CryptographicException)
        {
            return false; // 某一层解密/校验失败
        }
    }

    #region 内部实现

    private static EncryptLayer[] Normalize(EncryptLayer[]? layers)
        => layers is null || layers.Length == 0
            ? (EncryptLayer[])DefaultLayers.Clone() // 防止调用方改动共享的默认层序数组
            : layers;

    /// <summary>
    /// 层序与层值校验：每个值必须是已定义的加密层，且存在 HMAC 完整性层时必须位于末位（保证 verify-then-decrypt）。
    /// 未知层值（跨版本枚举/强转脏值）在 TryDecrypt 中必须按失败处理而非抛异常（Try 语义）。
    /// </summary>
    private static bool IsLayerOrderValid(EncryptLayer[]? layers)
    {
        var resolved = Normalize(layers);
        foreach (var layer in resolved)
            if (layer != EncryptLayer.Sm4 && layer != EncryptLayer.Aes && layer != EncryptLayer.HmacSha256)
                return false;
        var hmacIndex = Array.LastIndexOf(resolved, EncryptLayer.HmacSha256);
        return hmacIndex < 0 || hmacIndex == resolved.Length - 1;
    }

    private static void ValidateLayerOrder(EncryptLayer[]? layers)
    {
        if (!IsLayerOrderValid(layers))
            throw new ArgumentException(
                "层序非法：所有层必须是已定义的 EncryptLayer 成员，且 HmacSha256 完整性层必须位于末位" +
                "（否则解密先于验签，会暴露填充 oracle）。", nameof(layers));
    }

    private static void ValidatePassword(string password)
    {
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("口令不能为空。", nameof(password));
    }

    private static byte[] ApplyLayer(byte[] data, EncryptLayer layer, string password, bool forEncryption)
    {
        switch (layer)
        {
            case EncryptLayer.Aes:
                if (forEncryption)
                    return AesHelper.EncryptBytes(data, password);
                return AesHelper.TryDecryptBytes(Convert.ToBase64String(data), password, out var aesPlain)
                    ? aesPlain!
                    : throw new CryptographicException("AES 层解密失败（口令错误或密文损坏）。");

            case EncryptLayer.Sm4:
                if (forEncryption)
                    return Sm4Helper.EncryptBytes(data, password);
                return Sm4Helper.TryDecryptBytes(Convert.ToBase64String(data), password, out var sm4Plain)
                    ? sm4Plain!
                    : throw new CryptographicException("SM4 层解密失败（口令错误或密文损坏）。");

            case EncryptLayer.HmacSha256:
                return forEncryption
                    ? AppendMac(data, password)
                    : VerifyAndStripMac(data, password);

            default:
                throw new ArgumentOutOfRangeException(nameof(layer), layer, "未知的加密层。");
        }
    }

    /// <summary>
    /// MAC 密钥派生：PBKDF2-SHA256 + 独立随机盐（盐存储在 MAC 载荷内）。
    /// 若用单次快哈希派生，攻击者可绕过加密层的迭代成本、以 SHA256 速度离线爆破口令。
    /// </summary>
    private static byte[] DeriveMacKey(string password, byte[] salt)
        => CryptoCompat.Pbkdf2(password, salt, CryptoCompat.DefaultPbkdf2Iterations, HashAlgorithmName.SHA256, MacSize);

    /// <summary>MAC 层密文格式：data + salt(16) + mac(32)。盐参与 MAC 计算与密钥派生（MAC 覆盖 data+salt，防盐被替换）。</summary>
    private static byte[] AppendMac(byte[] data, string password)
    {
        var salt = CryptoCompat.RandomBytes(MacSaltSize);
        var macOver = new byte[data.Length + MacSaltSize];
        Buffer.BlockCopy(data, 0, macOver, 0, data.Length);
        Buffer.BlockCopy(salt, 0, macOver, data.Length, MacSaltSize);
        var mac = CryptoCompat.HmacSha256(DeriveMacKey(password, salt), macOver);

        var payload = new byte[macOver.Length + MacSize];
        Buffer.BlockCopy(macOver, 0, payload, 0, macOver.Length);
        Buffer.BlockCopy(mac, 0, payload, macOver.Length, MacSize);
        return payload;
    }

    private static byte[] VerifyAndStripMac(byte[] payload, string password)
    {
        if (payload.Length < MacSaltSize + MacSize)
            throw new CryptographicException("完整性校验层密文长度非法。");

        var salt = payload.AsSpan(payload.Length - MacSaltSize - MacSize, MacSaltSize).ToArray();
        var mac = payload.AsSpan(payload.Length - MacSize).ToArray();
        var head = payload.AsSpan(0, payload.Length - MacSize).ToArray(); // MAC 覆盖 data + salt

        if (!CryptoCompat.FixedTimeEquals(CryptoCompat.HmacSha256(DeriveMacKey(password, salt), head), mac))
            throw new CryptographicException("数据完整性校验失败，密文已被篡改或口令错误。");

        return payload.AsSpan(0, payload.Length - MacSaltSize - MacSize).ToArray();
    }

    #endregion
}
}
