using System;
using System.Security.Cryptography;
using System.Text;

namespace NexusRemote.Core.Security;

public static class CryptoService
{
    public static string HashToken(string token)
    {
        using var sha256 = SHA256.Create();
        byte[] hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(token.Trim()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool VerifyToken(string inputToken, string expectedHash)
    {
        string inputHash = HashToken(inputToken);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(inputHash),
            Encoding.UTF8.GetBytes(expectedHash.ToLowerInvariant())
        );
    }

    public static string GenerateDeviceId()
    {
        // Generate a 9-digit format like 938-412-880
        byte[] bytes = RandomNumberGenerator.GetBytes(4);
        uint value = BitConverter.ToUInt32(bytes, 0) % 900000000 + 100000000;
        string s = value.ToString();
        return $"{s[..3]}-{s.Substring(3, 3)}-{s.Substring(6, 3)}";
    }

    public static string GenerateRandomPassword(int length = 8)
    {
        const string chars = "abcdefghjkmnpqrstuvwxyz23456789"; // Removed ambiguous chars like 0, O, 1, l
        var sb = new StringBuilder(length);
        byte[] randomBytes = RandomNumberGenerator.GetBytes(length);
        for (int i = 0; i < length; i++)
        {
            sb.Append(chars[randomBytes[i] % chars.Length]);
        }
        return sb.ToString();
    }

    public static byte[] EncryptAesGcm(byte[] key, byte[] plaintext)
    {
        using var aes = new AesGcm(key, AesGcm.TagByteSizes.MaxSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[AesGcm.TagByteSizes.MaxSize];

        aes.Encrypt(nonce, plaintext, ciphertext, tag);

        // Result: [Nonce (12)] + [Tag (16)] + [Ciphertext (N)]
        byte[] result = new byte[nonce.Length + tag.Length + ciphertext.Length];
        Buffer.BlockCopy(nonce, 0, result, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, result, nonce.Length, tag.Length);
        Buffer.BlockCopy(ciphertext, 0, result, nonce.Length + tag.Length, ciphertext.Length);
        return result;
    }

    public static byte[] DecryptAesGcm(byte[] key, byte[] encryptedData)
    {
        int nonceSize = AesGcm.NonceByteSizes.MaxSize;
        int tagSize = AesGcm.TagByteSizes.MaxSize;

        if (encryptedData.Length < nonceSize + tagSize)
            throw new ArgumentException("Encrypted payload too short");

        byte[] nonce = new byte[nonceSize];
        byte[] tag = new byte[tagSize];
        int cipherSize = encryptedData.Length - nonceSize - tagSize;
        byte[] ciphertext = new byte[cipherSize];
        byte[] decrypted = new byte[cipherSize];

        Buffer.BlockCopy(encryptedData, 0, nonce, 0, nonceSize);
        Buffer.BlockCopy(encryptedData, nonceSize, tag, 0, tagSize);
        Buffer.BlockCopy(encryptedData, nonceSize + tagSize, ciphertext, 0, cipherSize);

        using var aes = new AesGcm(key, tagSize);
        aes.Decrypt(nonce, ciphertext, tag, decrypted);
        return decrypted;
    }
}
