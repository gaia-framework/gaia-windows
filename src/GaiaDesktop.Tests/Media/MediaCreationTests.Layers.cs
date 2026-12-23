using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Image;
using Gaia.Sdk.Contracts.Models.Model;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.ViewModels.Media;

namespace GaiaDesktop.Tests;

public sealed partial class MediaCreationTests
{
    private const string Design = "ideogram/ideogram-4-6";
    private const string Text = "ideogram/ideogram-3";

    private static List<ModelInfo> LayerCatalog => JsonSerializer.Deserialize<List<ModelInfo>>("""
        [
          {"id":"ideogram/ideogram-3","capabilities":{"layerization":"text"}},
          {"id":"plain-image"},
          {"id":"ideogram/other","capabilities":{"supportsLayerEditor":true}},
          {"id":"unknown-layer-type","capabilities":{"layerization":"unsupported"}},
          {"id":"google/nano-banana-3","capabilities":{"supportsLayerEditor":true}},
          {"id":"ideogram/ideogram-4-6","displayName":"Ideogram 4.6","capabilities":{"layerization":"design"}},
          {"id":"vertex/nano-banana-3","capabilities":{"supportsLayerEditor":true}}
        ]
        """)!;

    [Theory]
    [InlineData("image/png", null)]
    [InlineData("image/jpeg", "plain-image")]
    [InlineData("image/webp", Text)]
    [InlineData("image/webp", "ideogram/other")]
    public void CompatibleImagesPreferDesignExtraction(string mimeType, string? original)
    {
        var options = LayerSource.Choices(LayerCatalog, original, mimeType);

        Assert.Equal([Design, Text], options.Select(option => option.Model));
        Assert.Equal("Ideogram 4.6", options[0].Name);
        Assert.True(options[0].SupportsGuidance);
        Assert.False(options[1].SupportsGuidance);
        Assert.Equal(new LayerDocumentRequest("saved") { Model = Text }, options[1].Request("saved", "ignored", true));
    }

    [Fact]
    public void ExistingIdeogramTextDraftsUseTheirOldKeyAndNewDesignsHaveSeparateKeys()
    {
        var options = LayerSource.Choices(LayerCatalog, Design, "image/png");

        Assert.Equal(Design, options[0].DraftModel);
        Assert.Null(options[1].DraftModel);
        Assert.Equal(Text, LayerSource.Choices(LayerCatalog, "google/nano-banana-3", "image/png")[2].DraftModel);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("image/svg+xml")]
    [InlineData("video/mp4")]
    [InlineData("image/gif")]
    public void UnsupportedUploadsOfferNoLayerActions(string? mimeType)
    {
        Assert.Empty(LayerSource.Choices(LayerCatalog, null, mimeType));
        Assert.Empty(LayerSource.Choices([], "google/nano-banana-3", "image/png"));
    }

    [Theory]
    [InlineData("google/nano-banana-3")]
    [InlineData("vertex/nano-banana-3")]
    public void NanoBananaKeepsItsNativeRouteAndDoesNotSendDesignOptions(string original)
    {
        var options = LayerSource.Choices(LayerCatalog, original, "image/png");

        Assert.Equal([null, Design, Text], options.Select(option => option.Model));
        Assert.Equal(new LayerDocumentRequest("saved"), options[0].Request("saved", "unused", false));
    }

    [Fact]
    public void GuidanceIsOptionalAndBoundedForDesignExtraction()
    {
        var design = LayerSource.Choices(LayerCatalog, null, "image/png")[0];
        var automatic = design.Request("saved", "  ", true);
        var guided = design.Request("saved", "  Separate the boat  ", false);

        Assert.Null(automatic.Prompt);
        Assert.True(automatic.EditableText);
        Assert.Equal("Separate the boat", guided.Prompt);
        Assert.False(guided.EditableText);
        Assert.Throws<ArgumentException>(() => design.Request("saved", new string('a', 1001), true));
    }

