using System;
using System.IO;
using System.Text;
using KaiWu.Toolkit.Helpers;

using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Paddings;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Asn1.GM;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Math.EC;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;

namespace KaiWu.Toolkit.Security
{
/// <summary>
/// SM2 国密非对称加密/签名（GB/T 32918，sm2p256v1 曲线）。
/// <para>
/// 密钥以十六进制字符串表示：公钥为 65 字节非压缩格式（04||X||Y），私钥为 32 字节。
/// 签名使用 SM3 摘要 + 默认用户 ID（1234567812345678），输出 DER 编签名的 Base64。
/// 加密使用标准 C1C3C2 排布，输出 Base64；每次加密引入随机数，结果不同。
/// </para>
/// </summary>
public static class Sm2Helper
{
    private const string DefaultUserId = "1234567812345678";

    private static readonly ECDomainParameters Domain = CreateDomain();

    private static ECDomainParameters CreateDomain()
    {
        var curve = GMNamedCurves.GetByName("sm2p256v1");
        return new ECDomainParameters(curve.Curve, curve.G, curve.N, curve.H);
    }

    #region 密钥

    /// <summary>生成 SM2 密钥对：公钥 65 字节非压缩十六进制（04||X||Y），私钥 32 字节十六进制。</summary>
    public static (string PublicKeyHex, string PrivateKeyHex) GenerateKeyPairHex()
    {
        var generator = GeneratorUtilities.GetKeyPairGenerator("EC");
        generator.Init(new ECKeyGenerationParameters(Domain, new SecureRandom()));
        var pair = generator.GenerateKeyPair();

        var pub = (ECPublicKeyParameters)pair.Public;
        var pri = (ECPrivateKeyParameters)pair.Private;

        return (
            CryptoCompat.ToHexLower(pub.Q.GetEncoded(compressed: false)),
            CryptoCompat.ToHexLower(pri.D.ToByteArrayUnsigned()).PadLeft(64, '0')); // 私钥恒为 64 个 hex 字符（32 字节）
    }

    #endregion

    #region 签名 / 验签

    /// <summary>SM2 签名（SM3 摘要 + 默认用户 ID），返回 DER 签名的 Base64。</summary>
    public static string Sign(string data, string privateKeyHex)
    {
        if (string.IsNullOrWhiteSpace(privateKeyHex)) throw new ArgumentException("参数不能为空或空白。", nameof(privateKeyHex));
        if (data is null) throw new ArgumentNullException(nameof(data));

        var privateKey = LoadPrivateKey(privateKeyHex);
        var signer = new SM2Signer();
        signer.Init(true, new ParametersWithID(
            new ParametersWithRandom(privateKey), Encoding.UTF8.GetBytes(DefaultUserId)));
        var dataBytes = Encoding.UTF8.GetBytes(data);
        signer.BlockUpdate(dataBytes, 0, dataBytes.Length);
        return Convert.ToBase64String(signer.GenerateSignature());
    }

    /// <summary>验证 SM2 签名；签名或密钥格式非法时返回 false，不抛异常。</summary>
    public static bool Verify(string data, string signatureBase64, string publicKeyHex)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (string.IsNullOrWhiteSpace(signatureBase64) || string.IsNullOrWhiteSpace(publicKeyHex))
            return false;

        try
        {
            var publicKey = LoadPublicKey(publicKeyHex);
            var signer = new SM2Signer();
            signer.Init(false, new ParametersWithID(publicKey, Encoding.UTF8.GetBytes(DefaultUserId)));
            var dataBytes = Encoding.UTF8.GetBytes(data);
            signer.BlockUpdate(dataBytes, 0, dataBytes.Length);
            return signer.VerifySignature(Convert.FromBase64String(signatureBase64));
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Org.BouncyCastle.Crypto.CryptoException)
        {
            return false; // BC 对畸形 DER 签名等输入可能直接抛异常而非返回 false，兜底保持"验签不抛"契约
        }
    }

    #endregion

    #region 加密 / 解密

    /// <summary>SM2 加密（C1C3C2），返回 Base64。明文 UTF-8 编码。</summary>
    public static string Encrypt(string plainText, string publicKeyHex)
    {
        if (plainText is null) throw new ArgumentNullException(nameof(plainText));
        return Convert.ToBase64String(EncryptBytes(Encoding.UTF8.GetBytes(plainText), publicKeyHex));
    }

    /// <summary>SM2 加密原始字节（C1C3C2），返回 Base64。</summary>
    public static byte[] EncryptBytes(byte[] plainData, string publicKeyHex)
    {
        if (plainData is null) throw new ArgumentNullException(nameof(plainData));
        if (string.IsNullOrWhiteSpace(publicKeyHex)) throw new ArgumentException("参数不能为空或空白。", nameof(publicKeyHex));

        var engine = new SM2Engine(SM2Engine.Mode.C1C3C2);
        engine.Init(true, new ParametersWithRandom(LoadPublicKey(publicKeyHex)));
        return engine.ProcessBlock(plainData, 0, plainData.Length);
    }

