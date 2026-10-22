using System.Text.RegularExpressions;
using NexusRemote.Core.Security;
using Xunit;

namespace NexusRemote.Tests;

public class CryptoServiceTests
{
    [Fact]
    public void HashToken_ShouldBeDeterministic()
    {
        string token = "SecretPassword123";
        string hash1 = CryptoService.HashToken(token);
        string hash2 = CryptoService.HashToken(token);

        Assert.Equal(hash1, hash2);
        Assert.Equal(64, hash1.Length); // SHA-256 hex string length
    }

    [Fact]
    public void VerifyToken_ShouldSucceedForMatchingToken()
    {
        string token = "MySecureToken";
        string hash = CryptoService.HashToken(token);

        Assert.True(CryptoService.VerifyToken(token, hash));
        Assert.False(CryptoService.VerifyToken("WrongToken", hash));
    }

    [Fact]
    public void GenerateDeviceId_ShouldMatchExpectedFormat()
    {
        string deviceId = CryptoService.GenerateDeviceId();

        // Should match XXX-XXX-XXX where X is digit
        Assert.Matches(@"^\d{3}-\d{3}-\d{3}$", deviceId);
    }

    [Fact]
    public void GenerateRandomPassword_ShouldMatchRequestedLength()
    {
        string pwd = CryptoService.GenerateRandomPassword(8);
        Assert.Equal(8, pwd.Length);
    }

    [Fact]
    public void AesGcm_EncryptAndDecrypt_ShouldPreserveOriginalData()
    {
        byte[] key = new byte[32]; // 256-bit key
        System.Security.Cryptography.RandomNumberGenerator.Fill(key);

        byte[] original = System.Text.Encoding.UTF8.GetBytes("Hello NexusRemote encrypted P2P tunnel!");
        byte[] encrypted = CryptoService.EncryptAesGcm(key, original);
        byte[] decrypted = CryptoService.DecryptAesGcm(key, encrypted);

        Assert.Equal(original, decrypted);
    }
}