    [Fact]
    public void DraftsAreIsolatedByAccountModelAndDocumentWithOriginalDraftsPreserved()
    {
        var key = new LayerDraftKey("drafts", "endpoint", "owner", "image");
        var hash = System.Security.Cryptography.SHA256.HashData("""["endpoint","owner","image"]"""u8);

        Assert.Equal(Path.Combine("drafts", Convert.ToHexString(hash) + ".json"), key.GetPath());
        Assert.NotEqual(key.GetPath(), key.GetPath(Design));
        Assert.NotEqual(key.GetPath(Design), key.GetPath(Text));
        Assert.NotEqual(key.GetPath(Design), key.GetPath(documentId: Design));
        Assert.NotEqual(key.GetPath(documentId: "first"), key.GetPath(documentId: "second"));
        Assert.NotEqual(key.GetPath(), new LayerDraftKey("drafts", "endpoint", "other", "image").GetPath());
    }

    [Fact]
    public async Task RequestsDistinguishPreparedDocumentsFromNewExtractions()
    {
        var authority = new Authority();
        var requests = new List<JsonElement>();
        using var transport = new Handler(async (message, token) =>
        {
            Assert.Equal(HttpMethod.Post, message.Method);
            Assert.Equal("/images/layer-documents", message.RequestUri!.AbsolutePath);
            requests.Add(JsonSerializer.Deserialize<JsonElement>(await message.Content!.ReadAsStringAsync(token)));
            return Response("""{"svg":"<svg/>"}""");
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        var design = LayerSource.Choices(LayerCatalog, null, "image/png")[0];

        Assert.Equal("<svg/>", await client.CreateLayerDocumentAsync("saved"));
        await client.PrepareLayerDocumentAsync(new("saved") { LayerDocumentId = "prepared" });
        await client.PrepareLayerDocumentAsync(design.Request("saved", "Boat", false));

        Assert.Equal(3, requests.Count);
        Assert.Single(requests[0].EnumerateObject());
        Assert.Equal("saved", requests[0].GetProperty("sourceMediaId").GetString());
        Assert.Equal(2, requests[1].EnumerateObject().Count());
        Assert.Equal("prepared", requests[1].GetProperty("layerDocumentId").GetString());
        Assert.Equal(Design, requests[2].GetProperty("model").GetString());
        Assert.Equal("Boat", requests[2].GetProperty("prompt").GetString());
        Assert.False(requests[2].GetProperty("editableText").GetBoolean());
    }

    [Fact]
    public void ChatRequiresACompletedPreparedDocumentAndNeverForwardsItsIdAsMessageContent()
    {
        var result = JsonSerializer.Deserialize<JsonElement>("""
            {"value":{"images":[{"type":"image","mediaId":"saved","mimeType":"image/png"}],"layerDocumentId":"prepared"}}
            """);
        var tool = new MessageContentItem
        {
            Type = "tool_invocation",
            FunctionName = "layerize_image",
            Status = "running",
            DisplayResult = result,
        };

        Assert.True(tool.IsImageToolRunning);
        Assert.Empty(tool.ToolImages);
        tool.Status = "completed";

        var image = Assert.Single(tool.ToolImages);
        Assert.Equal("saved", image.MediaId);
        Assert.Equal("prepared", image.LayerDocumentId);
        Assert.DoesNotContain("prepared", JsonSerializer.Serialize(image));
        Assert.Null(Assert.Single(ImageResultProjection.Read("edit_image", "completed", result)).LayerDocumentId);

        tool.DisplayResult = JsonSerializer.Deserialize<JsonElement>("""{"images":[{"mediaId":"saved"}]}""");
        Assert.Empty(tool.ToolImages);
    }

    [Fact]
    public void ChatKeepsTheSamePreviewOnUrlRotationButRebindsForAnotherPreparedDocument()
    {
        var tool = new MessageContentItem
        {
            Type = "tool_invocation",
            FunctionName = "layerize_image",
            Status = "completed",
        };

        void Update(string document, string url)
        {
            tool.DisplayResult = JsonSerializer.SerializeToElement(new
            {
                images = new[] { new { mediaId = "poster", url } },
                layerDocumentId = document,
            });
        }

        Update("first", "https://storage.test/one");
        var first = Assert.Single(tool.ToolImages);
        Update("first", "https://storage.test/two");

        Assert.Same(first, Assert.Single(tool.ToolImages));
        Assert.Equal("https://storage.test/two", first.Url);

        Update("second", "https://storage.test/two");
        var next = Assert.Single(tool.ToolImages);

        Assert.NotSame(first, next);
        Assert.Equal("second", next.LayerDocumentId);
        Assert.Equal("Editable layers", tool.ToolImageHeading);
    }
}
