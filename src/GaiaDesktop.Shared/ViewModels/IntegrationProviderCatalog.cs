using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.ViewModels
{
    public sealed record IntegrationProviderMetadata(string DisplayName, string BrandHex, string Initials);

    public static class IntegrationProviderCatalog
    {
        public static IntegrationProviderMetadata Get(string providerKey)
        {
            var key = (providerKey ?? string.Empty).Trim().ToLowerInvariant();

            return key switch
            {
                "google" => new IntegrationProviderMetadata("Google · Gmail, Drive and Calendar", "#4285f4", "G"),
                "microsoft" => new IntegrationProviderMetadata("Microsoft · Outlook, OneDrive and Calendar", "#0078d4", "MS"),
                "github" => new IntegrationProviderMetadata("GitHub", "#8250df", "GH"),
                "x" => new IntegrationProviderMetadata("X", "#1d9bf0", "X"),
                "spotify" => new IntegrationProviderMetadata("Spotify", "#1db954", "SP"),
                _ => new IntegrationProviderMetadata(
                        string.IsNullOrWhiteSpace(providerKey) ? "Unknown" : providerKey,
                        "#64748b",
                        MakeInitials(providerKey ?? string.Empty)
                    )
            };
        }

        private static string MakeInitials(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "IN";

            value = value.Trim();

            // Prefer first 2 chars of alphanumerics
            var cleaned = "";

            foreach (var ch in value)
            {
                if (char.IsLetterOrDigit(ch))
                    cleaned += ch;

                if (cleaned.Length >= 2)
                    break;
            }

            if (cleaned.Length == 0)
                cleaned = value.Substring(0, Math.Min(2, value.Length));

            return cleaned.ToUpperInvariant();
        }
    }
}
