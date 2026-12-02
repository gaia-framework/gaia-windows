using System.Security.Cryptography;
using System.Text;

namespace GaiaDesktop.Services.Integrations
{
    public static class PkceUtil
    {
        public static string GenerateCodeVerifier()
        {
            var bytes = RandomNumberGenerator.GetBytes(32);
            return Base64UrlEncode(bytes);
        }

        public static string GenerateCodeChallenge(string codeVerifier)
        {
            var bytes = Encoding.ASCII.GetBytes(codeVerifier);
            return Base64UrlEncode(SHA256.HashData(bytes));
        }

        private static string Base64UrlEncode(byte[] input)
        {
            return Convert.ToBase64String(input)
                .Replace('+', '-')
                .Replace('/', '_')
                .Replace("=", "", StringComparison.Ordinal);
        }
    }
}
