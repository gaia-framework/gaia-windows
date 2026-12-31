using Gaia.Sdk.Authentication;
using Gaia.Sdk.Core;
using Gaia.Sdk.Protocol;
using Gaia.Sdk.Protocol.Models;
using Gaia.Sdk.Speech;
using GaiaDesktop.Services.Audio;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.Services.Audio;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class SpeechPage : Page, IDisposable
{
    private readonly GaiaProtocolClient _api = App.Current.ServiceHost.Services.GetRequiredService<GaiaProtocolClient>();
    private TranscriptionCapabilities? _capabilities;
    private CancellationTokenSource? _lifetime;
    private LiveSpeechSession? _live;
    private ContentDialog? _dialog;
    private bool _busy;
    private Transcript? _fileResult;
    private bool _savingTranscript;
    private string _liveStatus = "Disconnected";
    private static readonly JsonSerializerOptions ExportJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private SpeechTranscript _transcript = new();
    private string _sourceComplete = "", _sourcePartial = "", _targetComplete = "", _targetPartial = "";
    private static readonly string[] TranslationLanguages = ["en", "es", "fr", "de", "it", "pt", "zh", "hi", "id", "ja", "ko", "ru", "vi"];
    private sealed record LanguageChoice(string Code, string Name);
    private TranscriptionCapabilitiesProvidersItemModelsItem? Selected => Model.SelectedItem as TranscriptionCapabilitiesProvidersItemModelsItem;

    public SpeechPage() => InitializeComponent();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _lifetime = new();
        TargetLanguage.ItemsSource = TranslationLanguages
            .Select(code => new LanguageChoice(code, System.Globalization.CultureInfo.GetCultureInfo(code).EnglishName)).ToList();
        TargetLanguage.SelectedIndex = 0;
        await Run(async ct => { _capabilities = await _api.GetTranscriptionCapabilitiesAsync(ct); ShowMode(); });
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Dispose();

    public void Dispose()
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        _dialog?.Hide();
    }

    private async void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_lifetime is null || _busy) return;
        Notice.IsOpen = false;
        Transcript.Text = Mode.SelectedIndex switch
        {
            0 => _fileResult == null ? "" : SpeechTranscript.FormatFile(_fileResult),
            1 => string.Join(Environment.NewLine, _transcript.OrderedItems().Select(s => s.Text)),
            2 => _sourceComplete + _sourcePartial,
            _ => ""
        };
        ShowMode();
        if (Mode.SelectedIndex == 3) await Run(RefreshVoices);
    }

    private void ShowMode()
    {
        int mode = Mode.SelectedIndex;
        Model.Visibility = mode < 2 ? Visibility.Visible : Visibility.Collapsed;
        Model.ItemsSource = _capabilities?.Providers.Where(p => p.Configured).SelectMany(p => p.Models)
            .Where(m => m.Modes.Contains(mode == 1 ? "live" : "file")).ToList();
        Model.SelectedItem = Model.Items.Cast<TranscriptionCapabilitiesProvidersItemModelsItem>()
            .FirstOrDefault(m => m.Id == (mode == 1 ? _capabilities?.Defaults.Live : _capabilities?.Defaults.File))
            ?? Model.Items.FirstOrDefault();
        UpdateModel();
        TargetLanguage.Visibility = TranslatedText.Visibility = mode == 2 ? Visibility.Visible : Visibility.Collapsed;
        Voices.Visibility = mode == 3 ? Visibility.Visible : Visibility.Collapsed;
        Transcript.Visibility = Start.Visibility = mode == 3 ? Visibility.Collapsed : Visibility.Visible;
        DownloadTranscript.Visibility = mode < 2 ? Visibility.Visible : Visibility.Collapsed;
        ShowWordTimings();
        UpdateDownload();
        LayoutTranscripts();
        Start.Content = mode == 0 ? "Choose audio file" : "Start microphone";
        if (mode < 2 && Selected == null) Message("No configured model supports this activity.", false);
    }

    private void Results_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutTranscripts();
    private void LayoutTranscripts()
    {
        bool wide = Mode.SelectedIndex == 2 && Results.ActualWidth >= 520;
        TranslationColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Grid.SetColumn(TranslatedText, wide ? 1 : 0);
        Grid.SetRow(TranslatedText, wide ? 0 : 1);
    }

    private void ModelChanged(object sender, SelectionChangedEventArgs e) { if (_lifetime != null) UpdateModel(); }

    private void UpdateModel()
    {
        Turn.Visibility = Mode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        Turn.ItemsSource = Selected?.TurnDetections ?? ["manual"];
        Turn.SelectedIndex = 0;
        IncludeTimestamps.IsChecked = false;
        IncludeTimestamps.Content = Selected?.TimestampGranularity == "turn" ? "Include turn timestamps" : "Include word timestamps";
        IncludeTimestamps.Visibility = Mode.SelectedIndex == 0 && Selected?.Settings.Contains("timestamps") == true
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateOutputOptions();
        Start.IsEnabled = Mode.SelectedIndex >= 2 || Selected != null;
    }

    private void TimingOptionChanged(object sender, RoutedEventArgs e)
    {
        UpdateOutputOptions();
    }

    private void UpdateOutputOptions()
    {
        var canStream = Mode.SelectedIndex == 0 && Selected?.Modes.Contains("file-stream") == true;
        var timed = IncludeTimestamps.IsChecked ?? false;
        StreamFile.Visibility = canStream && !timed ? Visibility.Visible : Visibility.Collapsed;
        TimingOutputHint.Visibility = canStream && timed ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Message(string text, bool error)
    {
        Notice.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        Notice.Message = text;
        Notice.IsOpen = true;
    }

    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (_busy || _lifetime is null) return;
        var ct = _lifetime.Token;
        _busy = true;
        IncludeTimestamps.IsEnabled = StreamFile.IsEnabled = false;
        Mode.IsEnabled = Model.IsEnabled = Turn.IsEnabled = TargetLanguage.IsEnabled = Start.IsEnabled = Voices.IsHitTestVisible = false;
        Notice.IsOpen = false;
        try { await action(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Leaving the transcription page cancels the request.
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Message(ex.Message, true); }
        finally
        {
            _busy = false;
            IncludeTimestamps.IsEnabled = StreamFile.IsEnabled = true;
            Mode.IsEnabled = Model.IsEnabled = Turn.IsEnabled = TargetLanguage.IsEnabled = Voices.IsHitTestVisible = true;
            Start.IsEnabled = Mode.SelectedIndex >= 2 || Selected != null;
            Stop.Visibility = Commit.Visibility = Visibility.Collapsed;
        }
    }

    private static async Task<StorageFile?> PickAudio()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        return await picker.PickSingleFileAsync();
    }

    private static UploadFile Upload(StorageFile file) => new(file.Name, () =>
    {
        var content = new StreamContent(File.OpenRead(file.Path));
        if (MediaTypeHeaderValue.TryParse(file.ContentType, out var mime)) content.Headers.ContentType = mime;
        return content;
    });

    private async void Start_Click(object sender, RoutedEventArgs e) => await Run(ct =>
        Mode.SelectedIndex == 0 && Selected is { } model ? TranscribeFileAsync(model, ct) : RunMicrophoneAsync(ct));

    private async Task TranscribeFileAsync(TranscriptionCapabilitiesProvidersItemModelsItem model, CancellationToken ct)
    {
        var file = await PickAudio();
        if (file == null) return;
        if (model.MaxUploadBytes is { } max && (await file.GetBasicPropertiesAsync()).Size > max)
            throw new InvalidOperationException("This file exceeds the selected model’s upload limit.");
        var provider = _capabilities!.Providers.First(p => p.Models.Contains(model));
        var timestamps = model.Settings.Contains("timestamps") && (IncludeTimestamps.IsChecked ?? false);
        var options = new TranscriptionOptions(provider.Id, model.Id, Timestamps: timestamps ? true : null);
        _fileResult = null;
        ShowWordTimings();
        UpdateDownload();
        Transcript.Text = "";
        if (!timestamps && (StreamFile.IsChecked ?? false) && model.Modes.Contains("file-stream"))
        {
            await StreamTranscriptAsync(file, options, ct);
        }
        else SetFileResult(await _api.TranscribeAsync(Upload(file), options, ct));
    }

    private async Task StreamTranscriptAsync(StorageFile file, TranscriptionOptions options, CancellationToken ct)
    {
        await foreach (var update in _api.StreamTranscriptionAsync(Upload(file), options, ct))
        {
            if (update is TranscriptDelta delta)
            {
                var prior = _fileResult ?? new Transcript("", null, null, null);
                SetFileResult(prior with { Text = prior.Text + delta.Delta });
            }
            if (update is TranscriptSnapshot snapshot)
                SetFileResult(snapshot.Result);
            if (update is TranscriptCompleted completed)
                SetFileResult(completed.Result);
        }
    }

    private async Task RunMicrophoneAsync(CancellationToken ct)
    {
        bool translate = Mode.SelectedIndex == 2;
        var services = App.Current.ServiceHost.Services;
        Transcript.Text = "";
        if (translate)
            TranslatedText.Text = _sourceComplete = _sourcePartial = _targetComplete = _targetPartial = "";
        else
        {
            _transcript = new();
            _liveStatus = "Connecting";
        }
        UpdateDownload();
        using var session = new LiveSpeechSession(services.GetRequiredService<IGaiaEndpointProvider>(),
            services.GetRequiredService<IGaiaTokenProvider>(), services.GetRequiredService<WebSocketRenewalFactory>(),
            services.GetRequiredService<IAudioCommunicationsCapture>());
        _live = session;
        Stop.Visibility = Visibility.Visible;
        Message("Connecting microphone…", false);
        try
        {
            await session.RunAsync(translate, Selected?.Id ?? "", Turn.SelectedItem as string ?? "manual",
                (TargetLanguage.SelectedItem as LanguageChoice)?.Code ?? "en", OnSpeechEvent, ct);
        }
        finally
        {
            _live = null;
            if (!translate)
                _liveStatus = "Disconnected";
        }

        if (!ct.IsCancellationRequested)
            Message("Microphone stopped.", false);
    }

    private void OnSpeechEvent(JsonElement item)
    {
        string Field(string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        var type = Field("type");
        if (type is "transcription.configured" or "realtime.translation.configured")
        {
            ShowListening();
            return;
        }

        if (type is "transcription.partial" or "transcription.final" or "transcription.committed")
        {
            Transcript.Text = _transcript.Apply(item);
            if (type == "transcription.final") UpdateDownload();
        }
        else if (type.EndsWith("input_transcript.delta", StringComparison.Ordinal) || type.EndsWith("input_transcript.done", StringComparison.Ordinal))
            Transcript.Text = TranslationText(type, Field("delta"), Field("transcript"), ref _sourceComplete, ref _sourcePartial);
        else if (type.EndsWith("output_transcript.delta", StringComparison.Ordinal) || type.EndsWith("output_transcript.done", StringComparison.Ordinal))
            TranslatedText.Text = TranslationText(type, Field("delta"), Field("transcript"), ref _targetComplete, ref _targetPartial);
    }

    private void ShowListening()
    {
        if (Mode.SelectedIndex == 1)
            _liveStatus = "Listening";
        Message("Listening…", false);
        if (Mode.SelectedIndex == 1 && Turn.SelectedItem as string == "manual")
            Commit.Visibility = Visibility.Visible;
    }

    private static string TranslationText(string type, string delta, string transcript, ref string completed, ref string partial)
    {
        if (type.EndsWith(".delta", StringComparison.Ordinal)) partial += delta;
        else { completed += (transcript.Length > 0 ? transcript : partial) + Environment.NewLine; partial = ""; }
        return completed + partial;
    }

    private void SetFileResult(Transcript result)
    {
        _fileResult = result;
        ShowWordTimings();
        Transcript.Text = SpeechTranscript.FormatFile(result);
        UpdateDownload();
    }

    private void ShowWordTimings()
    {
        var rows = SpeechTranscript.WordTimings(Mode.SelectedIndex == 0 ? _fileResult : null);
        TimedWords.ItemsSource = rows;
        WordTimings.Visibility = rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (rows.Length == 0) WordTimings.IsExpanded = false;
    }

    private void UpdateDownload()
    {
        DownloadTranscript.IsEnabled = !_savingTranscript && Mode.SelectedIndex switch
        {
            0 => _fileResult != null && !string.IsNullOrWhiteSpace(Transcript.Text),
            1 => _transcript.OrderedItems().Any(s => s.Final && !string.IsNullOrWhiteSpace(s.Text)),
            _ => false
        };
    }

    private async void DownloadTranscript_Click(object sender, RoutedEventArgs args)
    {
        if (_savingTranscript || _lifetime == null) return;
        var ct = _lifetime.Token;
        _savingTranscript = true;
        UpdateDownload();
        try
        {
            // Snapshot before opening the picker. Incoming speech can continue while it is open.
            string text, json;
            if (Mode.SelectedIndex == 0 && _fileResult is { } result)
            {
                text = SpeechTranscript.FormatFile(result);
                json = JsonSerializer.Serialize(result, ExportJson);
            }
            else if (Mode.SelectedIndex == 1)
            {
                var items = _transcript.OrderedItems().ToArray();
                text = string.Join(Environment.NewLine, items.Where(s => s.Final && s.Text.Length > 0)
                    .Select(s => SpeechTranscript.FormatSegment(s.Text, s.Speaker, s.StartSeconds, s.EndSeconds)));
                json = JsonSerializer.Serialize(new { status = _liveStatus, items }, ExportJson);
            }
            else return;
            if (string.IsNullOrWhiteSpace(text)) return;

            var picker = new FileSavePicker { SuggestedFileName = "transcription" };
            picker.FileTypeChoices.Add("Plain text", [".txt"]);
            picker.FileTypeChoices.Add("JSON", [".json"]);
            picker.DefaultFileExtension = ".txt";
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var file = await picker.PickSaveFileAsync();
            if (file == null || ct.IsCancellationRequested) return;
            await FileIO.WriteTextAsync(file, file.FileType.Equals(".json", StringComparison.OrdinalIgnoreCase) ? json : text);
            if (!ct.IsCancellationRequested) Message($"Saved {file.Name}.", false);
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Message(ex.Message, true); }
        finally { _savingTranscript = false; UpdateDownload(); }
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        try { if (_live != null) await _live.StopAsync(); }
        catch (Exception ex) { if (_lifetime != null) Message(ex.Message, true); }
    }

    private async void Commit_Click(object sender, RoutedEventArgs e)
    {
        try { if (_live != null) await _live.CommitAsync(); }
        catch (Exception ex) { if (_lifetime != null) Message(ex.Message, true); }
    }

    private async void Voices_Click(object sender, RoutedEventArgs e) => await Run(RefreshVoices);

    private async Task RefreshVoices(CancellationToken ct)
    {
        var mine = await _api.ListOwnedSpeechVoicesAudioAliasAsync(ct);
        ct.ThrowIfCancellationRequested();
        VoiceList.Children.Clear();
        if (mine.Voices.Count == 0) VoiceList.Children.Add(new TextBlock { Text = "No personal voices yet." });
        foreach (var voice in mine.Voices)
        {
            var button = new Button { Content = $"Delete {voice.Name}" };
            button.Click += async (_, _) => await Run(async token =>
            {
                if (!await Confirm($"Delete {voice.Name}?", "Existing recordings will remain available.", "Delete")) return;
                await _api.DeleteOwnedSpeechVoiceAudioAliasAsync(voice.Id, token);
                await RefreshVoices(token);
            });
            VoiceList.Children.Add(button);
        }
        var capability = await _api.GetVoiceCloningCapabilitiesAudioAliasAsync(ct);
        Clone.IsEnabled = capability.Available;
        if (!capability.Available) Message(capability.Reason ?? "Voice cloning is unavailable on this server.", false);
    }

    private async Task<bool> Confirm(string title, string text, string accept)
    {
        _dialog = new ContentDialog { Title = title, Content = text, PrimaryButtonText = accept,
            CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
        try { return await _dialog.ShowAsync() == ContentDialogResult.Primary; }
        finally { _dialog = null; }
    }

    private async void Clone_Click(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (string.IsNullOrWhiteSpace(VoiceName.Text) || string.IsNullOrWhiteSpace(Description.Text))
            throw new InvalidOperationException("Enter a name and description for this voice.");
        var file = await PickAudio();
        if (file == null || !await Confirm("Create personal voice?", $"Send {file.Name} to the configured voice provider? Only use a voice you have permission to clone.", "Create voice")) return;
        await _api.CloneSpeechVoiceAudioAliasAsync(new()
        {
            Name = VoiceName.Text.Trim(),
            Description = Description.Text.Trim(),
            Files = new[] { Upload(file) }
        }, ct);
        Description.Text = VoiceName.Text = "";
        await RefreshVoices(ct);
    });
}
