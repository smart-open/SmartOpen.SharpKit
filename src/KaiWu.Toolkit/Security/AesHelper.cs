using System;
using System.Text;
using System.Security.Cryptography;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.Security
{
/// <summary>
/// AES-256 / CBC / PKCS7 对称加密。
/// <para>
/// 口令派生：<see cref="Rfc2898DeriveBytes"/>（PBKDF2-SHA256，<see cref="CryptoCompat.DefaultPbkdf2Iterations"/> 次迭代），
/// 每次加密生成随机盐（16 字节）+ 随机 IV（16 字节）前置写入密文——
/// 相同明文/口令每次密文都不同，弱口令不可被彩虹表/离线字典秒破。
/// 密文格式：salt(16) + iv(16) + ciphertext。
/// </para>
/// <para>
/// 安全边界：CBC 模式**不带认证标签**，密文可被篡改后"成功解密"为垃圾数据；
/// 对抗主动篡改请配合 <see cref="MultiEncryptHelper"/> 的 HmacSha256 完整性层使用。
/// </para>
/// </summary>
public static class AesHelper
{
    private const int SaltLength = 16;
    private const int IvLength = 16;
    private const int KeyLength = 32;
    private const int Iterations = CryptoCompat.DefaultPbkdf2Iterations;
    private const int HeaderLength = SaltLength + IvLength;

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
        var iv = CryptoCompat.RandomBytes(IvLength);
        using var aes = CreateAes(DeriveKey(password, salt));
        aes.IV = iv;
        using var encryptor = aes.CreateEncryptor();
        var cipher = encryptor.TransformFinalBlock(plainData, 0, plainData.Length);

        var payload = new byte[HeaderLength + cipher.Length];
        Buffer.BlockCopy(salt, 0, payload, 0, SaltLength);
        Buffer.BlockCopy(iv, 0, payload, SaltLength, IvLength);
        Buffer.BlockCopy(cipher, 0, payload, HeaderLength, cipher.Length);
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

            using var aes = CreateAes(DeriveKey(password, salt));
            aes.IV = iv;
            using var decryptor = aes.CreateDecryptor();
            plainData = decryptor.TransformFinalBlock(payload, HeaderLength, payload.Length - HeaderLength);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static Aes CreateAes(byte[] key)
    {
        var aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        return aes;
    }

    private static byte[] DeriveKey(string password, byte[] salt)
        => CryptoCompat.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeyLength);
}
}
