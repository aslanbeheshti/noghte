using System.Security.Cryptography;
using System.Text;

namespace NSShemroonPricingApp.Infrastructure.Auth
{
    /// <summary>
    /// رمزنگاری و بازیابی پسورد ERP هر شعبه (چون باید بعداً به ERP فرستاده شود، هش یک‌طرفه کافی نیست).
    /// از AES با یک کلید ثابت روی همین سرور استفاده می‌کند.
    /// ⚠️ کلید باید در appsettings.json یا یک secret manager نگه‌داری شود، نه هاردکد در کد.
    /// این نسخه‌ی اولیه فعلاً کلید را از تنظیمات می‌خواند؛ در تولید باید حتماً کلید قوی و مخفی باشد.
    /// </summary>
    public class ErpCredentialProtector
    {
        private readonly byte[] _key;

        public ErpCredentialProtector(string base64Key)
        {
            _key = Convert.FromBase64String(base64Key);
        }

        public string Encrypt(string plainText)
        {
            using var aes = Aes.Create();
            aes.Key = _key;
            aes.GenerateIV();

            using var encryptor = aes.CreateEncryptor();
            var plainBytes = Encoding.UTF8.GetBytes(plainText);
            var cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);

            // IV را به ابتدای داده‌ی رمزشده می‌چسبانیم تا موقع Decrypt در دسترس باشد
            var result = new byte[aes.IV.Length + cipherBytes.Length];
            Buffer.BlockCopy(aes.IV, 0, result, 0, aes.IV.Length);
            Buffer.BlockCopy(cipherBytes, 0, result, aes.IV.Length, cipherBytes.Length);

            return Convert.ToBase64String(result);
        }

        public string Decrypt(string cipherTextBase64)
        {
            var fullBytes = Convert.FromBase64String(cipherTextBase64);

            using var aes = Aes.Create();
            aes.Key = _key;

            var ivLength = aes.IV.Length; // 16 بایت برای AES
            var iv = new byte[ivLength];
            var cipherBytes = new byte[fullBytes.Length - ivLength];

            Buffer.BlockCopy(fullBytes, 0, iv, 0, ivLength);
            Buffer.BlockCopy(fullBytes, ivLength, cipherBytes, 0, cipherBytes.Length);

            aes.IV = iv;

            using var decryptor = aes.CreateDecryptor();
            var plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);

            return Encoding.UTF8.GetString(plainBytes);
        }

        /// <summary>
        /// یک کلید تصادفی و امن می‌سازد (فقط یک‌بار موقع راه‌اندازی اولیه استفاده می‌شود
        /// تا در appsettings.json گذاشته شود).
        /// </summary>
        public static string GenerateNewKey()
        {
            using var aes = Aes.Create();
            aes.KeySize = 256;
            aes.GenerateKey();
            return Convert.ToBase64String(aes.Key);
        }
    }
}