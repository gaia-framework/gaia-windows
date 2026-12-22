using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Services.Image;
using GaiaDesktop.Shared.Dto;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Models.Image;
using GaiaDesktop.Shared.Models.Image;
using Gaia.Sdk.Contracts.Models.Model;
using GaiaDesktop.Shared.Models.Prompts;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Image;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using Newtonsoft.Json;

namespace GaiaDesktop.Tests;

public sealed class ImageGenerationFailureTests
{
    [Theory]
    [InlineData(1.0000000000000002, 80)]
    [InlineData(1, 80.5)]
    [InlineData(double.NaN, 80)]
    [InlineData(1, double.PositiveInfinity)]
    public async Task ImageOptionsRejectInvalidNumbersBeforeSubmittingAndAllowCorrection(double count, double compression)
    {
        var service = new EmptyImageService();
        var models = new DeferredModelService();
        models.Result.SetResult([new ModelInfo
        {
            Id = "jpeg-model",
            Capabilities = new ImageModelCapabilities { MaxOutputImages = 4, OutputFormats = ["jpeg"], OutputCompression = true }
        }]);
        var model = new NewImageDialogViewModel(new TestSettings(), service, new RecordingEventAggregator(), models, new NullLogger());
        await model.LoadModels();
        model.SelectedModel = "jpeg-model";
        model.Prompt = "Test image";
        model.OutputFormat = "jpeg";
        model.Count = count;
        model.Compression = compression;
        var generate = (IAsyncRelayCommand)model.GenerateImageCommand;

        await generate.ExecuteAsync(null);

        Assert.Null(service.Request);
        Assert.Equal("Image count and compression must be whole numbers.", model.ErrorMessage);

        model.Count = 4;
        model.Compression = 0;
        await generate.ExecuteAsync(null);

        Assert.Equal(4, service.Request?.Count);
        Assert.Equal(0, service.Request?.OutputCompression);
    }

    [Fact]
    public async Task CustomSizeReachesGenerationRequestAndEditableXamlBindsTypedText()
    {
        var service = new EmptyImageService();
        var models = new DeferredModelService();
        models.Result.SetResult([new ModelInfo { Id = "custom-size-model", Capabilities = new ImageModelCapabilities
        {
            Sizes = ["auto"], CustomSize = new ImageCustomSize { Multiple = 16, MaxEdge = 4096,
                MinPixels = 65536, MaxPixels = 16777216, MaxAspectRatio = 3 },
        } }]);
        var model = new NewImageDialogViewModel(new TestSettings(), service, new RecordingEventAggregator(), models, new NullLogger());
        await model.LoadModels();
        model.SelectedModel = "custom-size-model";
        model.Prompt = "Fixture only";
        model.Size = " 1280x1024 ";
        await ((IAsyncRelayCommand)model.GenerateImageCommand).ExecuteAsync(null);
        Assert.Equal("1280x1024", service.Request?.Size);

        var xaml = System.Xml.Linq.XDocument.Load(DialogPath());
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var combo = xaml.Descendants().Single(element => (string?)element.Attribute(x + "Name") == "SizeComboBox");
        Assert.Contains("ViewModel.Size, Mode=TwoWay", (string?)combo.Attribute("Text"));
        Assert.Null(combo.Attribute("SelectedItem"));
        Assert.Equal("SizeSelectionChanged", (string?)combo.Attribute("SelectionChanged"));
        Assert.Contains("ViewModel.Size = SizeComboBox.Text", File.ReadAllText(DialogPath() + ".cs"));
    }

