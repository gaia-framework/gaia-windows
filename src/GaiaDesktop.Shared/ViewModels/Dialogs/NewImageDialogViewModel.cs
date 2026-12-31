using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Dto;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Models.Image;
using GaiaDesktop.Shared.Models.Image;
using GaiaDesktop.Shared.Models.Prompts;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Image;
using GaiaDesktop.Shared.Services.Models;

namespace GaiaDesktop.Shared.ViewModels.Dialogs
{
    public class NewImageDialogViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private const string CutoutAction = "cutout";
        private const string UpscaleAction = "upscale";

        private readonly IUserSettingsService _userSettingsService;
        private readonly IImageService _imageService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IModelService _modelService;
        private readonly ILoggerService _loggerService;

        private readonly GaiaDesktop.Shared.Services.Media.IMediaService? _library;
        private string? _cursor;
        private string? _operation;
        public ObservableCollection<Gaia.Sdk.Contracts.Dto.Media.MediaDto> SourceImages { get; } = [];
        private Gaia.Sdk.Contracts.Dto.Media.MediaDto? _sourceImage;
        public Gaia.Sdk.Contracts.Dto.Media.MediaDto? SourceImage
        {
            get => _sourceImage;
            set { if (SetProperty(ref _sourceImage, value)) OnPropertyChanged(nameof(CanSubmit)); }
        }
        public bool HasMoreSources => !string.IsNullOrEmpty(_cursor);
        public bool HasSourceOperations => Capabilities?.SourceOperations.Count > 0;
        public bool IsSourceOperation => Operation != null && Operation != "Generate";
        private string OperationTitle(string? value) => value switch
        {
            UpscaleAction => "Upscale a saved image",
            "layers" => "Separate raster layers",
            CutoutAction when SelectedModel.StartsWith("ideogram/", StringComparison.Ordinal) => "Remove background",
            CutoutAction => "Isolate a subject",
            _ => "Generate image",
        };
        public string PromptLabel => Operation switch
        {
            CutoutAction => "Subject to keep (optional)",
            "layers" => "Layer instructions (optional)",
            _ => "Prompt",
        };
        public bool ShowPrompt => Operation != UpscaleAction && !(Operation == CutoutAction && SelectedModel.StartsWith("ideogram/", StringComparison.Ordinal));
        public IReadOnlyList<string> Operations => [OperationTitle(null), .. (Capabilities?.SourceOperations ?? []).Select(OperationTitle).Distinct()];
        public string SelectedOperationTitle
        {
            get => OperationTitle(Operation);
            set => Operation = Capabilities?.SourceOperations.Find(op => OperationTitle(op) == value) ?? "Generate";
        }

        public string? Operation
        {
            get => _operation;
            set
            {
                if (!SetProperty(ref _operation, value)) return;
                SourceImage = null;
                OnPropertyChanged(nameof(CanSubmit));
                UpdateOptions();
            }
        }

        public async Task LoadSourceImagesAsync(CancellationToken cancellationToken = default)
        {
            if (_library == null || (SourceImages.Count > 0 && !HasMoreSources)) return;
            try
            {
                var page = await _library.ListAsync(new() { Type = "image", Limit = 100, Cursor = _cursor }, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var image in page.Items.Where(item => !SourceImages.Any(saved => saved.Id == item.Id)))
                    SourceImages.Add(image);
                _cursor = page.NextCursor;
                OnPropertyChanged(nameof(HasMoreSources));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The source picker is no longer waiting for this request.
            }
            catch (Exception)
            {
                ErrorMessage = "Could not load saved images.";
            }
        }

        private bool _isGenerating;
        private bool _isLoadingModels = true;
        public bool IsLoadingModels { get => _isLoadingModels; private set { SetProperty(ref _isLoadingModels, value); OnPropertyChanged(nameof(CanGenerate)); OnPropertyChanged(nameof(CanSubmit)); } }
        public bool CanSubmit => CanGenerate && (IsSourceOperation ? SourceImage != null : !string.IsNullOrWhiteSpace(Prompt));
        public bool CanGenerate => !IsGenerating && !IsLoadingModels && Models.Count > 0;
        private string _selectedModel = string.Empty;
        private string _prompt = string.Empty;
        private string? _errorMessage;

