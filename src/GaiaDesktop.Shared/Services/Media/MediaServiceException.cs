namespace GaiaDesktop.Shared.Services.Media;

public sealed class MediaServiceException : Exception
{
    public MediaServiceException(string message, string? code, bool? retryable, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
        Retryable = retryable;
    }

    public string? Code { get; }

    public bool? Retryable { get; }
}
