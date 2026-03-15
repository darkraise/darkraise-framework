using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Games.SpaceRanger.Enums;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class DatCryptorTests
{
    // =========== 1. Key Generation ===========

    [Fact]
    public void GetNextKey_Deterministic()
    {
        var key1 = DatCryptor.GetNextKey(12345);
        var key2 = DatCryptor.GetNextKey(12345);
        Assert.Equal(key1, key2);
    }

    [Fact]
    public void GetNextKey_AlwaysPositive()
    {
        var key = 1;
        for (var i = 0; i < 1000; i++)
        {
            key = DatCryptor.GetNextKey(key);
            Assert.True(key > 0, $"Key became non-positive at iteration {i}: {key}");
        }
    }

    [Fact]
    public void GetNextKey_DifferentInputs_DifferentOutputs()
    {
        var k1 = DatCryptor.GetNextKey(100);
        var k2 = DatCryptor.GetNextKey(200);
        Assert.NotEqual(k1, k2);
    }

    [Fact]
    public void GenKey_ReturnsPositiveValue()
    {
        var key = DatCryptor.GenKey();
        Assert.True(key >= 0);
    }

    // =========== 2. Encrypt/Decrypt ===========

    [Fact]
    public void Encrypt_Decrypt_RoundTrip()
    {
        var original = "Hello Space Rangers!"u8.ToArray();
        var seed = 42;
        var encryptKey = 12345;

        var encrypted = new byte[original.Length];
        Array.Copy(original, encrypted, original.Length);
        DatCryptor.Decrypt(ref encrypted, seed, encryptKey);

        // Encrypted data should differ from original
        Assert.NotEqual(original, encrypted);

        // Decrypt again (symmetric XOR)
        DatCryptor.Decrypt(ref encrypted, seed, encryptKey);
        Assert.Equal(original, encrypted);
    }

    [Fact]
    public void Decrypt_WithFormat_UsesFormatAsKey()
    {
        var data = new byte[] { 1, 2, 3, 4, 5 };
        var copy1 = (byte[])data.Clone();
        var copy2 = (byte[])data.Clone();

        DatCryptor.Decrypt(ref copy1, 42, (int)SupportedFormats.HDMain);
        DatCryptor.Decrypt(ref copy2, 42, SupportedFormats.HDMain);

        Assert.Equal(copy1, copy2);
    }

    [Fact]
    public void Encrypt_ProducesCrcAndSeedHeader()
    {
        var data = "TestData"u8.ToArray();
        var seed = 100;
        var key = 200;

        var encrypted = DatCryptor.Encrypt(data, seed, key);

        // Encrypted should be larger: 4 (crc) + 4 (ciphered seed) + data.Length
        Assert.Equal(data.Length + 8, encrypted.Length);
    }

    [Fact]
    public void Encrypt_WithFormat_ThenTryDecrypt_RoundTrips()
    {
        var original = Zlib.PackZL01("Hello World"u8.ToArray());
        var encrypted = DatCryptor.Encrypt(original, SupportedFormats.HDMain);

        var format = DatCryptor.TryDecrypt(encrypted, out var result);

        Assert.NotNull(format);
        Assert.Equal(SupportedFormats.HDMain, format.Value);
        Assert.Equal(original, result);
    }

    [Theory]
    [InlineData(SupportedFormats.HDMain)]
    [InlineData(SupportedFormats.HDCache)]
    [InlineData(SupportedFormats.ReloadMain)]
    [InlineData(SupportedFormats.ReloadCache)]
    public void Encrypt_WithFormat_ThenTryDecrypt_AllFormats(SupportedFormats format)
    {
        var original = Zlib.PackZL01(new byte[] { 10, 20, 30, 40, 50 });
        var encrypted = DatCryptor.Encrypt(original, format);

        var detectedFormat = DatCryptor.TryDecrypt(encrypted, out var result);

        Assert.NotNull(detectedFormat);
        Assert.Equal(format, detectedFormat.Value);
        Assert.Equal(original, result);
    }

    // =========== 3. Signing ===========

    [Fact]
    public void SignData_IsSigned_ReturnsTrue()
    {
        var data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        var signed = DatCryptor.SignData(data);

        Assert.True(DatCryptor.IsSigned(signed));
    }

    [Fact]
    public void SignData_AddsEightByteHeader()
    {
        var data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        var signed = DatCryptor.SignData(data);

        Assert.Equal(data.Length + 8, signed.Length);
    }

    [Fact]
    public void UnsignData_RemovesSignature()
    {
        var data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        var signed = DatCryptor.SignData(data);
        var unsigned = DatCryptor.UnsignData(signed);

        Assert.Equal(data, unsigned);
    }

    [Fact]
    public void IsSigned_UnsignedData_ReturnsFalse()
    {
        var data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        Assert.False(DatCryptor.IsSigned(data));
    }

    [Fact]
    public void SignData_AlreadySigned_DoesNotDoubleSign()
    {
        var data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        var signed = DatCryptor.SignData(data);
        var doubleSigned = DatCryptor.SignData(signed);

        Assert.Equal(signed.Length, doubleSigned.Length);
        Assert.Equal(signed, doubleSigned);
    }

    [Fact]
    public void UnsignData_UnsignedData_ReturnsUnchanged()
    {
        var data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        var result = DatCryptor.UnsignData(data);
        Assert.Equal(data, result);
    }

    [Fact]
    public void GetSign_Deterministic()
    {
        var data = new byte[] { 1, 2, 3 };
        var sign1 = DatCryptor.GetSign(data);
        var sign2 = DatCryptor.GetSign(data);

        Assert.Equal(sign1, sign2);
    }

    [Fact]
    public void GetSign_Returns8Bytes()
    {
        var sign = DatCryptor.GetSign(new byte[] { 1, 2, 3 });
        Assert.Equal(8, sign.Length);
    }

    // =========== 4. GuessFormat ===========

    [Fact]
    public void GuessFormat_ValidEncrypted_ReturnsFormat()
    {
        var data = Zlib.PackZL01(new byte[] { 10, 20, 30 });
        var encrypted = DatCryptor.Encrypt(data, SupportedFormats.HDMain);

        var format = DatCryptor.GuessFormat(encrypted);
        Assert.Equal(SupportedFormats.HDMain, format);
    }

    [Fact]
    public void GuessFormat_InvalidData_ReturnsNull()
    {
        var random = new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 99, 99, 99, 99 };
        var format = DatCryptor.GuessFormat(random);
        Assert.Null(format);
    }

    [Fact]
    public void TryDecrypt_InvalidData_ReturnsNull()
    {
        var garbage = new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4 };
        var format = DatCryptor.TryDecrypt(garbage, out _);
        Assert.Null(format);
    }

    // =========== 5. Format Constants ===========

    [Fact]
    public void AllFormats_ContainsFiveEntries()
    {
        Assert.Equal(5, DatCryptor.AllFormats.Length);
    }

    [Fact]
    public void CacheFormats_ContainsTwoEntries()
    {
        Assert.Equal(2, DatCryptor.CacheFormats.Length);
        Assert.Contains(SupportedFormats.HDCache, DatCryptor.CacheFormats);
        Assert.Contains(SupportedFormats.ReloadCache, DatCryptor.CacheFormats);
    }

    [Fact]
    public void TryDecrypt_SignedData_StillDecrypts()
    {
        var data = Zlib.PackZL01(new byte[] { 5, 6, 7 });
        var encrypted = DatCryptor.Encrypt(data, SupportedFormats.ReloadMain);
        var signed = DatCryptor.SignData(encrypted);

        var format = DatCryptor.TryDecrypt(signed, out var result);

        Assert.NotNull(format);
        Assert.Equal(SupportedFormats.ReloadMain, format.Value);
        Assert.Equal(data, result);
    }
}
