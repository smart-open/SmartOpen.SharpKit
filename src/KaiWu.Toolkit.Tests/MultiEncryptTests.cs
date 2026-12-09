using System;
using Xunit;
using System.Security.Cryptography;
using KaiWu.Toolkit.Security;

namespace KaiWu.Toolkit.Tests
{
public class MultiEncryptTests
{
    private const string Password = "p@ssw0rd-工控";

    [Fact]
    public void DefaultLayers_RoundTrip()
    {
        var cipher = MultiEncryptHelper.Encrypt("机密参数：温度上限 85℃", Password);
        Assert.NotEqual("机密参数：温度上限 85℃", cipher);

        Assert.True(MultiEncryptHelper.TryDecrypt(cipher, Password, out var plain));
        Assert.Equal("机密参数：温度上限 85℃", plain);
    }

    [Fact]
    public void WrongPassword_Fails()
    {
        var cipher = MultiEncryptHelper.Encrypt("secret", Password);
        Assert.False(MultiEncryptHelper.TryDecrypt(cipher, "wrong", out var plain));
        Assert.Null(plain);
    }

    [Fact]
    public void TamperedCipher_IntegrityLayer_Detects()
    {
        var cipher = MultiEncryptHelper.Encrypt("integrity-check", Password);
        var bytes = Convert.FromBase64String(cipher);
        bytes[bytes.Length - 1] ^= 0xFF; // 翻转最后一个字节（完整性层摘要处）；net48 无 ^1 后缀索引
        var tampered = Convert.ToBase64String(bytes);

        Assert.False(MultiEncryptHelper.TryDecrypt(tampered, Password, out _));
    }

    [Fact]
    public void RandomIv_SameInput_DifferentCipher()
    {
        Assert.NotEqual(
            MultiEncryptHelper.Encrypt("same", Password),
            MultiEncryptHelper.Encrypt("same", Password));
    }

    [Fact]
    public void CustomSingleLayer_Aes_RoundTrip()
    {
        var cipher = MultiEncryptHelper.Encrypt("single", Password, new[] { EncryptLayer.Aes });
        Assert.True(MultiEncryptHelper.TryDecrypt(cipher, Password, out var plain, new[] { EncryptLayer.Aes }));
        Assert.Equal("single", plain);
    }

    [Fact]
    public void CustomMultiLayer_Sm4ThenAes_RoundTrip()
    {
        var layers = new[] { EncryptLayer.Sm4, EncryptLayer.Aes };
        var cipher = MultiEncryptHelper.Encrypt("layered", Password, layers);
        Assert.True(MultiEncryptHelper.TryDecrypt(cipher, Password, out var plain, layers));
        Assert.Equal("layered", plain);
    }

    [Fact]
    public void DuplicateLayers_Legal()
    {
        var layers = new[] { EncryptLayer.Aes, EncryptLayer.Aes }; // 连续两层 AES
        var cipher = MultiEncryptHelper.Encrypt("double", Password, layers);
        Assert.True(MultiEncryptHelper.TryDecrypt(cipher, Password, out var plain, layers));
        Assert.Equal("double", plain);
    }

    [Fact]
    public void WrongLayerOrder_Fails()
    {
        var cipher = MultiEncryptHelper.Encrypt("ordered", Password, new[] { EncryptLayer.Sm4, EncryptLayer.Aes });
        // 解密层序必须与加密一致（逆序剥离）；错序导致第一层就解不开
        Assert.False(MultiEncryptHelper.TryDecrypt(cipher, Password, out _, new[] { EncryptLayer.Aes, EncryptLayer.Sm4 }));
    }

    [Fact]
    public void InvalidBase64_Fails()
        => Assert.False(MultiEncryptHelper.TryDecrypt("not-base64!", Password, out _));

    [Fact]
    public void NullOrEmptyArguments_ThrowOrReturnFalse()
    {
        Assert.Throws<ArgumentNullException>(() => MultiEncryptHelper.Encrypt(null!, Password));
        Assert.Throws<ArgumentException>(() => MultiEncryptHelper.Encrypt("x", ""));
        // Try 系列静默：null/空密文返回 false，与 AesHelper/Sm4Helper 惯例一致
        Assert.False(MultiEncryptHelper.TryDecrypt(null!, Password, out _));
        Assert.False(MultiEncryptHelper.TryDecrypt("", "", out _));
    }

    [Fact]
    public void IntegrityLayerOnly_RoundTripAndTamperDetection()
    {
        var layers = new[] { EncryptLayer.HmacSha256 };
        var cipher = MultiEncryptHelper.Encrypt("hash-only", Password, layers);
        Assert.True(MultiEncryptHelper.TryDecrypt(cipher, Password, out var plain, layers));
        Assert.Equal("hash-only", plain);

        var bytes = Convert.FromBase64String(cipher);
        bytes[0] ^= 0x01;
        Assert.False(MultiEncryptHelper.TryDecrypt(Convert.ToBase64String(bytes), Password, out _, layers));
    }

    [Fact]
    public void DefaultLayers_IsThreeLayerPipeline()
        => Assert.Equal(
            new[] { EncryptLayer.Sm4, EncryptLayer.Aes, EncryptLayer.HmacSha256 },
            MultiEncryptHelper.DefaultLayers);
}
}
