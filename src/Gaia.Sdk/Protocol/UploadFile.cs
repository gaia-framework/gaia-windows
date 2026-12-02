namespace Gaia.Sdk.Protocol;

/// <summary>One multipart file. OpenContent must return fresh content for each send attempt.</summary>
public sealed record UploadFile(string FileName, Func<HttpContent> OpenContent)
{
    internal void AddTo(MultipartFormDataContent form, string field)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(FileName);
        var content = OpenContent();
        try { form.Add(content, field, FileName); }
        catch { content.Dispose(); throw; }
    }
}
