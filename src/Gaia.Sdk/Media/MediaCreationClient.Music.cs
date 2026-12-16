using System.Text.Json.Serialization;
using Gaia.Sdk.Contracts.Dto.Media;

namespace Gaia.Sdk.Media;

public sealed partial class MediaCreationClient
{
    private sealed record MusicCatalog(List<MusicModel> Models);

    public async Task<IReadOnlyList<MusicModel>> ListMusicModelsAsync(CancellationToken cancellation = default)
    {
        var catalog = await GetJsonAsync<MusicCatalog>("/models?type=music", cancellation);

        // Older servers can ignore an unfamiliar catalog filter.
        return (catalog.Models ?? [])
            .Where(model => model is { Type: "music", Id.Length: > 0, Capabilities.Formats.Length: > 0 } &&
                model.Capabilities.Formats.All(format => !string.IsNullOrWhiteSpace(format)))
            .ToList();
    }

    /// <summary>Submits one generation for library delivery. Stopping the wait may leave a render in progress.</summary>
    public Task<MusicGenerationResponse> GenerateMusicAsync(MusicGenerationRequest request, CancellationToken cancellation = default)
    {
        if (request.ReferenceMediaId != null && request.EditMediaId != null)
            throw new ArgumentException("Choose either a reference or a track to edit.", nameof(request));

        return SubmitOnceAsync<MusicGenerationResponse>("/music?delivery=library", request, cancellation);
    }
}

public sealed record MusicModel(string Id, string Provider, string? DisplayName, MusicCapabilities Capabilities)
{
    public string? Type { get; init; }

    public string? ProviderModel { get; init; }

    public override string ToString()
    {
        var name = string.IsNullOrWhiteSpace(DisplayName) ? Id : DisplayName;
        if (string.IsNullOrWhiteSpace(Provider)) return name;

        return $"{name} ({char.ToUpperInvariant(Provider[0])}{Provider[1..]})";
    }
}

public sealed record MusicCapabilities(
    string[] Formats,
    bool AudioReference,
    bool Editing,
    int MinReferenceSeconds,
    int MaxReferenceSeconds,
    long MaxReferenceBytes,
    int UploadPartBytes);

public sealed record MusicGenerationRequest(string Model, string Prompt, string Format)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReferenceMediaId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EditMediaId { get; init; }
}

public sealed record MusicGenerationResponse(List<MediaDto> Media, bool CompletionNotified = false);
