using System;
using System.Text;
using System.Security.Cryptography;
using KaiWu.Toolkit.Helpers;

using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Paddings;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;

namespace KaiWu.Toolkit.Security
{
/// <summary>
/// SM4 国密对称加密（GB/T 32907-2016，128 位分组）。
/// <para>
/// 默认 CBC + PKCS7：口令派生用 PBKDF2-SHA256（<see cref="CryptoCompat.DefaultPbkdf2Iterations"/> 次迭代，与 <see cref="AesHelper"/> 口径一致），
/// 每次加密生成随机盐（16 字节）+ 随机 IV（16 字节）前置写入密文——相同明文/口令每次密文都不同。
/// 密文格式：salt(16) + iv(16) + ciphertext。API 与 <see cref="AesHelper"/> 对齐。
/// CBC 不带认证标签，对抗主动篡改请配合 <see cref="MultiEncryptHelper"/> 的 HmacSha256 层。
/// 另提供 ECB 裸分组模式（十六进制），用于与 PLC/加密芯片等硬件对接；
/// ECB 不带 IV、相同明文产出相同密文，仅限单分组短数据互操作场景，勿用于敏感数据存储。
/// </para>
/// </summary>
public static class Sm4Helper
{
    private const int KeyLength = 16;
    private const int SaltLength = 16;
    private const int IvLength = 16;
    private const int Iterations = CryptoCompat.DefaultPbkdf2Iterations;
    private const int HeaderLength = SaltLength + IvLength;

    #region CBC 模式（推荐）

    public static string Encrypt(string plainText, string password)
    {
        if (plainText is null) throw new ArgumentNullException(nameof(plainText));
        return Convert.ToBase64String(EncryptBytes(Encoding.UTF8.GetBytes(plainText), password));
    }

    public static byte[] EncryptBytes(byte[] plainData, string password)
    {
        if (plainData is null) throw new ArgumentNullException(nameof(plainData));
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("口令不能为空。", nameof(password));

        var salt = CryptoCompat.RandomBytes(SaltLength);
        var key = DeriveKey(password, salt);
        var iv = CryptoCompat.RandomBytes(IvLength);
        var cipher = CreateCbcCipher(key, iv, forEncryption: true);
        var encrypted = cipher.DoFinal(plainData);

        var payload = new byte[HeaderLength + encrypted.Length];
        Buffer.BlockCopy(salt, 0, payload, 0, SaltLength);
        Buffer.BlockCopy(iv, 0, payload, SaltLength, IvLength);
        Buffer.BlockCopy(encrypted, 0, payload, HeaderLength, encrypted.Length);
        return payload;
    }

    /// <summary>解密失败（口令错误、密文损坏等）返回 false，不抛异常。</summary>
    public static bool TryDecrypt(string cipherText, string password, out string? plainText)
    {
        plainText = null;
        if (!TryDecryptBytes(cipherText, password, out var data) || data is null)
            return false;

        plainText = Encoding.UTF8.GetString(data);
        return true;
    }

