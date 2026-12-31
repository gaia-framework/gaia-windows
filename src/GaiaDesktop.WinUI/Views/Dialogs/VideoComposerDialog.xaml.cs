using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.ViewModels.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class VideoComposerDialog : ContentDialog, IDisposable
{
    private const string FirstFrameRole = "firstFrame";
    private const string FramesMode = "frames";

    private readonly IEventAggregator _events = App.Current.ServiceHost.Services.GetRequiredService<IEventAggregator>();
    private readonly VideoComposer _composer = new();
    private readonly List<MediaDto> _library = [];
    private readonly CancellationTokenSource _open = new();
    private readonly MediaCreationClient _client = App.Current.ServiceHost.Services.GetRequiredService<MediaCreationClient>();
    private readonly IMediaService _media = App.Current.ServiceHost.Services.GetRequiredService<IMediaService>();
    private IReadOnlyList<VideoModel> _models = [];
    private CancellationTokenSource? _render;
    private string? _cursor;
    private bool _setting;
    private bool _closed;
    private Windows.Media.Core.MediaSource? _previewSource;

    public VideoComposerDialog()
    {
        InitializeComponent();
        _events.LogoutRequested += Logout;
        IsPrimaryButtonEnabled = false;
    }

    private async void DialogLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            SetStatus("Loading video models…");
            _models = await _client.ListVideoModelsAsync(_open.Token);
            if (_closed) return;
            Provider.ItemsSource = _models.Select(model => model.Provider).Distinct().ToList();
            Provider.SelectedIndex = 0;
            SetStatus(_models.Count == 0 ? "No video models are available." : "");
            UpdateGenerateState();
            await LoadPage();
        }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
    }

    private void SetStatus(string message)
    {
        Status.Text = message;
        Status.Visibility = Show(!string.IsNullOrWhiteSpace(message));
    }

    private void DialogClosed(ContentDialog sender, ContentDialogClosedEventArgs args) => Dispose();

    private void Logout(object? sender, LogoutRequestedEvent args) => DispatcherQueue.TryEnqueue(Hide);

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        Preview.MediaPlayer?.Pause();
        Preview.Source = null;
        _previewSource?.Dispose();
        _events.LogoutRequested -= Logout;
        _open.Cancel();
        _open.Dispose();
    }

    private void ProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        var models = _models.Where(m => m.Provider == Provider.SelectedItem as string).ToList();
        Model.ItemsSource = models;
        Model.SelectedItem = models.FirstOrDefault(m => m.Capabilities?.ReferenceImages ?? false) ?? models.FirstOrDefault();
    }

    private void ModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Model.SelectedItem is not VideoModel model) return;
        _composer.Model = model;
        var modes = new List<string>();
        if (_composer.Caps == null || _composer.Caps.TextToVideo || _composer.Caps.ReferenceImages)
            modes.Add("Generate from text or references");
        if (_composer.SingleFrame || _composer.Caps?.FirstLastFrames == true) modes.Add("Start/end frames");
        if (_composer.Caps?.VideoEditing == true) modes.Add("Edit video");
        if (_composer.Caps?.VideoExtension == true) modes.Add("Extend video");
        if (modes.Count == 0) modes.Add("Generate from text or references");
        var previousMode = Mode.SelectedItem as string;
        Mode.ItemsSource = modes;
        Mode.SelectedItem = previousMode != null && modes.Contains(previousMode) ? previousMode : modes[0];
        Mode.Visibility = Show(modes.Count > 1);
        var caps = model.Capabilities;
        Prompt.MaxLength = PromptLimit(model);
        Configure(Resolution, caps?.Resolutions, "480p");
        Configure(RenderMode, caps?.RenderModes, "quality");
        Audio.Visibility = Show(caps?.OutputAudio == true);
        SwitchMode();
    }

    private static int PromptLimit(VideoModel model) => model.Capabilities?.ReferenceLimits switch
    {
        { ClipLimitPerReference: false, StandaloneLastFrame: true } => 25000,
        { ClipLimitPerReference: false } => 20000,
        _ when model.Id.StartsWith("minimax/", StringComparison.Ordinal) => 7000,
        _ => 32000
    };

    private void ModeChanged(object sender, SelectionChangedEventArgs e) => SwitchMode();

    private void SwitchMode()
    {
        _composer.Mode = (Mode.SelectedItem as string) switch
        {
            "Start/end frames" => FramesMode, "Edit video" => "edit", "Extend video" => "extend", _ => "reference",
        };
        RefreshChoices();
        Configure(Ratio, _composer.OmitRatio ? null : _composer.Caps?.AspectRatios, "adaptive");
        Ratio.IsEnabled = !_composer.Adaptive;
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private static void Configure(ComboBox box, string[]? values, string preferred)
    {
        box.ItemsSource = values is { Length: > 0 } ? values.Prepend("Model default").ToList() : null;
        box.SelectedItem = values?.Contains(preferred) == true ? preferred : "Model default";
        box.Visibility = Show(values is { Length: > 0 });
    }

    private async Task LoadPage()
    {
        More.IsEnabled = false;
        try
        {
            var page = await _media.ListAsync(new() { Cursor = _cursor, Limit = 100 }, _open.Token);
            if (_closed) return;
            _library.AddRange(page.Items.Where(item => _library.All(existing => existing.Id != item.Id)));
            _cursor = page.NextCursor;
            RefreshChoices();
        }
        finally { if (!_closed) More.IsEnabled = true; }
    }

    private async void MoreClicked(object sender, RoutedEventArgs e)
    {
        try { await LoadPage(); }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
    }

    private void RefreshChoices()
    {
        _setting = true;
        try
        {
            var caps = _composer.Caps;
            var frames = _composer.Mode == FramesMode;
            Sources.Visibility = Show(_composer.References.Count > 0 || frames || caps?.ReferenceImages == true || _composer.Mode is "edit" or "extend");
            Library.ItemsSource = _library.Where(_composer.Accepts).ToList();
            Library.SelectedIndex = -1;
            More.Visibility = Show(_cursor != null);
            var imageAllowed = _composer.Accepts(new MediaDto { Id = Guid.NewGuid().ToString(), Type = "image" });
            Upload.IsEnabled = Paste.IsEnabled = imageAllowed;
            var limits = caps?.ReferenceLimits;
            if (frames)
                Limits.Text = (_composer.SingleFrame ? "Choose a single start frame." : "Choose a start or end frame.");
            else if (limits == null)
                Limits.Text = $"Up to {caps?.MaxReferences} references.";
            else
                Limits.Text = $"Up to {limits.MaxImages} images, {limits.MaxVideos} videos and {limits.MaxAudio} audio clips. Clip limit: {limits.MaxClipSeconds} seconds {(limits.ClipLimitPerReference ? "per clip" : "per media type combined")}.";
            var error = _composer.SelectionError();
            SelectionIssue.Text = error ?? "";
            SelectionIssue.Visibility = Show(error != null);
            Choices.Children.Clear();
            foreach (var reference in _composer.References.ToArray()) AddRow(reference);
            RefreshDurations(caps);
            OutputSettings.Visibility = Show(caps is not null && (caps.DurationControl || caps.OutputAudio || caps.AspectRatios.Length > 0
                || caps.Resolutions.Length > 0 || caps.RenderModes?.Length > 0));
        }
        finally { _setting = false; }
        UpdateGenerateState();
    }

    private void RefreshDurations(VideoCapabilities? caps)
    {
        var previous = (Duration.SelectedItem as DurationChoice)?.Seconds;
        var durations = _composer.Durations().ToList();
        int selected;
        if (previous.HasValue && durations.Contains(previous.Value))
            selected = previous.Value;
        else if (durations.Contains(-1))
            selected = -1;
        else
            selected = _composer.DurationRange?.Default ?? durations.FirstOrDefault();
        var choices = durations.Select(seconds => new DurationChoice(seconds)).ToList();
        Duration.ItemsSource = choices;
        Duration.SelectedItem = choices.Find(choice => choice.Seconds == selected);
        Duration.Visibility = Show(caps?.DurationControl == true);
        Duration.IsEnabled = !_composer.PreserveDuration;
    }

    private sealed record DurationChoice(int Seconds)
    {
        public override string ToString() => Seconds < 0 ? "Automatic" : $"{Seconds} seconds";
    }

    private void ModelFieldsResized(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 470;
        Grid.SetColumnSpan(Provider, compact ? 2 : 1);
        Grid.SetColumn(Model, compact ? 0 : 1);
        Grid.SetColumnSpan(Model, compact ? 2 : 1);
        Grid.SetRow(Model, compact ? 1 : 0);
        ModelFields.RowSpacing = compact ? 10 : 0;
    }

    private void PromptChanged(object sender, TextChangedEventArgs e) => UpdateGenerateState();

    private void UpdateGenerateState()
    {
        if (Result == null || Fields == null || Prompt == null) return;
        IsPrimaryButtonEnabled = Result.Visibility == Visibility.Visible || (Fields.IsEnabled && _render == null
            && _composer.Model != null && !string.IsNullOrWhiteSpace(Prompt.Text) && _composer.SelectionError() == null);
    }

    private void AddRow(ReferenceChoice reference)
    {
        var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 4, 0, 4) };
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var label = new TextBlock { Text = Common.Converters.LibraryCardTextConverter.DisplayTitle(reference.Media, reference.Media.Type),
            MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap };
        var content = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(label);
        Grid.SetColumn(content, 1);
        row.Children.Add(content);
        if (reference.Media.IsImage && Uri.TryCreate(reference.Media.SignedUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            row.Children.Add(new Image { Width = 64, Height = 54, Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill,
                Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(uri) });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (_composer.Mode == FramesMode || reference.Role != "reference")
        {
            string[] roles;
            if (_composer.Mode != FramesMode)
                roles = ["reference"];
            else if (_composer.SingleFrame)
                roles = [FirstFrameRole];
            else
                roles = [FirstFrameRole, "lastFrame"];
            var role = new ComboBox { ItemsSource = roles, SelectedItem = reference.Role, PlaceholderText = "Choose role" };
            role.SelectionChanged += (_, _) =>
            {
                var index = _composer.References.IndexOf(reference);
                if (index >= 0 && role.SelectedItem is string value)
                {
                    _composer.References[index] = reference with { Role = value };
                    RefreshChoices();
                }
            };
            actions.Children.Add(role);
        }
        var remove = new Button { Content = "Remove" };
        remove.Click += (_, _) => { _composer.References.Remove(reference); RefreshChoices(); };
        actions.Children.Add(remove);
        content.Children.Add(actions);
        Choices.Children.Add(row);
    }

    private void ReferenceChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!_setting && Library.SelectedItem is MediaDto media) Add(media);
    }

    private void Add(MediaDto media)
    {
        if (!_composer.Accepts(media)) throw new InvalidOperationException("The model's reference limit was reached.");
        string role;
        if (_composer.Mode != FramesMode)
            role = "reference";
        else if (_composer.References.Any(r => r.Role == FirstFrameRole))
            role = "lastFrame";
        else
            role = FirstFrameRole;
        _composer.References.Add(new(media, role));
        RefreshChoices();
    }

    private async void UploadClicked(object sender, RoutedEventArgs e) => await UploadReferences(false);
    private async void PasteClicked(object sender, RoutedEventArgs e) => await UploadReferences(true);

    private async Task UploadReferences(bool paste)
    {
        Fields.IsEnabled = IsPrimaryButtonEnabled = false;
        try
        {
            var slots = _composer.Remaining;
            if (_composer.Mode != FramesMode)
            {
                var limits = _composer.Caps?.ReferenceLimits;
                var used = limits == null ? 0 : _composer.References.Count(r => r.Media.IsImage);
                slots = Math.Min(slots, (limits?.MaxImages ?? slots) - used);
            }
            var entries = paste ? await LibraryImageUpload.PasteAsync() : await LibraryImageUpload.PickAsync();
            if (entries.Count > slots) throw new InvalidOperationException($"Choose up to {slots} more images.");
            foreach (var entry in entries)
            {
                var saved = await entry.UploadAsync(_client, _open.Token);
                if (_closed) return;
                _library.Insert(0, saved);
                Add(saved);
            }
        }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
        finally { if (!_closed) { Fields.IsEnabled = true; UpdateGenerateState(); } }
    }

    private void CreateAnother(object sender, RoutedEventArgs e)
    {
        Preview.MediaPlayer?.Pause();
        Preview.Source = null;
        _previewSource?.Dispose();
        _previewSource = null;
        Result.Visibility = Visibility.Collapsed;
        Fields.Visibility = Visibility.Visible;
        PrimaryButtonText = "Generate";
        UpdateGenerateState();
        SetStatus("");
    }

    private void CancelRender(object sender, RoutedEventArgs e) => _render?.Cancel();

    private async void Generate(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (Result.Visibility == Visibility.Visible) return;
        args.Cancel = true;
        if (_render != null) return;
        using var wait = new CancellationTokenSource();
        try
        {
            var request = _composer.Build(Prompt.Text, Ratio.SelectedItem as string, Resolution.SelectedItem as string,
                RenderMode.SelectedItem as string, (Duration.SelectedItem as DurationChoice)?.Seconds, Audio.IsChecked ?? false);
            _render = wait;
            Fields.IsEnabled = IsPrimaryButtonEnabled = false;
            Stop.Visibility = Visibility.Visible;
            CloseButtonText = "Continue in background";
            SetStatus("Generating video. You can close this dialog and browse while GAIA saves the result.");
            var renders = App.Current.ServiceHost.Services.GetRequiredService<VideoRenderService>();
            var result = await renders.RenderAsync(request, wait);
            if (_closed) return;
            _library.InsertRange(0, result.Media);
            SetStatus(_composer.Mode == "extend" && _composer.Caps?.ExtensionVideoOnly == true
                ? "Video saved. For one-direction extension, this clip contains only the new segment."
                : "Video saved to your Media Library.");
            Fields.Visibility = Visibility.Collapsed;
            Result.Visibility = Visibility.Visible;
            PrimaryButtonText = "Done";
            if (Uri.TryCreate(result.Media[0].SignedUrl, UriKind.Absolute, out var delivery) && delivery.Scheme is "https" or "http")
            {
                _previewSource = Windows.Media.Core.MediaSource.CreateFromUri(delivery);
                Preview.Source = _previewSource;
            }
            RefreshChoices();
        }
        catch (OperationCanceledException) { if (!_closed) SetStatus("Stopped waiting. The provider may still finish."); }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
        finally
        {
            _render = null;
            if (!_closed)
            {
                CloseButtonText = "Close";
                Stop.Visibility = Visibility.Collapsed;
                Fields.IsEnabled = true;
                UpdateGenerateState();
            }
        }
    }
}