    /// <summary>SM2 解密（C1C3C2），返回 UTF-8 字符串；密文非法时抛 <see cref="InvalidDataException"/>。</summary>
    public static string Decrypt(string cipherBase64, string privateKeyHex)
        => Encoding.UTF8.GetString(DecryptBytes(cipherBase64, privateKeyHex));

    /// <summary>SM2 解密（C1C3C2）；失败（密文/私钥非法）返回 false，不抛异常。</summary>
    public static bool TryDecrypt(string cipherBase64, string privateKeyHex, out string? plainText)
    {
        plainText = null;
        try
        {
            plainText = Decrypt(cipherBase64, privateKeyHex);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException
                                   || ex is FormatException
                                   || ex is ArgumentException)
        {
            return false; // 含 privateKeyHex 格式/长度非法（LoadPrivateKey 抛 ArgumentException）
        }
    }

    /// <summary>SM2 解密原始字节（C1C3C2）；失败（密文/私钥非法）返回 false，不抛异常（与 Aes/Sm4 的 TryDecryptBytes 语义对齐）。</summary>
    public static bool TryDecryptBytes(string cipherBase64, string privateKeyHex, out byte[]? plainData)
    {
        plainData = null;
        try
        {
            plainData = DecryptBytes(cipherBase64, privateKeyHex);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException
                                   || ex is FormatException
                                   || ex is ArgumentException)
        {
            return false; // 含 privateKeyHex 格式/长度非法（LoadPrivateKey 抛 ArgumentException）
        }
    }

    public static byte[] DecryptBytes(string cipherBase64, string privateKeyHex)
    {
        if (string.IsNullOrWhiteSpace(cipherBase64)) throw new ArgumentException("参数不能为空或空白。", nameof(cipherBase64));
        if (string.IsNullOrWhiteSpace(privateKeyHex)) throw new ArgumentException("参数不能为空或空白。", nameof(privateKeyHex));

        var cipherBytes = Convert.FromBase64String(cipherBase64);
        var engine = new SM2Engine(SM2Engine.Mode.C1C3C2);
        engine.Init(false, LoadPrivateKey(privateKeyHex));
        try
        {
            return engine.ProcessBlock(cipherBytes, 0, cipherBytes.Length);
        }
        catch (Exception ex) when (ex is Org.BouncyCastle.Crypto.CryptoException
                                   || ex is IndexOutOfRangeException
                                   || ex is ArgumentOutOfRangeException
                                   || ex is ArgumentException)
        {
            // CryptoException 基类兜底：DataLengthException（长度非块长倍数）是其子类而非
            // InvalidCipherTextException 子类（与 Sm4 ECB 路径同类缺口）；BC 2.x 对长度不足的密文
            // 也可能抛 ArgumentException（"源数组长度不足"）。统一转 InvalidDataException。
            throw new InvalidDataException("SM2 密文无效或私钥不匹配。", ex);
        }
    }

    #endregion

    #region 内部实现

    private static ECPrivateKeyParameters LoadPrivateKey(string privateKeyHex)
    {
        byte[] bytes;
        try
        {
            bytes = CryptoCompat.FromHex(privateKeyHex);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("私钥必须为十六进制字符串。", nameof(privateKeyHex), ex);
        }

        if (bytes.Length == 0 || bytes.Length > 32)
            throw new ArgumentException("私钥长度非法（应为 32 字节十六进制）。", nameof(privateKeyHex));

        var d = new BigInteger(1, bytes);
        // 数学有效性：0 < d < N（退化私钥（0、≥N）会产生无效签名/解密失败，尽早拒绝）
        if (d.SignValue == 0 || d.CompareTo(Domain.N) >= 0)
            throw new ArgumentException("私钥数值非法（必须满足 0 < d < 曲线阶 N）。", nameof(privateKeyHex));

        return new ECPrivateKeyParameters(d, Domain);
    }

    private static ECPublicKeyParameters LoadPublicKey(string publicKeyHex)
    {
        byte[] bytes;
        try
        {
            bytes = CryptoCompat.FromHex(publicKeyHex);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("公钥必须为十六进制字符串。", nameof(publicKeyHex), ex);
        }

        if (bytes.Length != 65 || bytes[0] != 0x04)
            throw new ArgumentException("公钥必须为 65 字节非压缩格式（04||X||Y）。", nameof(publicKeyHex));

        ECPoint point = Domain.Curve.DecodePoint(bytes);
        return new ECPublicKeyParameters(point, Domain);
    }

    #endregion
}
}
