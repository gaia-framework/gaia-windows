using System.Net;

namespace Gaia.Sdk.Core;

public sealed class GaiaApiException : Exception
{
    public GaiaApiException(
        string message,
        HttpStatusCode statusCode,
        string? code = null,
        bool? retryable = null,
        object? details = null)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
        Retryable = retryable;
        Details = details;
    }

    public HttpStatusCode StatusCode { get; }

    public string? Code { get; }

    public string? Reason { get; init; }

    public bool? Retryable { get; }

    public object? Details { get; }

    /// <summary>True when GAIA could not confirm the provider outcome. Repeating the request may duplicate work.</summary>
    public bool? Uncertain { get; init; }
}