        private ObservableCollection<string> _models = [];
        public const string ServerDefault = "Server default";
        private List<Gaia.Sdk.Contracts.Models.Model.ModelInfo> _catalog = [];
        private CancellationTokenSource? _generationCancellation;
        private string? _quality, _background, _outputFormat, _size;
        private double _count = 1, _compression = 100;
        public double Count { get => _count; set => SetProperty(ref _count, value); }
        public string? Quality { get => _quality; set => SetProperty(ref _quality, value); }
        public string? Background { get => _background; set => SetProperty(ref _background, value); }
        public string? Size { get => _size; set => SetProperty(ref _size, value); }
        public string? OutputFormat { get => _outputFormat; set { SetProperty(ref _outputFormat, value); OnPropertyChanged(nameof(CanCompress)); } }
        public double Compression { get => _compression; set => SetProperty(ref _compression, value); }
        public ImageModelCapabilities? Capabilities => _catalog.FirstOrDefault(model => model.Id == SelectedModel)?.Capabilities;
        public IReadOnlyList<string> Qualities => Capabilities?.Qualities ?? [];
        public IReadOnlyList<string> Backgrounds => Capabilities?.Backgrounds ?? [];
        public IReadOnlyList<string> Formats => Capabilities?.OutputFormats ?? [];
        public IReadOnlyList<string> Sizes
        {
            get
            {
                if (Operation == UpscaleAction)
                {
                    if (Capabilities?.UpscaleSizes is { Count: > 0 } sizes)
                        return sizes;

                    return ["2048x2048", "4096x4096", "8192x8192"];
                }

                return Capabilities?.Sizes ?? [];
            }
        }
        public int MaximumCount => Math.Clamp(Capabilities?.MaxOutputImages ?? 1, 1, 4);
        public bool CanSetCount => !IsSourceOperation && MaximumCount > 1;
        public bool CanSetQuality => !IsSourceOperation && Qualities.Count > 0;
        public bool CanSetBackground => !IsSourceOperation && Backgrounds.Count > 0;
        public bool CanSetFormat => !IsSourceOperation && Formats.Count > 0;
        public bool CanSetSize => Operation == UpscaleAction || (!IsSourceOperation && (Sizes.Count > 0 || Capabilities?.CustomSize != null));
        public bool CanSetCustomSize => !IsSourceOperation && Capabilities?.CustomSize != null;
        public bool CanCompress => Capabilities?.OutputCompression == true && OutputFormat is "jpeg" or "webp";
        public void CancelGeneration() => _generationCancellation?.Cancel();

        private void UpdateOptions()
        {
            Quality = Background = OutputFormat = Size = null;
            Count = 1;
            if (Operation == UpscaleAction) Size = Sizes[0];
            foreach (var property in new[] { nameof(Qualities), nameof(Backgrounds), nameof(Formats), nameof(Sizes), nameof(MaximumCount), nameof(CanSetCount), nameof(CanSetQuality), nameof(CanSetBackground), nameof(CanSetFormat), nameof(CanSetSize), nameof(CanSetCustomSize), nameof(CanCompress), nameof(IsSourceOperation), nameof(HasSourceOperations), nameof(SelectedOperationTitle), nameof(PromptLabel), nameof(ShowPrompt) }) OnPropertyChanged(property);
        }

        public NewImageDialogViewModel(
            IUserSettingsService userSettingsService,
            IImageService imageService,
            IEventAggregator eventAggregator,
            IModelService modelService,
            ILoggerService loggerService, GaiaDesktop.Shared.Services.Media.IMediaService? library = null)
        {
            _library = library;
            _userSettingsService = userSettingsService;
            _imageService = imageService;
            _eventAggregator = eventAggregator;
            _modelService = modelService;
            _loggerService = loggerService;

            IsGenerating = false;

            Prompt = "";

            GenerateImageCommand = new AsyncRelayCommand(GenerateImageAsync);

            Models = new ObservableCollection<string>();
            SelectedModel = _userSettingsService.Get<string>(UserSettings.ImageModel) ?? string.Empty;
        }

        public ICommand GenerateImageCommand { get; set; }

        public event EventHandler? GenerationSucceeded;

        public string? ErrorMessage
        {
            get => _errorMessage;
            private set
            {
                if (SetProperty(ref _errorMessage, value))
                {
                    OnPropertyChanged(nameof(HasError));
                }
            }
        }

        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

        public bool IsGenerating
        {
            get => _isGenerating;
            set { SetProperty(ref _isGenerating, value); OnPropertyChanged(nameof(CanGenerate)); OnPropertyChanged(nameof(CanSubmit)); }
        }

        public string SelectedModel
        {
            get => _selectedModel;
            set
            {
                if (SetProperty(ref _selectedModel, value) && !string.IsNullOrWhiteSpace(value))
                {
                    _userSettingsService.Set(UserSettings.ImageModel, value == ServerDefault ? "" : value);
                    Operation = "Generate";
                    OnPropertyChanged(nameof(Operations));
                    UpdateOptions();
                }
            }
        }