    private static string DialogPath([System.Runtime.CompilerServices.CallerFilePath] string sourcePath = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourcePath)!, "..", "..", "GaiaDesktop.WinUI", "Views", "Dialogs", "NewImageDialog.xaml"));

    [Fact]
    public void GenerationTransportMustImplementCancellationInsteadOfOnlyCancellingTheWait()
    {
        var method = typeof(IImageGenerationService).GetMethod(nameof(IImageGenerationService.GenerateImagesAsync),
            [typeof(ImageGenerationRequest), typeof(CancellationToken)]);
        Assert.True(method!.IsAbstract);
    }

    [Theory]
    [InlineData("", NewImageDialogViewModel.ServerDefault)]
    [InlineData("explicit-unavailable-image-model", "explicit-unavailable-image-model")]
    public async Task DialogDiscoveryReconcilesSelectionWithoutOverwritingExplicitPreference(string preference, string expected)
    {
        var settings = new TestSettings();
        settings.Set(UserSettings.ImageModel, preference);
        var modelService = new DeferredModelService();
        var viewModel = new NewImageDialogViewModel(settings, new EmptyImageService(), new RecordingEventAggregator(), modelService, new NullLogger());
        var load = viewModel.LoadModels();
        Assert.True(viewModel.IsLoadingModels);
        Assert.False(viewModel.CanGenerate);
        modelService.Result.SetResult([new ModelInfo { Id = "available-image-model" }]);
        await load;
        Assert.False(viewModel.IsLoadingModels);
        Assert.True(viewModel.CanGenerate);
        Assert.False(viewModel.CanSubmit);
        viewModel.Prompt = "A copper pendant lamp";
        Assert.True(viewModel.CanSubmit);
        viewModel.Prompt = " ";
        Assert.False(viewModel.CanSubmit);
        Assert.Equal(expected, viewModel.SelectedModel);
        Assert.Contains(expected, viewModel.Models);
        Assert.Equal(preference, settings.Get<string>(UserSettings.ImageModel));
    }

    [Fact]
    public async Task FailedDiscoveryKeepsGenerationDisabledAndShowsUsefulInlineError()
    {
        var modelService = new DeferredModelService();
        var logger = new NullLogger();
        var viewModel = new NewImageDialogViewModel(new TestSettings(), new EmptyImageService(), new RecordingEventAggregator(), modelService, logger);
        var load = viewModel.LoadModels();
        modelService.Result.SetException(new HttpRequestException("fixture only"));
        await load;
        Assert.False(viewModel.IsLoadingModels);
        Assert.False(viewModel.CanGenerate);
        Assert.Contains("discovery failed", viewModel.ErrorMessage);
        Assert.Contains(nameof(HttpRequestException), Assert.Single(logger.Errors));
        Assert.DoesNotContain("fixture only", logger.Errors.Single());
    }

    private sealed class DeferredModelService : IModelService
    {
        public TaskCompletionSource<List<ModelInfo>> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ModelApiResponse> GetModelCatalogAsync() => throw new NotSupportedException();
        public Task<List<ModelInfo>> GetModelsAsync() => throw new NotSupportedException();
        public Task<List<ModelInfo>> GetImageModelsAsync() => Result.Task;
    }

    [Fact]
    public async Task ImageService_ReturnsNoResultInsteadOfThrowingWhenBackendReturnsNoMedia()
    {
        var service = new ImageService(new EmptyGenerationService(), new TestSettings());

        var result = await service.GenerateImagesAsync(
            new PromptDto { Content = "a flying cat", PromptType = PromptType.ImageGeneration },
            "image-model");

        Assert.Null(result);
    }

    [Fact]
    public async Task DialogViewModel_ShowsInlineErrorAndDoesNotCompleteWhenGenerationFails()
    {
        var events = new RecordingEventAggregator();
        var viewModel = new NewImageDialogViewModel(
            new TestSettings(),
            new EmptyImageService(),
            events,
            new EmptyModelService(),
            new NullLogger())
        {
            Prompt = "a flying cat",
            SelectedModel = "image-model",
        };
        var completionCount = 0;
        viewModel.GenerationSucceeded += (_, _) => completionCount++;

        await Assert.IsAssignableFrom<IAsyncRelayCommand>(viewModel.GenerateImageCommand).ExecuteAsync(null);

        Assert.True(viewModel.HasError);
        Assert.Contains("did not return generated media", viewModel.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(viewModel.IsGenerating);
        Assert.Equal(0, completionCount);
        Assert.Equal(0, events.GeneratedImageCount);
    }

    [Fact]
    public async Task ClosingSourcePickerDiscardsAResultAlreadyInFlight()
    {
        var library = new DelayedImageLibrary();
        var viewModel = new NewImageDialogViewModel(new TestSettings(), new EmptyImageService(), new RecordingEventAggregator(),
            new EmptyModelService(), new NullLogger(), library);
        using var lifetime = new CancellationTokenSource();

        var loading = viewModel.LoadSourceImagesAsync(lifetime.Token);
        Assert.Equal(lifetime.Token, library.Token);
        await lifetime.CancelAsync();
        library.Page.SetResult(new() { Items = [new() { Id = "previous", Type = "image" }] });
        await loading;

        Assert.Empty(viewModel.SourceImages);
        Assert.False(viewModel.HasError);
    }

    private sealed class DelayedImageLibrary : IMediaService
    {
        public TaskCompletionSource<MediaListResponseDto> Page { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }

        public Task<MediaListResponseDto> ListAsync(MediaListQuery query, CancellationToken cancellationToken)
        {
            Token = cancellationToken;
            return Page.Task;
        }

        public Task<MediaDto> GetAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<MediaDto> RemoveFromLibraryAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class EmptyGenerationService : IImageGenerationService
    {
        public Task<GenerateImageResponse?> GenerateImagesAsync(ImageGenerationRequest imageRequest, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return GenerateImagesAsync(imageRequest);
        }

        public Task<GenerateImageResponse?> GenerateImagesAsync(ImageGenerationRequest imageRequest) =>
            Task.FromResult<GenerateImageResponse?>(null);
    }

    private sealed class EmptyImageService : IImageService
    {
        public ImageGenerationRequest? Request { get; private set; }
        public Task<ImageGenerationResponse?> GenerateImagesAsync(ImageGenerationRequest imageRequest, CancellationToken cancellationToken)
        {
            Request = imageRequest;
            return Task.FromResult<ImageGenerationResponse?>(null);
        }
        public Task<ImageGenerationResponse?> GenerateImagesAsync(PromptDto imagePrompt, string model) =>
            Task.FromResult<ImageGenerationResponse?>(null);
    }

    private sealed class EmptyModelService : IModelService
    {
        public Task<ModelApiResponse> GetModelCatalogAsync() => throw new NotSupportedException();
        public Task<List<ModelInfo>> GetModelsAsync() => throw new NotSupportedException();
        public Task<List<ModelInfo>> GetImageModelsAsync() => Task.FromResult<List<ModelInfo>>([]);
    }

    private sealed class TestSettings : IUserSettingsService
    {
        private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

        public event EventHandler<string>? SettingChanged;

        public void Set<T>(string settingKey, T value)
        {
            _values[settingKey] = value;
            SettingChanged?.Invoke(this, settingKey);
        }

        public T? Get<T>(string settingKey) =>
            _values.TryGetValue(settingKey, out var value) && value is T typed ? typed : default;

        public T Get<T>(string settingKey, T defaultOverride) => Get<T>(settingKey) ?? defaultOverride;
        public T? GetAndDeserialize<T>(string settingKey, JsonSerializerSettings jsonSerializerSettings) => default;
        public void SetAndSerialize<T>(string settingKey, T value, JsonSerializerSettings jsonSerializerSettings) =>
            Set(settingKey, value);
    }

    private sealed class RecordingEventAggregator : IEventAggregator
    {
        public int GeneratedImageCount { get; private set; }

        public event EventHandler<MessageReceivedEvent>? ChatMessageReceived;
        public event EventHandler<AssistantCreatedEvent>? AssistantCreated;
        public event EventHandler<NotificationRaisedEvent>? NotificationRaised;
        public event EventHandler<ChatUpdatedEvent>? ChatUpdated;
        public event EventHandler<ConversationDeletedEvent>? ConversationDeleted;
        public event EventHandler<ImageGeneratedEvent>? ImageGenerated;
        public event EventHandler<LogoutRequestedEvent>? LogoutRequested;
        public event EventHandler<OAuthCallbackReceivedEvent>? OAuthCallbackReceived;

        public void PublishMessageReceived(MessageReceivedEvent message) => ChatMessageReceived?.Invoke(this, message);
        public void PublishNewAssistantCreated(AssistantCreatedEvent assistantCreatedEvent) => AssistantCreated?.Invoke(this, assistantCreatedEvent);
        public void PublishNotificationRaised(NotificationRaisedEvent notificationRaisedEvent) => NotificationRaised?.Invoke(this, notificationRaisedEvent);
        public void PublishChatUpdated(ChatUpdatedEvent chatUpdatedEvent) => ChatUpdated?.Invoke(this, chatUpdatedEvent);
        public void PublishConversationDeleted(ConversationDeletedEvent conversationDeletedEvent) => ConversationDeleted?.Invoke(this, conversationDeletedEvent);
        public void PublishImageGenerated(ImageGeneratedEvent imageGeneratedEvent)
        {
            GeneratedImageCount++;
            ImageGenerated?.Invoke(this, imageGeneratedEvent);
        }
        public void PublishLogoutRequested(LogoutRequestedEvent logoutRequestedEvent) => LogoutRequested?.Invoke(this, logoutRequestedEvent);
        public void PublishOAuthCallbackReceived(OAuthCallbackReceivedEvent oauthCallbackReceivedEvent) => OAuthCallbackReceived?.Invoke(this, oauthCallbackReceivedEvent);
    }

    private sealed class NullLogger : ILoggerService
    {
        public List<string> Errors { get; } = [];
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) => Errors.Add(message);
        public void Error(Exception ex, string message) { }
        public void Fatal(string message) { }
        public void Fatal(Exception ex, string message) { }
    }
}
