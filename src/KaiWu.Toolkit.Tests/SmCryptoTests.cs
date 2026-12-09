using System;
using System.IO;
using System.Security.Cryptography;
using Xunit;
using KaiWu.Toolkit.Helpers;
using KaiWu.Toolkit.Security;

namespace KaiWu.Toolkit.Tests
{
public class SmCryptoTests
{
    #region Sm3 摘要

    [Fact]
    public void Sm3_KnownVector()
    {
        // GB/T 32905-2016 标准测试向量
        Assert.Equal("66c7f0f462eeedd9d1f2d46bdc10e4e24167c4875cf2f7a2297da02b8f4ba8e0",
            Sm3Helper.ComputeHex("abc"));
    }

    [Fact]
    public void Sm3_Verify()
    {
        const string expected = "66C7F0F462EEEDD9D1F2D46BDC10E4E24167C4875CF2F7A2297DA02B8F4BA8E0";
        Assert.True(Sm3Helper.Verify("abc", expected));
        Assert.False(Sm3Helper.Verify("abcd", expected));
        Assert.False(Sm3Helper.Verify("abc", ""));
    }

    #endregion

    #region Sm4 对称加密

    [Fact]
    public void Sm4_CbcRoundTrip()
    {
        const string password = "kaiwu-sm4-pwd";
        var cipher = Sm4Helper.Encrypt("工控配方数据", password);

        Assert.True(Sm4Helper.TryDecrypt(cipher, password, out var plain));
        Assert.Equal("工控配方数据", plain);

        // 错误口令：要么解密失败，要么明文不正确
        var wrongOk = Sm4Helper.TryDecrypt(cipher, "wrong", out var wrongPlain);
        Assert.True(!wrongOk || wrongPlain != "工控配方数据");

        Assert.False(Sm4Helper.TryDecrypt("not-base64", password, out _));
        Assert.False(Sm4Helper.TryDecrypt("", password, out _));
    }

    [Fact]
    public void Sm4_CbcRandomIvProducesDifferentCiphertext()
    {
        Assert.NotEqual(Sm4Helper.Encrypt("same", "pwd"), Sm4Helper.Encrypt("same", "pwd"));
    }

    [Fact]
    public void Sm4_CbcByteRoundTrip()
    {
        var data = new byte[] { 0, 1, 2, 255 };
        var encrypted = Sm4Helper.EncryptBytes(data, "pwd");

        Assert.True(Sm4Helper.TryDecryptBytes(Convert.ToBase64String(encrypted), "pwd", out var decrypted));
        Assert.Equal(data, decrypted);
        Assert.False(Sm4Helper.TryDecryptBytes(Convert.ToBase64String(new byte[16]), "pwd", out _));
    }

    [Fact]
    public void Sm4_EcbKnownVector()
    {
        // GB/T 32907-2016 标准测试向量：明文=密钥=0123456789abcdeffedcba9876543210
        // 标准向量是不带填充的裸单分组；EncryptEcb 带 PKCS7，会额外追加一个填充分组
        var key = CryptoCompat.FromHex("0123456789abcdeffedcba9876543210");
        var plain = CryptoCompat.FromHex("0123456789abcdeffedcba9876543210");

        var cipher = Sm4Helper.EncryptEcb(plain, key);
        Assert.Equal(32, cipher.Length); // 16 字节密文 + 16 字节填充分组
        Assert.StartsWith("681edf34d206965e86b3e94f536e4246",
            CryptoCompat.ToHexLower(cipher));

        Assert.Equal(plain, Sm4Helper.DecryptEcb(cipher, key));
    }

    [Fact]
    public void Sm4_EcbHexRoundTripAndValidation()
    {
        const string key = "0123456789abcdeffedcba9876543210";
        var cipher = Sm4Helper.EncryptHexEcb("HELLO-SM4", key);
        Assert.NotEqual(cipher, Sm4Helper.EncryptHexEcb("HELLO-SM4", "fedcba98765432100123456789abcdef"));

        Assert.True(Sm4Helper.TryDecryptHexEcb(cipher, key, out var plain));
        Assert.Equal("HELLO-SM4", plain);

        Assert.False(Sm4Helper.TryDecryptHexEcb("zz", key, out var failed));
        Assert.Null(failed);
        Assert.False(Sm4Helper.TryDecryptHexEcb(cipher, "short", out _));

        Assert.Throws<ArgumentException>(() => Sm4Helper.EncryptHexEcb("x", "0011")); // 密钥长度非法
    }

    #endregion

    #region Sm2 非对称加密/签名

