using System.Security.Cryptography;
using System.Text;

namespace Gateway.BLL.Helper
{
    public static class PayloadCryptoHelper
    {
        private const int NonceSize = 12;
        private const int TagSize = 16;

        private static byte[] DeriveKey(string apiSecret)
        {
            return SHA256.HashData(Encoding.UTF8.GetBytes(apiSecret));
        }

        public static string Encrypt(string plainText, string apiSecret)
        {
            byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
            byte[] encryptedBytes = EncryptBytes(plainBytes, apiSecret);
            return Convert.ToBase64String(encryptedBytes);
        }

        public static string Decrypt(string base64CipherText, string apiSecret)
        {
            byte[] fullCipher = Convert.FromBase64String(base64CipherText);
            byte[] plainBytes = DecryptBytes(fullCipher, apiSecret);
            return Encoding.UTF8.GetString(plainBytes);
        }

        public static byte[] EncryptBytes(byte[] plainBytes, string apiSecret)
        {
            byte[] key = DeriveKey(apiSecret);
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
            byte[] tag = new byte[TagSize];
            byte[] cipherBytes = new byte[plainBytes.Length];

            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Encrypt(nonce, plainBytes, cipherBytes, tag);
            }

            byte[] result = new byte[NonceSize + TagSize + cipherBytes.Length];
            Buffer.BlockCopy(nonce, 0, result, 0, NonceSize);
            Buffer.BlockCopy(tag, 0, result, NonceSize, TagSize);
            Buffer.BlockCopy(cipherBytes, 0, result, NonceSize + TagSize, cipherBytes.Length);

            return result;
        }

        public static byte[] DecryptBytes(byte[] fullCipher, string apiSecret)
        {
            if (fullCipher.Length < NonceSize + TagSize)
                throw new CryptographicException("Invalid encrypted payload length.");

            byte[] key = DeriveKey(apiSecret);
            byte[] nonce = new byte[NonceSize];
            byte[] tag = new byte[TagSize];
            int cipherLength = fullCipher.Length - NonceSize - TagSize;
            byte[] cipherBytes = new byte[cipherLength];

            Buffer.BlockCopy(fullCipher, 0, nonce, 0, NonceSize);
            Buffer.BlockCopy(fullCipher, NonceSize, tag, 0, TagSize);
            Buffer.BlockCopy(fullCipher, NonceSize + TagSize, cipherBytes, 0, cipherLength);

            byte[] plainBytes = new byte[cipherLength];

            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Decrypt(nonce, cipherBytes, tag, plainBytes);
            }

            return plainBytes;
        }
    }
}