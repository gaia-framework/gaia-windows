using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Image;
using GaiaDesktop.Shared.Models.Image;
using Gaia.Sdk.Contracts.Models.Model;
using GaiaDesktop.Services.Media;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Models.Chat;

namespace GaiaDesktop.Tests;

public sealed class NativeImageParityTests
{
    [Theory]
    [InlineData("script")]
    [InlineData("style")]
    public void LayerEditorAllowsItsBundledContentUnderThePinnedPolicy(string tag)
    {
        var page = File.ReadAllText(LayerEditorPath()).ReplaceLineEndings("\n");
        var opening = $"<{tag}>";
        var start = page.IndexOf(opening, StringComparison.Ordinal);
        var end = page.IndexOf($"</{tag}>", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start + opening.Length);

        var content = System.Text.Encoding.UTF8.GetBytes(page[(start + opening.Length)..end]);
        var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(content));
        Assert.Contains($"{tag}-src 'sha256-{hash}'", page, StringComparison.Ordinal);
    }

    private static string LayerEditorPath([System.Runtime.CompilerServices.CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "GaiaDesktop.WinUI", "Assets", "LayerEditor", "gaia-layer-editor.html"));

    [Fact]
    public void PaintAndEraseAreBoundedOnTheSourceGrid()
    {
        const int width = 53, height = 29;
        var mask = new byte[width * height];
        MaskBrush.Draw(mask, width, height, new(5.5, 7.5), new(35.5, 7.5), 6, false);
        Assert.Equal(255, mask[7 * width + 16]);
        Assert.Equal(0, mask[15 * width + 16]);
        Assert.Equal(0, mask[7 * width + 40]);
        MaskBrush.Draw(mask, width, height, new(20.5, 0), new(20.5, 28), 4, true);
        Assert.Equal(0, mask[7 * width + 20]);
        Assert.Equal(255, mask[7 * width + 16]);
        var descending = new byte[width * height];
        var ascending = new byte[width * height];
        MaskBrush.Draw(descending, width, height, new(-7, -4), new(39, 20), 5, false);
        MaskBrush.Draw(ascending, width, height, new(39, 20), new(-7, -4), 5, false);
        Assert.Equal(descending, ascending);
    }

    [Fact]
    public void MaskSupportRequiresTheCurrentServerCapabilityAndRestoresTheSavedSelectionPreview()
    {
        var older = JsonSerializer.Deserialize<ImageEditingModel>("""{"id":"old"}""")!;
        Assert.False(older.SupportsMask);
        var current = JsonSerializer.Deserialize<ImageEditingCapabilities>("""
            {"enabled":true,"models":[{"id":"some/alias","provider":"openai","supportsMask":true,"maxInputImages":2}],
            "limits":{"maxInputImages":4,"maxInputPixels":16822272}}
            """)!;
        Assert.Equal("openai", Assert.Single(current.Models).Provider);
        Assert.Equal(2, current.Models[0].MaxInputImages);
        Assert.Equal(16822272, current.Limits!.MaxInputPixels);
        var item = JsonSerializer.Deserialize<MessageContentItem>("""
            {"type":"image","mediaId":"original","editSelection":{"maskMediaId":"mask","maskUrl":"https://gaia.test/signed"}}
            """)!;
        Assert.Equal("mask", item.EditSelection!.MaskMediaId);
        Assert.Equal("original", item.MediaId);
    }

    [Theory]
    [InlineData("generate_image", "running", true)]
    [InlineData("edit_image", "executing", true)]
    [InlineData("edit_image", "in_progress", true)]
    [InlineData("edit_image", "requires_approval", false)]
    [InlineData("edit_image", "completed", false)]
    [InlineData("edit_image", "failed", false)]
    [InlineData("unrelated_tool", "running", false)]
    public void ImageProgressDoesNotClaimSuccessOrChangeOtherTools(string function, string status, bool expected)
    {
        var item = new MessageContentItem { Type = "tool_invocation", FunctionName = function, Status = status };
        Assert.Equal(expected, item.IsImageToolRunning);
        Assert.False(item.HasToolImages);
        Assert.Equal(function == "edit_image" ? "Editing image…" : "Creating image…", item.ImageToolProgressLabel);
    }

    [Fact]
    public void LateSavedIdentityNotifiesActionsWithoutChangingTransportOrContentIdentity()
    {
        var item = new MessageContentItem { Type = "image", ContentItemId = "streamed", Url = "https://storage.test/preview" };
        var notifications = new List<string?>();
        item.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        Assert.False(item.HasSavedImage);
        item.MediaId = "saved";
        item.MediaId = "saved";
        Assert.True(item.HasSavedImage);
        Assert.Equal(new[] { nameof(MessageContentItem.MediaId), nameof(MessageContentItem.HasSavedImage) }, notifications);
        Assert.Equal("streamed", item.ContentItemId);
        Assert.Equal("https://storage.test/preview", item.Url);
    }

    [Fact]
    public void NativeImageOnlyStreamingAndHydrationKeepOneObservableMediaProjection()
    {
        var message = new GaiaDesktop.Shared.ViewModels.ChatMessageViewModel { Role = "assistant" };
        var media = message.MediaItems;
        var changed = new List<string?>();
        message.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        message.Content.Add(new MessageContentItem { Type = "image", MediaId = "native", Url = "https://fixture.test/old" });
        var first = Assert.Single(media);
        Assert.True(message.HasMedia);
        Assert.True(message.HasImages);
        Assert.Contains(nameof(message.HasMedia), changed);
        message.Content.Add(new MessageContentItem { Type = "text", Text = "Here is the image" });
        Assert.Same(first, Assert.Single(media));
        message.UpdateFromDto(new ChatMessageDto
        {
            Id = "persisted", Role = "assistant", Content = [new MessageContentItem
            {
                Type = "image", MediaId = "native", ContentItemId = "persisted-content", Url = "https://fixture.test/new", MimeType = "image/webp",
                EditSelection = new ImageEditPreview("saved-mask"),
            }],
        });
        Assert.Same(media, message.MediaItems);
        Assert.Same(first, Assert.Single(media));
        Assert.Equal("https://fixture.test/new", first.Url);
        Assert.Equal("image/webp", first.MimeType);
        Assert.Equal("saved-mask", first.EditSelection?.MaskMediaId);
        message.Content.Clear();
        Assert.Empty(media);
        Assert.False(message.HasMedia);
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void ReorderedMediaRetainsProvisionalItemsUntilTheirSavedIdsConflict()
    {
        var message = new GaiaDesktop.Shared.ViewModels.ChatMessageViewModel();
        var image = new MessageContentItem { Type = "image", ContentItemId = "preview", EditSelection = new ImageEditPreview("mask") };
        var video = new MessageContentItem { Type = "video", MediaId = "clip", Url = "old", FileName = "clip.mp4" };
        message.Content.Add(image);
        message.Content.Add(video);
        var media = message.MediaItems;

        message.UpdateFromDto(new ChatMessageDto
        {
            Content =
            [
                new() { Type = "video", MediaId = "clip", Url = "renewed" },
                new() { Type = "image", ContentItemId = "preview", MediaId = "original" },
                new() { Type = "video", MediaId = "clip", Url = "duplicate" },
            ],
        });
        Assert.Same(media, message.MediaItems);
        Assert.Collection(media, first => Assert.Same(video, first), second => Assert.Same(image, second));
        Assert.Equal("renewed", video.Url);
        Assert.Equal("clip.mp4", video.FileName);
        Assert.Equal("original", image.MediaId);
        Assert.Null(image.EditSelection);

        var replacement = new MessageContentItem { Type = "image", ContentItemId = "preview", MediaId = "edited" };
        message.UpdateFromDto(new ChatMessageDto { Content = [replacement] });
        Assert.Same(replacement, Assert.Single(media));
        Assert.Equal("original", image.MediaId);
    }

    [Fact]
    public void ReusingASourceInAnotherMessageReplacesOrClearsItsPaintedSelection()
    {
        var message = new GaiaDesktop.Shared.ViewModels.ChatMessageViewModel();
        var selections = new string?[] { "first-mask", "second-mask", null, "first-mask" };
        MessageContentItem? preview = null;

        for (var index = 0; index < selections.Length; index++)
        {
            var maskId = selections[index];
            message.UpdateFromDto(new ChatMessageDto
            {
                Id = $"message-{index}",
                Role = "user",
                Content = [new MessageContentItem
                {
                    Type = "image",
                    MediaId = "same-source",
                    EditSelection = maskId is null ? null : new ImageEditPreview(maskId),
                }],
            });

            var current = Assert.Single(message.MediaItems);
            preview ??= current;
            Assert.Same(preview, current);
            Assert.Equal(maskId, current.EditSelection?.MaskMediaId);
        }
    }

    [Fact]
    public void LateRunAcceptanceOnlyRemovesTheMatchingStoredDraft()
    {
        using var drafts = new ChatComposerDraftSession(new EventAggregator());
        var area = new PaintedSelection("source", "editor", 2, 2, [1]);
        var source = new MessageContentItem { Type = "image", MediaId = "source" };
        drafts.Save("chat", "send this", [], [source], area);
        drafts.RemoveAcceptedSelection("chat", "send this", [], [source], area);
        Assert.Null(drafts.Take("chat"));
        drafts.Save("chat", "updated text", [], [source], area);
        drafts.RemoveAcceptedSelection("chat", "send this", [], [source], area);
        Assert.Equal("updated text", drafts.Take("chat")?.Text);
    }

    [Fact]
    public void DraftsKeepTextAndAttachmentsTogetherWithoutReplacingOtherConversations()
    {
        using var drafts = new ChatComposerDraftSession(new EventAggregator());
        var image = new MessageContentItem { Type = "image", MediaId = "saved", MimeType = "image/webp", FileName = "original.webp" };
        drafts.Save("conversation", "Change the color", ["fresh-upload"], [image]);
        drafts.Save("new:default", "Unrelated draft", [], []);
        image.MediaId = "changed-after-selection";
        Assert.Null(drafts.Take("library-draft"));
        var restored = Assert.IsType<ChatComposerDraftSession.Draft>(drafts.Take("conversation"));
        Assert.Equal("Change the color", restored.Text);
        Assert.Equal("fresh-upload", Assert.Single(restored.Uploads));
        Assert.Equal("saved", Assert.Single(restored.Images).MediaId);
        Assert.Equal("image/webp", restored.Images[0].MimeType);
        Assert.Equal("Unrelated draft", drafts.Take("new:default")!.Text);
        Assert.Null(drafts.Take("conversation"));
    }

    [Fact]
    public void SavedReferenceSessionDraftsOmitDeliveryUrlsAndKeepFreshUploadsSeparate()
    {
        using var drafts = new ChatComposerDraftSession(new EventAggregator());
        drafts.Save("chat", "Edit", ["fresh-upload"], [new MessageContentItem
        {
            Type = "image", MediaId = "saved", Url = "https://delivery.example/private?sig=old",
            UrlExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5), FileName = "original.webp", MimeType = "image/webp",
        }]);
        var draft = Assert.IsType<ChatComposerDraftSession.Draft>(drafts.Take("chat"));
        var image = Assert.Single(draft.Images);
        Assert.Equal("saved", image.MediaId);
        Assert.Null(image.Url);
        Assert.Null(image.UrlExpiresAt);
        Assert.Equal("original.webp", image.FileName);
        Assert.Equal("fresh-upload", Assert.Single(draft.Uploads));
    }

    [Fact]
    public void SessionDraftsDisappearOnLogoutAndDoNotSurviveProcessRecreation()
    {
        var events = new EventAggregator();
        using var drafts = new ChatComposerDraftSession(events);
        drafts.Save("conversation", "Only with this image", [], [new MessageContentItem { Type = "image", MediaId = "saved" }]);
        using var recreatedSession = new ChatComposerDraftSession(events);
        Assert.Null(recreatedSession.Take("conversation"));
        events.PublishLogoutRequested(new LogoutRequestedEvent());
        Assert.Null(drafts.Take("conversation"));
        drafts.Save("cleared", "old text", [], []);
        drafts.Save("cleared", "", [], []);
        Assert.Null(drafts.Take("cleared"));
    }

    [Theory]
    [InlineData("generate_image", "Generated image")]
    [InlineData("edit_image", "Edited image")]
    public void ProjectsOnlyCompletedCanonicalImages(string function, string label)
    {
        var item = new MessageContentItem { Type = "tool_invocation", FunctionName = function, Status = "executing" };
        item.DisplayResult = Json("""{"value":{"images":[{"type":"image","mediaId":"first","mimeType":"image/png"},{"mediaId":"first"},{"url":"https://legacy.example/image"}]}}""");
        Assert.Empty(item.ToolImages);
        item.Status = "completed";
        item.NotifyToolInvocationChanged();
        Assert.Single(item.ToolImages);
        Assert.Equal(label, item.ToolImageHeading);
        Assert.Equal("first", item.ToolImages[0].MediaId);
    }

    [Theory]
    [InlineData("generate_image", "failed", "{\"images\":[{\"mediaId\":\"a\"}]}")]
    [InlineData("other_tool", "completed", "{\"images\":[{\"mediaId\":\"a\"}]}")]
    [InlineData("edit_image", "completed", "null")]
    [InlineData("generate_image", "completed", "{\"images\":[null,1,{}, {\"type\":\"audio\",\"mediaId\":\"a\"}]}")]
    [InlineData("generate_image", "completed", "{\"images\":\"not-images\"}")]
    public void InvalidOrUnfinishedResultsHaveNoSuccessfulHeading(string function, string status, string json)
    {
        var item = new MessageContentItem { FunctionName = function, Status = status, DisplayResult = Json(json) };
        Assert.False(item.HasToolImages);
    }

    [Fact]
    public void RepeatedImageProjectionNotificationsDoNotChurnTheObservableCollection()
    {
        var item = new MessageContentItem { FunctionName = "edit_image", Status = "completed",
            DisplayResult = Json("""{"images":[{"mediaId":"saved"}]}""") };
        var images = item.ToolImages;
        var first = Assert.Single(images);
        var changes = 0;
        images.CollectionChanged += (_, _) => changes++;
        for (var i = 0; i < 4; i++)
        {
            item.NotifyToolInvocationChanged();
            Assert.True(item.HasToolImages);
            Assert.Same(first, Assert.Single(item.ToolImages));
        }
        Assert.Equal(0, changes);
        item.DisplayResult = Json("""{"images":[{"mediaId":"replacement"}]}""");
        item.NotifyToolInvocationChanged();
        // A consumer holding the bound collection updates before another getter is evaluated.
        Assert.Equal("replacement", Assert.Single(images).MediaId);
    }

    [Fact]
    public void BoundProjectionUpdatesOnInputAssignmentAndGettersNeverReparseJson()
    {
        var item = new MessageContentItem();
        var images = item.ToolImages;
        using (var document = JsonDocument.Parse("""{"images":[{"mediaId":"saved"}]}"""))
        {
            item.DisplayResult = document.RootElement;
            item.Status = "completed";
            Assert.Empty(images);
            item.FunctionName = "generate_image";
            Assert.Equal("saved", Assert.Single(images).MediaId);
        }
        // The input document is disposed: binding reads must use the existing projection, not JSON.
        Assert.Same(images, item.ToolImages);
        Assert.True(item.HasToolImages);
        Assert.Equal("Generated image", item.ToolImageHeading);
    }

    [Fact]
    public void LateResultAssignmentUpdatesHeldCollectionWithoutGetterOrManualNotification()
    {
        var item = new MessageContentItem { FunctionName = "edit_image", Status = "completed" };
        var images = item.ToolImages;
        item.DisplayResult = Json("""{"images":[{"mediaId":"saved","url":"https://storage.test/old"}]}""");
        var first = Assert.Single(images);
        item.DisplayResult = Json("""{"images":[{"mediaId":"saved","url":"https://storage.test/new"}]}""");
        Assert.Same(first, Assert.Single(images));
        Assert.Equal("https://storage.test/new", first.Url);
        item.Status = "failed";
        Assert.Empty(images);
    }

    [Fact]
    public void MediaObjectsAndCollectionSurviveTextPersistedIdsAndUrlRotation()
    {
        var item = new MessageContentItem { FunctionName = "edit_image", Status = "completed", ToolInvocationId = "call" };
        item.DisplayResult = Json("""{"images":[{"mediaId":"a","url":"https://storage.test/old","fileSize":"malformed"},{"mediaId":"b"}]}""");
        var images = item.ToolImages;
        var first = images[0];
        Assert.Equal("Edited images", item.ToolImageHeading);
        item.ContentItemId = "persisted";
        item.Text = "Done";
        item.DisplayResult = Json("""{"images":[{"mediaId":"a","url":"https://storage.test/new"},{"mediaId":"b"}]}""");
        item.NotifyToolInvocationChanged();
        Assert.Same(images, item.ToolImages);
        Assert.Same(first, item.ToolImages[0]);
        Assert.Equal("https://storage.test/new", first.Url);
        Assert.Collection(item.ToolImages, image => Assert.Equal("a", image.MediaId), image => Assert.Equal("b", image.MediaId));
        Assert.DoesNotContain("ToolImages", JsonSerializer.Serialize(item));
        Assert.DoesNotContain("ToolImages", Newtonsoft.Json.JsonConvert.SerializeObject(item));
    }

    [Fact]
    public void ServerDefaultAndUnsetOptionsAreOmitted()
    {
        var body = new ImageGenerationRequest { Prompt = "fixture" }.ToWireBody();
        Assert.Single(body);
        Assert.Equal("fixture", body["prompt"]);
        var explicitBody = new ImageGenerationRequest { Prompt = "fixture", Model = "openai/gpt-image-2.5-flare", Quality = "max", OutputFormat = "webp", OutputCompression = 0, Size = "1536x1024", Count = 2 }.ToWireBody();
        Assert.Equal("max", explicitBody["quality"]);
        Assert.Equal(0, explicitBody["outputCompression"]);
        Assert.Equal("openai/gpt-image-2.5-flare", explicitBody["model"]);
    }

    [Fact]
    public void CapabilitiesAreOptionalAndKeepNativeModelsSeparateFromImageOnlyModels()
    {
        Assert.Null(JsonSerializer.Deserialize<ModelInfo>("""{"id":"older-chat"}""")!.SupportsTools);
        var native = JsonSerializer.Deserialize<ModelInfo>("""{"id":"google/gemini-3.1-flash-image","type":"llm","supportsConversationalImageEditing":true,"supportsTools":false,"unknown":true}""")!;
        Assert.True(native.SupportsConversationalImageEditing);
        Assert.False(native.SupportsTools);
        Assert.Equal("llm", native.Type);
    }

    [Fact]
    public void UpscaleUsesOnlyAdvertisedSizesWhenAvailableAndDefaultsOtherwise()
    {
        var request = new ImageGenerationRequest { Operation = "upscale", Size = "2048x2048", Count = 2 };
        var caps = new ImageModelCapabilities { UpscaleSizes = ["3072x3072"] };

        Assert.Null(ImageGenerationOptionsPolicy.Validate(request, null));
        Assert.Null(ImageGenerationOptionsPolicy.Validate(request, new ImageModelCapabilities()));
        Assert.Equal("Choose an available upscale size.", ImageGenerationOptionsPolicy.Validate(request, caps));

        request.Size = "3072x3072";
        Assert.Null(ImageGenerationOptionsPolicy.Validate(request, caps));
    }

    [Fact]
    public void ValidatesOutputCombinationsAndCustomDimensionsFromCapabilities()
    {
        var caps = new ImageModelCapabilities
        {
            Qualities = ["low", "max"], Backgrounds = ["transparent"], OutputFormats = ["png", "jpeg", "webp"], OutputCompression = true, Sizes = ["auto"], MaxOutputImages = 4,
            CustomSize = new ImageCustomSize { Multiple = 16, MaxEdge = 4096, MinPixels = 1_000_000, MaxPixels = 4_200_000, MaxAspectRatio = 3 },
        };
        var request = new ImageGenerationRequest { Count = 2, Quality = "max", Size = "1536x1024", Background = "transparent", OutputFormat = "webp", OutputCompression = 80 };
        Assert.Null(ImageGenerationOptionsPolicy.Validate(request, caps));
        request.OutputFormat = "jpeg";
        Assert.Contains("Transparency", ImageGenerationOptionsPolicy.Validate(request, caps));
        request.OutputFormat = "png";
        Assert.Contains("Compression", ImageGenerationOptionsPolicy.Validate(request, caps));
        request.OutputCompression = null;
        request.Size = "999999999999x1";
        Assert.NotNull(ImageGenerationOptionsPolicy.Validate(request, caps));
        Assert.NotNull(ImageGenerationOptionsPolicy.Validate(new ImageGenerationRequest { Quality = "max" }, null));
    }

    [Fact]
    public void OriginalFormatDetectionNeverReencodesImages()
    {
        Assert.Equal(("image/png", ".png"), MediaImageService.DetectFormat(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
        Assert.Equal(("image/jpeg", ".jpg"), MediaImageService.DetectFormat(new byte[] { 255, 216, 255 }));
        Assert.Equal(("image/webp", ".webp"), MediaImageService.DetectFormat("RIFF1234WEBP"u8));
        Assert.Null(MediaImageService.DetectFormat("<html>invalid"u8));
    }
}