    [Fact]
    public void Sm2_SignAndVerify()
    {
        var (publicKey, privateKey) = Sm2Helper.GenerateKeyPairHex();

        Assert.StartsWith("04", publicKey, StringComparison.Ordinal);
        Assert.Equal(130, publicKey.Length);          // 65 字节 = 130 hex
        Assert.Equal(64, privateKey.Length);          // 32 字节 = 64 hex

        var signature = Sm2Helper.Sign("上位机验收数据", privateKey);
        Assert.True(Sm2Helper.Verify("上位机验收数据", signature, publicKey));
        Assert.False(Sm2Helper.Verify("上位机验收数据被篡改", signature, publicKey));
        Assert.False(Sm2Helper.Verify("上位机验收数据", "not-base64", publicKey));
        Assert.False(Sm2Helper.Verify("上位机验收数据", signature, "04112233"));
    }

    [Fact]
    public void Sm2_EncryptDecryptRoundTrip()
    {
        var (publicKey, privateKey) = Sm2Helper.GenerateKeyPairHex();

        var cipher = Sm2Helper.Encrypt("国密加密的工控指令", publicKey);
        Assert.Equal("国密加密的工控指令", Sm2Helper.Decrypt(cipher, privateKey));

        // 每次加密引入随机数，密文不同
        Assert.NotEqual(cipher, Sm2Helper.Encrypt("国密加密的工控指令", publicKey));

        Assert.True(Sm2Helper.TryDecrypt(cipher, privateKey, out var plain));
        Assert.Equal("国密加密的工控指令", plain);

        // 错误私钥解密失败
        var (_, otherPrivateKey) = Sm2Helper.GenerateKeyPairHex();
        Assert.False(Sm2Helper.TryDecrypt(cipher, otherPrivateKey, out _));
        Assert.False(Sm2Helper.TryDecrypt("not-base64", privateKey, out _));
    }

    [Fact]
    public void Sm2_InvalidKeyThrows()
    {
        Assert.Throws<ArgumentException>(() => Sm2Helper.Sign("data", "zz"));   // 非十六进制
        Assert.Throws<ArgumentException>(() => Sm2Helper.Encrypt("x", "0011")); // 公钥长度非法
        Assert.Throws<InvalidDataException>(() => Sm2Helper.DecryptBytes(
            Convert.ToBase64String(new byte[] { 0x04 }), "00112233")); // 密文长度非法
    }

    [Fact]
    public void Sm2_TryDecrypt_MalformedCipherNeverThrows()
    {
        // Try 契约：畸形密文（含 BC 抛 DataLengthException/CryptoException 的路径）必须返回 false 不抛
        var (_, privateKey) = Sm2Helper.GenerateKeyPairHex();
        Assert.False(Sm2Helper.TryDecrypt(Convert.ToBase64String(new byte[] { 0x04, 0x01, 0x02 }), privateKey, out _));
        Assert.False(Sm2Helper.TryDecrypt(Convert.ToBase64String(new byte[37]), privateKey, out _)); // 非块长倍数
        Assert.False(Sm2Helper.TryDecryptBytes(Convert.ToBase64String(new byte[63]), privateKey, out _));
    }

    #endregion

    #region SHA 家族

    [Fact]
    public void Sha_KnownVectors()
    {
        Assert.Equal("a9993e364706816aba3e25717850c26c9cd0d89d",
            ShaHelper.ComputeHex("abc", ShaVersion.Sha1));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            ShaHelper.ComputeHex("abc", ShaVersion.Sha256));
        Assert.Equal("ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f",
            ShaHelper.ComputeHex("abc", ShaVersion.Sha512));
        Assert.Equal(64, ShaHelper.ComputeHex("abc").Length); // 默认 SHA-256
    }

    [Fact]
    public void Sha_Verify()
    {
        Assert.True(ShaHelper.Verify("abc", "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD"));
        Assert.False(ShaHelper.Verify("abd", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
        Assert.False(ShaHelper.Verify("abc", ""));
    }

    [Fact]
    public void Sha_HmacSha256_KnownVector()
    {
        // RFC 公认向量：key="key", message="The quick brown fox jumps over the lazy dog"
        Assert.Equal("f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8",
            ShaHelper.HmacSha256Hex("The quick brown fox jumps over the lazy dog", "key"));
    }

    #endregion

    [Fact]
    public void SmCrypto_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => Sm3Helper.ComputeHex((string)null!));
        Assert.Throws<ArgumentNullException>(() => Sm4Helper.Encrypt(null!, "pwd"));
        Assert.Throws<ArgumentException>(() => Sm4Helper.Encrypt("x", ""));
        Assert.Throws<ArgumentNullException>(() => Sm2Helper.Sign(null!, "00112233"));
        Assert.Throws<ArgumentNullException>(() => ShaHelper.ComputeHex((string)null!));
        Assert.Throws<ArgumentNullException>(() => ShaHelper.HmacSha256Hex(null!, "key"));
    }
}
}