    public static bool TryDecryptBytes(string base64Cipher, string password, out byte[]? plainData)
    {
        plainData = null;
        if (string.IsNullOrWhiteSpace(base64Cipher) || string.IsNullOrEmpty(password))
            return false;

        try
        {
            var payload = Convert.FromBase64String(base64Cipher);
            if (payload.Length <= HeaderLength)
                return false;

            var salt = new byte[SaltLength];
            Buffer.BlockCopy(payload, 0, salt, 0, SaltLength);
            var iv = new byte[IvLength];
            Buffer.BlockCopy(payload, SaltLength, iv, 0, IvLength);

            var encrypted = new byte[payload.Length - HeaderLength];
            Buffer.BlockCopy(payload, HeaderLength, encrypted, 0, encrypted.Length);

            var cipher = CreateCbcCipher(DeriveKey(password, salt), iv, forEncryption: false);
            plainData = cipher.DoFinal(encrypted);
            return true;
        }
        catch (InvalidCipherTextException)
        {
            return false;
        }
        catch (CryptoException)
        {
            return false; // BC 其余密码学异常（DataLengthException 等非法分组长度）同样按"解密失败"处理
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static IBufferedCipher CreateCbcCipher(byte[] key, byte[] iv, bool forEncryption)
    {
        var cipher = new PaddedBufferedBlockCipher(new CbcBlockCipher(new SM4Engine()), new Pkcs7Padding());
        cipher.Init(forEncryption, new ParametersWithIV(new KeyParameter(key), iv));
        return cipher;
    }

    /// <summary>口令经 PBKDF2-SHA256（<see cref="CryptoCompat.DefaultPbkdf2Iterations"/> 次迭代 + 随机盐）派生 16 字节 SM4 密钥。</summary>
    private static byte[] DeriveKey(string password, byte[] salt)
        => CryptoCompat.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeyLength);

    #endregion

    #region ECB 裸分组（硬件对接用，密钥为 16 字节十六进制）

    /// <summary>
    /// ECB 模式加密（PKCS7 填充），输出小写十六进制。
    /// keyHex 必须为 16 字节（32 个十六进制字符）的 SM4 密钥。
    /// </summary>
    public static string EncryptHexEcb(string plainText, string keyHex)
    {
        if (plainText is null) throw new ArgumentNullException(nameof(plainText)); // 与库内其余 Encrypt 入口守卫一致
        return CryptoCompat.ToHexLower(EncryptEcb(Encoding.UTF8.GetBytes(plainText), ParseKey(keyHex)));
    }

    /// <summary>ECB 模式解密（十六进制密文），返回 UTF-8 字符串；密文非法时抛异常。</summary>
    public static string DecryptHexEcb(string cipherHex, string keyHex)
        => Encoding.UTF8.GetString(DecryptEcb(ParseCipher(cipherHex), ParseKey(keyHex)));

    /// <summary>ECB 模式解密（十六进制密文）；失败（密文/密钥非法）返回 false，不抛异常。</summary>
    public static bool TryDecryptHexEcb(string cipherHex, string keyHex, out string? plainText)
    {
        plainText = null;
        try
        {
            plainText = DecryptHexEcb(cipherHex, keyHex);
            return true;
        }
        catch (Exception ex) when (ex is InvalidCipherTextException
                                   || ex is Org.BouncyCastle.Crypto.CryptoException
                                   || ex is FormatException
                                   || ex is ArgumentException)
        {
            // CryptoException 基类兜底：DataLengthException（长度非 16 字节倍数）是其子类而非
            // InvalidCipherTextException 子类，漏掉会让 Try 语义被打破（与 CBC 路径 TryDecryptBytes 对齐）
            return false; // 含 keyHex 长度/格式非法（ParseKey 抛 ArgumentException）
        }
    }

    /// <summary>ECB 加密原始字节（PKCS7 填充）。key 必须为 16 字节。</summary>
    public static byte[] EncryptEcb(byte[] plainData, byte[] key)
    {
        if (plainData is null) throw new ArgumentNullException(nameof(plainData));
        var cipher = CreateEcbCipher(key, forEncryption: true);
        return cipher.DoFinal(plainData);
    }

    /// <summary>ECB 解密原始字节。key 必须为 16 字节。</summary>
    public static byte[] DecryptEcb(byte[] cipherData, byte[] key)
    {
        if (cipherData is null) throw new ArgumentNullException(nameof(cipherData));
        var cipher = CreateEcbCipher(key, forEncryption: false);
        return cipher.DoFinal(cipherData);
    }

    private static IBufferedCipher CreateEcbCipher(byte[] key, bool forEncryption)
    {
        if (key.Length != KeyLength)
            throw new ArgumentException($"SM4 密钥必须为 {KeyLength} 字节（32 个十六进制字符）。", nameof(key));

        var cipher = new PaddedBufferedBlockCipher(new SM4Engine(), new Pkcs7Padding());
        cipher.Init(forEncryption, new KeyParameter(key));
        return cipher;
    }

    private static byte[] ParseKey(string keyHex)
    {
        if (string.IsNullOrWhiteSpace(keyHex)) throw new ArgumentException("参数不能为空或空白。", nameof(keyHex));
        return CryptoCompat.FromHex(keyHex);
    }

    private static byte[] ParseCipher(string cipherHex)
    {
        if (string.IsNullOrWhiteSpace(cipherHex)) throw new ArgumentException("参数不能为空或空白。", nameof(cipherHex));
        return CryptoCompat.FromHex(cipherHex);
    }

    #endregion
}
}
