using Gaia.Sdk.Contracts.Models.Model;
using Gaia.Sdk.Media;

namespace GaiaDesktop.Shared.ViewModels.Media;

/// <summary>A layer preparation route offered by the server for the selected image.</summary>
public sealed record LayerSource(string Name, string? Model, string Description, bool SupportsGuidance = false)
{
    public const int MaxPromptLength = 1000;

    public string? DraftModel { get; private init; } = Model;

    public static IReadOnlyList<LayerSource> Choices(IReadOnlyList<ModelInfo> catalog, string? originalModel, string? mimeType)
    {
        var compatible = mimeType?.ToLowerInvariant() is "image/png" or "image/jpeg" or "image/webp";
        var choices = new List<LayerSource>();
        var original = catalog.FirstOrDefault(model => model.Id == originalModel);
        var explicitRoutes = catalog.Any(model => model.Capabilities?.Layerization is "design" or "text"
            && SameProvider(model, original));

        foreach (var model in catalog.DistinctBy(model => model.Id))
        {
            if (model.Capabilities is not { } capabilities || string.IsNullOrWhiteSpace(model.Id))
                continue;

            var name = string.IsNullOrWhiteSpace(model.DisplayName) ? model.Id : model.DisplayName;

            switch (capabilities.Layerization)
            {
                case "design" when compatible:
                    choices.Add(new(name, model.Id, "Separate objects and text into movable layers.", true));
                    break;
                case "text" when compatible:
                    choices.Add(new(name + " · Text only", model.Id, "Separate editable text from the background. Objects stay in the background.")
                    {
                        // Existing Ideogram drafts contain text layers under the original model key.
                        DraftModel = SameProvider(model, original) ? null : model.Id,
                    });
                    break;
                case null when !explicitRoutes && capabilities.SupportsLayerEditor && originalModel == model.Id:
                    choices.Add(new(name, null, "Prepare editable layers using the original image model."));
                    break;
            }
        }

        // Preserve the original provider's native route, then prefer full design extraction over text only.
        return choices.OrderBy(source => source.Model != null).ThenByDescending(source => source.SupportsGuidance).ToList();
    }

    private static bool SameProvider(ModelInfo model, ModelInfo? original)
    {
        if (original == null || string.IsNullOrWhiteSpace(model.Id)) return false;
        if (!string.IsNullOrWhiteSpace(model.Provider) && !string.IsNullOrWhiteSpace(original.Provider))
            return string.Equals(model.Provider, original.Provider, StringComparison.OrdinalIgnoreCase);

        var separator = model.Id.IndexOf('/');
        return separator > 0 && original.Id.StartsWith(model.Id[..(separator + 1)], StringComparison.Ordinal);
    }

    public LayerDocumentRequest Request(string mediaId, string? prompt, bool editableText)
    {
        var guidance = SupportsGuidance ? prompt?.Trim() : null;

        if (guidance?.Length > MaxPromptLength)
            throw new ArgumentException($"Keep the layer description to {MaxPromptLength} characters or fewer.", nameof(prompt));

        return new(mediaId)
        {
            Model = Model,
            Prompt = string.IsNullOrEmpty(guidance) ? null : guidance,
            EditableText = SupportsGuidance ? editableText : null,
        };
    }
}
