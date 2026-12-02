namespace GaiaDesktop.Shared.Services.Authentication
{
    public interface ITokenStorageService
    {
        void SaveToken(string token, DateTime expiresAt);
        void SaveRefreshToken(string token);
        string GetToken();
        string GetRefreshToken();
        void DeleteToken();
        void DeleteRefreshToken();
        bool IsTokenExpired();
        bool IsCloseToExpiry();
    }
}
