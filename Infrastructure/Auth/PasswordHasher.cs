using System.Security.Cryptography;

namespace NSShemroonPricingApp.Infrastructure.Auth
{
    /// <summary>
    /// هش کردن و تایید پسورد با استفاده از PBKDF2 (استاندارد و امن).
    /// هرگز پسورد خام ذخیره نمی‌شود.
    /// </summary>
    public static class PasswordHasher
    {
        private const int SaltSize = 16;
        private const int HashSize = 32;
        private const int Iterations = 100_000;

        /// <summary>
        /// پسورد خام را هش می‌کند. نتیجه شامل salt + hash است (قابل ذخیره در یک ستون).
        /// </summary>
        public static string Hash(string password)
        {
            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);

            var combined = new byte[SaltSize + HashSize];
            Buffer.BlockCopy(salt, 0, combined, 0, SaltSize);
            Buffer.BlockCopy(hash, 0, combined, SaltSize, HashSize);

            return Convert.ToBase64String(combined);
        }

        /// <summary>
        /// بررسی می‌کند که آیا پسورد وارد‌شده با هش ذخیره‌شده مطابقت دارد یا نه.
        /// </summary>
        public static bool Verify(string password, string storedHash)
        {
            var combined = Convert.FromBase64String(storedHash);

            var salt = new byte[SaltSize];
            Buffer.BlockCopy(combined, 0, salt, 0, SaltSize);

            var expectedHash = new byte[HashSize];
            Buffer.BlockCopy(combined, SaltSize, expectedHash, 0, HashSize);

            var actualHash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);

            return CryptographicOperations.FixedTimeEquals(expectedHash, actualHash);
        }
    }
}