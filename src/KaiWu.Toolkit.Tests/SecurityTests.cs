using System;
using System.Security.Cryptography;
using Xunit;
using KaiWu.Toolkit.Security;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.Tests
{
public class SecurityTests
{
    [Fact]
    public void Md5_KnownVectorAndVerification()
    {
        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", Md5Helper.ComputeHex("abc"));
        Assert.True(Md5Helper.Verify("abc", "900150983CD24FB0D6963F7D28E17F72"));
        Assert.False(Md5Helper.Verify("abcd", "900150983cd24fb0d6963f7d28e17f72"));
        Assert.False(Md5Helper.Verify("abc", "not-hex"));
        Assert.False(Md5Helper.Verify("abc", ""));
    }

    [Fact]
    public void Base64_RoundTripAndValidation()
    {
        var encoded = Base64Helper.Encode("hello 工控");
        Assert.Equal("hello 工控", Base64Helper.DecodeToString(encoded));
        Assert.True(Base64Helper.IsValidBase64(encoded));
        Assert.False(Base64Helper.IsValidBase64("!!!"));
        Assert.False(Base64Helper.IsValidBase64(null));

        Assert.True(Base64Helper.TryDecodeToString(encoded, out var value));
        Assert.Equal("hello 工控", value);
        Assert.False(Base64Helper.TryDecodeToString("@@@", out var failed));
        Assert.Null(failed);
    }

    [Fact]
    public void Aes_RoundTripAndTamperDetection()
    {
        const string password = "p@ssw0rd";
        var cipher = AesHelper.Encrypt("工控数据", password);

        Assert.True(AesHelper.TryDecrypt(cipher, password, out var plain));
        Assert.Equal("工控数据", plain);

        // 错误口令可能偶然通过 PKCS7 填充校验，因此只断言明文不会正确还原。
        var wrongPasswordOk = AesHelper.TryDecrypt(cipher, "wrong-password", out var wrongPlain);
        Assert.True(!wrongPasswordOk || wrongPlain != "工控数据");

        Assert.False(AesHelper.TryDecrypt("not-base64", password, out _));
        Assert.False(AesHelper.TryDecrypt("", password, out _));
    }

    [Fact]
    public void Aes_RandomIvProducesDifferentCiphertext()
    {
        Assert.NotEqual(AesHelper.Encrypt("same", "pwd"), AesHelper.Encrypt("same", "pwd"));
    }

    [Fact]
    public void Aes_ByteRoundTrip()
    {
        var data = new byte[] { 0, 1, 2, 255 };
        var encrypted = AesHelper.EncryptBytes(data, "pwd");

        Assert.True(AesHelper.TryDecryptBytes(Convert.ToBase64String(encrypted), "pwd", out var decrypted));
        Assert.Equal(data, decrypted);
        Assert.False(AesHelper.TryDecryptBytes(Convert.ToBase64String(new byte[16]), "pwd", out _));
    }

    [Fact]
    public void NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => Md5Helper.ComputeHex((string)null!));
        Assert.Throws<ArgumentNullException>(() => Base64Helper.Encode((string)null!));
        Assert.Throws<ArgumentNullException>(() => AesHelper.Encrypt(null!, "pwd"));
        Assert.Throws<ArgumentException>(() => AesHelper.Encrypt("x", ""));
    }
}
}
