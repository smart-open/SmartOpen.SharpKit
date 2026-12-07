using System.Security.Cryptography;
using System.Text;

namespace SmartOpen.SharpKit.Security;

/// <summary>
/// AES-256 / CBC / PKCS7 对称加密。密钥由口令经 SHA-256 派生，
/// 每次加密生成随机 IV 并前置写入密文，因此相同明文多次加密结果不同。
/// </summary>
public static class AesHelper
{
    private const int IvLength = 16;

    public static string Encrypt(string plainText, string password)
    {
        ArgumentNullException.ThrowIfNull(plainText);
        return Convert.ToBase64String(EncryptBytes(Encoding.UTF8.GetBytes(plainText), password));
    }

    public static byte[] EncryptBytes(byte[] plainData, string password)
    {
        ArgumentNullException.ThrowIfNull(plainData);
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("口令不能为空。", nameof(password));

        using var aes = CreateAes(password);
        var iv = aes.IV;
        using var encryptor = aes.CreateEncryptor();
        var cipher = encryptor.TransformFinalBlock(plainData, 0, plainData.Length);

        var payload = new byte[iv.Length + cipher.Length];
        Buffer.BlockCopy(iv, 0, payload, 0, iv.Length);
        Buffer.BlockCopy(cipher, 0, payload, iv.Length, cipher.Length);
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
            if (payload.Length <= IvLength)
                return false;

            var iv = new byte[IvLength];
            Buffer.BlockCopy(payload, 0, iv, 0, IvLength);

            using var aes = CreateAes(password);
            aes.IV = iv;
            using var decryptor = aes.CreateDecryptor();
            plainData = decryptor.TransformFinalBlock(payload, IvLength, payload.Length - IvLength);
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

    private static Aes CreateAes(string password)
    {
        var aes = Aes.Create();
        aes.Key = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.GenerateIV();
        return aes;
    }
}
