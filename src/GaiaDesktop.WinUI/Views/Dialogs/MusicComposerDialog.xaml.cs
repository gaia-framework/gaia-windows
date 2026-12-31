using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.ViewModels.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Pickers;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class MusicComposerDialog : ContentDialog, IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IEventAggregator _events = App.Current.ServiceHost.Services.GetRequiredService<IEventAggregator>();
    private readonly IMediaService _media = App.Current.ServiceHost.Services.GetRequiredService<IMediaService>();
    private readonly MediaCreationClient _client = App.Current.ServiceHost.Services.GetRequiredService<MediaCreationClient>();
    private readonly MusicRenderService _renders = App.Current.ServiceHost.Services.GetRequiredService<MusicRenderService>();
    private readonly List<MediaDto> _tracks = [];
    private readonly IReadOnlyList<MusicModel> _models;
    private readonly MusicComposer _composer;
    private MediaSource? _preview;
    private MediaSource? _sourceAudio;
    private int _sourceRevision;
    private MediaDto? _initialTrack;
    private MediaDto? _saved;
    private string? _cursor;
    private bool _loading;
    private bool _listed;
    private bool _closed;

    public MusicComposerDialog(IReadOnlyList<MusicModel> models, MediaDto? edit = null)
    {
        _models = models;
        _initialTrack = edit;
        _composer = new MusicComposer(models[0]);
        InitializeComponent();
        _events.LogoutRequested += Logout;
    }

    private void DialogLoaded(object sender, RoutedEventArgs args)
    {
        Prompt.MaxLength = MusicComposer.PromptLimit;
        Model.ItemsSource = _models;
        Model.SelectedItem = _models.FirstOrDefault(m => m.Id == _initialTrack?.GenerationModel) ?? _models[0];
    }

    private void SelectorsResized(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 300;
        Grid.SetColumnSpan(Model, compact ? 2 : 1);
        Grid.SetColumn(Format, compact ? 0 : 1);
        Grid.SetColumnSpan(Format, compact ? 2 : 1);
        Grid.SetRow(Format, compact ? 1 : 0);
        Selectors.RowSpacing = compact ? 10 : 0;
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void ModelChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Model.SelectedItem is not MusicModel model) return;

        _composer.Model = model;
        Format.ItemsSource = model.Capabilities.Formats.Select(f => f.ToUpperInvariant()).ToList();
        Format.SelectedIndex = 0;
        var choices = _composer.Choices;
        Mode.Visibility = Show(choices.Count > 1);
        Mode.ItemsSource = choices;
        var edit = _initialTrack != null && model.Id == _initialTrack.GenerationModel && model.Capabilities.Editing;
        Mode.SelectedItem = edit ? choices.First(item => item.Task == MusicTask.Edit) : choices[0];
    }

    private void FormatChanged(object sender, SelectionChangedEventArgs args)
    {
        _composer.Format = (Format.SelectedItem as string)?.ToLowerInvariant() ?? "";
        UpdateGenerate();
    }

    private async void ModeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Mode.SelectedItem is not MusicChoice choice) return;

        ErrorBar.IsOpen = false;
        StopSourcePreview();
        _composer.Task = choice.Task;
        RefreshSources();
        var edit = choice.Task == MusicTask.Edit;
        var caps = _composer.Model.Capabilities;
        Title = edit ? "Edit music" : "Create music";
        PrimaryButtonText = edit ? "Create version" : "Generate music";
        Sources.Visibility = Show(choice.Task != MusicTask.Create);
        Library.Header = edit ? "Track to edit" : "Instrumental reference";
        Upload.Visibility = Show(_composer.CanUpload);
        SourceHint.Text = edit ? "Edits save as a new track. The original stays in your library."
            : $"Instrumental MP3 or WAV · {ReferenceLength(caps)} · up to {ChatMediaAttachment.DisplayBytes(caps.MaxReferenceBytes)}. "
                + "No vocals, speech or humming. Uploads stay in your library.";
        Prompt.Header = edit ? "Describe the changes" : "Prompt";
        Prompt.PlaceholderText = choice.Task switch
        {
            MusicTask.Edit => "Replace the lead from 0:15 to 0:30 with a violin. Keep the drums and vocals.",
            MusicTask.Reference => "Arrange this instrumental with new vocals and a bright acoustic chorus.",
            _ => "A one-minute instrumental with warm electric piano and brushed drums, ending on a soft chord.",
        };
        PromptHint.Text = choice.Task switch
        {
            MusicTask.Edit => "Give timestamps, extend the ending, change lyrics or replace an instrument.",
            MusicTask.Reference => "Ask for a new song inspired by the groove, or describe how to arrange the original.",
            _ => "Include style, duration, instruments and lyrics. For a track without vocals, ask for an instrumental.",
        };

        if (edit && _initialTrack != null)
        {
            PickTrack(_initialTrack);
            _initialTrack = null;
        }

        if (choice.Task != MusicTask.Create && !_listed) await LoadPageAsync();
    }

    private static string ReferenceLength(MusicCapabilities caps)
    {
        static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

        return $"{Clock(caps.MinReferenceSeconds)}–{Clock(caps.MaxReferenceSeconds)}";
    }

    private void PromptChanged(object sender, TextChangedEventArgs args)
    {
        _composer.Prompt = Prompt.Text;
        PromptCount.Visibility = Show(Prompt.Text.Length >= MusicComposer.PromptLimit - 500);
        PromptCount.Text = $"{Prompt.Text.Length:N0} / {MusicComposer.PromptLimit:N0}";
        UpdateGenerate();
    }

    private void SourceChanged(object sender, SelectionChangedEventArgs args)
    {
        StopSourcePreview();
        _composer.Source = Library.SelectedItem as MediaDto;
        Listen.Visibility = Show(_composer.Source != null);
        UpdateGenerate();
    }

    private void UpdateGenerate() =>
        IsPrimaryButtonEnabled = _saved != null || (Fields.IsEnabled && _composer.CanGenerate);

    private void RefreshSources()
    {
        var selected = _composer.Source;
        var choices = _tracks.Where(_composer.Accepts).ToList();
        Library.ItemsSource = choices;
        Library.SelectedItem = choices.Find(item => item.Id == selected?.Id);
        if (_loading)
            Library.PlaceholderText = "Loading tracks…";
        else if (choices.Count == 0)
            Library.PlaceholderText = "No matching tracks";
        else
            Library.PlaceholderText = "Choose from library…";
        Library.IsEnabled = choices.Count > 0;
        EmptySources.Visibility = Show(!_loading && _listed && choices.Count == 0 && _cursor == null);
        EmptySources.Text = _composer.Task == MusicTask.Edit
            ? "Create a new track with this model first, then return here to edit it."
            : "Upload an instrumental or choose New track to start with a prompt.";
        More.Visibility = Show(!_loading && (_cursor != null || !_listed));
        More.Content = _listed ? "Load more" : "Retry";
        UpdateGenerate();
    }

    private async void LoadMore(object sender, RoutedEventArgs args) => await LoadPageAsync();

    private async Task LoadPageAsync()
    {
        if (_loading || _closed) return;

        _loading = true;
        ErrorBar.IsOpen = false;
        RefreshSources();
        try
        {
            var page = await _media.ListAsync(new MediaListQuery { Type = "audio", Cursor = _cursor }, _lifetime.Token);
            if (_closed) return;

            _tracks.AddRange(page.Items.Where(item => _tracks.All(track => track.Id != item.Id)));
            _cursor = page.NextCursor;
            _listed = true;
        }
        catch (Exception)
        {
            if (!_closed && _composer.Task != MusicTask.Create) ReportError("Your saved tracks could not be loaded.");
        }
        finally
        {
            _loading = false;
            if (!_closed) RefreshSources();
        }
    }

    private void SetBusy(string? message)
    {
        var busy = message != null;
        Fields.IsEnabled = !busy;
        Activity.Visibility = Show(busy);
        Progress.IsIndeterminate = busy;
        Status.Text = message ?? "";
        if (busy)
        {
            StopSourcePreview();
            ErrorBar.IsOpen = false;
        }

        Scroller.ChangeView(null, 0, null, true);
        UpdateGenerate();
    }

    private void ReportError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
        Scroller.ChangeView(null, 0, null, true);
    }

    private async void UploadClicked(object sender, RoutedEventArgs args)
    {
        if (!_composer.CanUpload || !Fields.IsEnabled) return;

        SetBusy("Choose an instrumental MP3 or WAV…");
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".mp3");
            picker.FileTypeFilter.Add(".wav");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var file = await picker.PickSingleFileAsync();
            if (_closed || file == null) return;

            await UploadReferenceAsync(file);
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                ReportError(ex is InvalidDataException or Gaia.Sdk.Core.GaiaApiException
                    ? ex.Message : "Could not upload the instrumental. Check the file and your connection, then try again.");
            }
        }
        finally
        {
            if (!_closed) SetBusy(null);
        }
    }

    private async Task UploadReferenceAsync(Windows.Storage.StorageFile file)
    {
        var caps = _composer.Model.Capabilities;
        var mime = file.FileType.ToLowerInvariant() switch
        {
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            _ => throw new InvalidDataException("Choose an instrumental MP3 or WAV."),
        };

        var token = _lifetime.Token;
        var size = (await file.GetBasicPropertiesAsync()).Size;
        if (size == 0 || size > (ulong)caps.MaxReferenceBytes)
            throw new InvalidDataException($"Choose a nonempty recording up to {ChatMediaAttachment.DisplayBytes(caps.MaxReferenceBytes)}.");

        var properties = await file.Properties.GetMusicPropertiesAsync();
        if (!_composer.ValidDuration(properties.Duration.TotalSeconds))
            throw new InvalidDataException($"Choose a track between {caps.MinReferenceSeconds} and {caps.MaxReferenceSeconds} seconds.");

        using var stream = await file.OpenStreamForReadAsync();
        if (_closed) return;
        SetBusy("Uploading instrumental…");
        var progress = new Progress<MediaUploadProgress>(ReportUpload);
        var uploaded = await _client.UploadClipAsync(stream, file.Name, mime, caps.MaxReferenceBytes, caps.UploadPartBytes, progress, token);
        if (_closed) return;
        if (!_composer.Accepts(uploaded)) throw new InvalidDataException("This recording does not meet the reference requirements.");

        PickTrack(uploaded);
    }

    private void ReportUpload(MediaUploadProgress step)
    {
        if (_closed || Fields.IsEnabled) return;
        Status.Text = step.Stage switch
        {
            MediaUploadStage.Hashing => "Preparing instrumental…",
            MediaUploadStage.Finalizing => "Saving instrumental…",
            _ => $"Uploading instrumental… {step.ProcessedBytes * 100 / step.Size}%",
        };
    }

    private void RememberTrack(MediaDto track)
    {
        _tracks.RemoveAll(item => item.Id == track.Id);
        _tracks.Insert(0, track);
    }

    private void PickTrack(MediaDto track)
    {
        RememberTrack(track);
        _composer.Source = track;
        RefreshSources();
    }

    private async void Generate(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_saved != null) return;
        args.Cancel = true;
        if (!Fields.IsEnabled || !_composer.CanGenerate) return;

        SetBusy("Creating your track. You can keep browsing while it saves to your Media Library.");
        CloseButtonText = "Run in background";
        try
        {
            var track = await _renders.RenderAsync(_composer.Build(), () => _closed);
            if (_closed) return;

            DisplayTrack(track);
        }
        catch (Exception ex)
        {
            if (!_closed)
                ReportError(_saved != null ? "The track was saved. Open Details in the library to play it." : ex.Message);
        }
        finally
        {
            if (!_closed)
            {
                if (_saved == null) CloseButtonText = "Cancel";
                SetBusy(null);
            }
        }
    }

    private void DisplayTrack(MediaDto track)
    {
        _saved = track;
        RememberTrack(track);
        Fields.Visibility = Visibility.Collapsed;
        Result.Visibility = Visibility.Visible;
        Title = "Music details";
        PrimaryButtonText = "Done";
        CloseButtonText = "";
        Revise.Visibility = Show(track.IsEditableMusic && track.GenerationModel == _composer.Model.Id && _composer.Model.Capabilities.Editing);
        Details.Show(track);
        if (Uri.TryCreate(track.SignedUrl, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.UserInfo.Length == 0)
        {
            _preview = MediaSource.CreateFromUri(uri);
            Preview.Source = _preview;
        }
        else
        {
            ReportError("The track was saved. Open Details in the library to play it.");
        }
    }

    private void StartOver(object sender, RoutedEventArgs args) => ResetForm(false);

    private void EditTrack(object sender, RoutedEventArgs args) => ResetForm(true);

    private void ResetForm(bool edit)
    {
        var track = _saved;
        _saved = null;
        ErrorBar.IsOpen = false;
        StopPlayback();
        Fields.Visibility = Visibility.Visible;
        Result.Visibility = Visibility.Collapsed;
        Title = edit ? "Edit music" : "Create music";
        PrimaryButtonText = edit ? "Create version" : "Generate music";
        CloseButtonText = "Cancel";
        Prompt.Text = "";
        var task = edit ? MusicTask.Edit : MusicTask.Create;
        Mode.SelectedItem = Mode.Items.OfType<MusicChoice>().FirstOrDefault(item => item.Task == task);
        if (edit && track != null)
        {
            _composer.Source = track;
            RefreshSources();
        }

        UpdateGenerate();
        Prompt.Focus(FocusState.Programmatic);
    }

    private async void ListenClicked(object sender, RoutedEventArgs args)
    {
        if (_composer.Source is not { } track || !Fields.IsEnabled || _closed) return;

        if (SourcePlayer.Visibility == Visibility.Visible)
        {
            StopSourcePreview();
            return;
        }

        var revision = ++_sourceRevision;
        SourceError.Visibility = Visibility.Collapsed;
        ListenLabel.Text = "Loading…";
        Listen.IsEnabled = false;
        try
        {
            var item = await _media.GetAsync(track.Id, _lifetime.Token);
            if (_closed || revision != _sourceRevision) return;
            if (!item.IsAudio || !Uri.TryCreate(item.SignedUrl, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0)
                throw new InvalidDataException();

            _sourceAudio = MediaSource.CreateFromUri(uri);
            SourcePlayer.Visibility = Visibility.Visible;
            SourcePlayer.Source = _sourceAudio;
            SourcePlayer.MediaPlayer.MediaFailed += SourcePlaybackFailed;
            ListenLabel.Text = "Close preview";
            ListenIcon.Glyph = "\uE711";
            Listen.IsEnabled = true;
            SourcePlayer.StartBringIntoView();
        }
        catch (Exception)
        {
            if (!_closed && revision == _sourceRevision) ShowPreviewFailure();
        }
    }

    private void SourcePlaybackFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        var revision = _sourceRevision;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && revision == _sourceRevision) ShowPreviewFailure();
        });
    }

    private void ShowPreviewFailure()
    {
        StopSourcePreview();
        SourceError.Text = "This track couldn’t play. Try Preview again or choose another track.";
        SourceError.Visibility = Visibility.Visible;
    }

    private void StopSourcePreview()
    {
        _sourceRevision++;
        if (SourcePlayer.MediaPlayer is { } player)
        {
            player.MediaFailed -= SourcePlaybackFailed;
            player.Pause();
        }

        SourcePlayer.Source = null;
        SourcePlayer.Visibility = Visibility.Collapsed;
        _sourceAudio?.Dispose();
        _sourceAudio = null;
        SourceError.Visibility = Visibility.Collapsed;
        ListenLabel.Text = "Preview";
        ListenIcon.Glyph = "\uE768";
        Listen.IsEnabled = true;
    }

    private void StopPlayback()
    {
        Preview.MediaPlayer?.Pause();
        Preview.Source = null;
        _preview?.Dispose();
        _preview = null;
    }

    private void Logout(object? sender, LogoutRequestedEvent args) => DispatcherQueue.TryEnqueue(Hide);

    private void DialogClosed(ContentDialog sender, ContentDialogClosedEventArgs args) => Dispose();

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _events.LogoutRequested -= Logout;
        _lifetime.Cancel();
        _lifetime.Dispose();
        StopSourcePreview();
        StopPlayback();
    }
}