        public string Prompt
        {
            get => _prompt;
            set { if (SetProperty(ref _prompt, value)) OnPropertyChanged(nameof(CanSubmit)); }
        }

        public ObservableCollection<string> Models
        {
            get => _models;
            set => SetProperty(ref _models, value);
        }

        public async Task LoadModels()
        {
            IsLoadingModels = true;
            var preferredModel = SelectedModel;
            try
            {
                _catalog = await _modelService.GetImageModelsAsync();
                Models = new ObservableCollection<string>(new[] { ServerDefault }.Concat(_catalog.Select(m => m.Id)));
                var selection = string.IsNullOrWhiteSpace(preferredModel) ? ServerDefault : preferredModel;
                if (!Models.Contains(selection)) Models.Add(selection); // Preserve an explicit but currently unavailable preference.
                SelectedModel = selection;
                OnPropertyChanged(nameof(SelectedModel)); // Reconcile selection after the ItemsSource replacement.
                OnPropertyChanged(nameof(Operations));
                UpdateOptions();
            }
            catch (Exception error)
            {
                _loggerService.Error($"Image model discovery failed. {ImageFailureDiagnostics.Describe(error)}");
                ErrorMessage = "Image model discovery failed. Retry opening this dialog.";
            }
            finally { IsLoadingModels = false; }
        }

        private async Task GenerateImageAsync()
        {
            ErrorMessage = null;

            if (!IsSourceOperation && string.IsNullOrWhiteSpace(Prompt))
            {
                ErrorMessage = "Enter a prompt describing the image you want to generate.";
                return;
            }

            if (string.IsNullOrWhiteSpace(SelectedModel))
            {
                ErrorMessage = "Choose an available image model before generating.";
                return;
            }

            if (IsSourceOperation && (SourceImage == null || Capabilities?.SourceOperations.Contains(Operation!) != true))
            {
                ErrorMessage = "Choose a saved source image for this operation.";
                return;
            }

            IsGenerating = true;

            var imagePromptDto = new PromptDto
            {
                Content = Prompt,
                PromptType = PromptType.ImageGeneration
            };

            try
            {
                using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(180));
                _generationCancellation = cancellation;
                var request = BuildImageRequest();
                if (!double.IsInteger(Count) || !double.IsInteger(Compression))
                {
                    ErrorMessage = "Image count and compression must be whole numbers.";
                    return;
                }
                ErrorMessage = ImageGenerationOptionsPolicy.Validate(request, Capabilities);
                if (HasError) return;
                var imageGenerationResponse = await _imageService.GenerateImagesAsync(request, cancellation.Token);
                if (imageGenerationResponse == null
                    || (imageGenerationResponse.Media.Count == 0 && !imageGenerationResponse.ImageUrls.Any()))
                {
                    ErrorMessage = "GAIA did not return generated media. Check the selected model and provider, then try again.";
                    return;
                }

                _eventAggregator.PublishImageGenerated(new ImageGeneratedEvent { 
                    ImageGenerationResponse = imageGenerationResponse,
                    PromptDto = imagePromptDto
                });
                GenerationSucceeded?.Invoke(this, EventArgs.Empty);
            }
            catch (OperationCanceledException)
            {
                ErrorMessage = "Image generation stopped. The provider outcome may be unconfirmed; no retry was made.";
            }
            catch (Exception error)
            {
                _loggerService.Error($"Failed to generate media from the image dialog. {ImageFailureDiagnostics.Describe(error)}");
                ErrorMessage = "Image generation failed. Check your connection and provider configuration, then try again.";
            }
            finally
            {
                _generationCancellation = null;
                IsGenerating = false;
            }
        }

        private ImageGenerationRequest BuildImageRequest() =>
            new()
            {
                Prompt = Operation switch
                {
                    UpscaleAction => "Upscale image",
                    _ when ShowPrompt => Prompt.Trim(),
                    _ => ""
                },
                Operation = IsSourceOperation ? Operation : null,
                SourceMediaId = IsSourceOperation ? SourceImage?.Id : null,
                Model = SelectedModel == ServerDefault ? "" : SelectedModel,
                Count = CanSetCount ? (int)Count : null, Size = string.IsNullOrWhiteSpace(Size) ? null : Size.Trim(),
                Quality = Quality, Background = Background, OutputFormat = OutputFormat,
                OutputCompression = CanCompress ? (int)Compression : null,
            };
    }
}
