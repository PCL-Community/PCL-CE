using System;
using System.IO;
using System.Security.Cryptography;

namespace PCL.Core.Utils.Encryption
{
    [Obsolete("Do not use this AES mode for Encryption")]
    public sealed class AesCbcProvider : IEncryptionProvider
    {
        public static AesCbcProvider Instance { get; } = new();

        public byte[] Decrypt(ReadOnlySpan<byte> data, ReadOnlySpan<byte> key)
        {
            return LegacyAesCbc.Decrypt(data, key);
        }

        public byte[] Encrypt(ReadOnlySpan<byte> data, ReadOnlySpan<byte> key)
        {
            throw new NotSupportedException("You should no longer use AES-CBC as your encryption method");
        }

        public bool IsSupported { get => false; }
    }

    /// <summary>旧版 AES-CBC 数据的兼容解密实现，供内部处理历史数据使用。</summary>
    internal static class LegacyAesCbc
    {
        private const int SaltSize = 32;
        private const int IvSize = 16;

        internal static byte[] Decrypt(ReadOnlySpan<byte> data, ReadOnlySpan<byte> key)
        {
            using var aes = Aes.Create();
            aes.KeySize = 256;
            aes.BlockSize = 128;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            var salt = data[..SaltSize];

            var iv = data[SaltSize..(SaltSize + IvSize)];
            aes.IV = iv.ToArray();

            if (data.Length < salt.Length + iv.Length)
            {
                throw new ArgumentException("AES-CBC: Can not decrypt data, the encrypted data is broken");
            }

            aes.Key = Rfc2898DeriveBytes.Pbkdf2(
                key,
                salt,
                1000,
                HashAlgorithmName.SHA1,
                aes.KeySize / 8);

            using var ret = new MemoryStream();
            using var ms = new MemoryStream(data[(SaltSize + IvSize)..].ToArray());
            using var cs = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Read);
            cs.CopyTo(ret);
            return ret.ToArray();
        }
    }
}
