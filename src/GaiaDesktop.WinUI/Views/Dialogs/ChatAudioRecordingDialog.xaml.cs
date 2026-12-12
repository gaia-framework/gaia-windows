using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GaiaDesktop.Services.WinUI.Audio;
using GaiaDesktop.Shared.Services.Files;
using Gaia.Sdk.Contracts.Models.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class ChatAudioRecordingDialog : ContentDialog, IAsyncDisposable
{
    internal ModelInputLimits? InputLimits { get; init; }

    private TimeSpan Limit => ChatMediaAttachment.RecordingLimit(InputLimits);

    private readonly AudioRecorderService _recorder = new();
    private readonly MediaPlayer _player = new() { AutoPlay = false };
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Task _transition = Task.CompletedTask;
    private bool _recording;
    private bool _closed;
    private bool _disposed;
    private readonly CancellationTokenSource _lifetime = new();
    private Stream? _wave;
    private IRandomAccessStream? _previewStream;
    private MediaSource? _source;

    public ChatAudioRecordingDialog()
    {
        InitializeComponent();
        Playback.SetMediaPlayer(_player);
        _timer.Tick += Tick;
        Closed += (_, _) =>
        {
            _closed = true;
            _lifetime.Cancel();
            _timer.Stop();
            _player.Pause();
        };
    }

    private void Tick(object? sender, object args)
    {
        Elapsed.Text = $"{ChatMediaAttachment.Clock(_clock.Elapsed)} / {ChatMediaAttachment.Clock(Limit)}";
        // Allow one timer tick and time to close the device before reaching the cutoff.
        if (_clock.Elapsed.TotalSeconds >= Limit.TotalSeconds - 0.5 && _transition.IsCompleted)
            _transition = ChangeRecordingAsync();
    }

    private void RecordClicked(object sender, RoutedEventArgs args)
    {
        if (_transition.IsCompleted) _transition = ChangeRecordingAsync();
    }

    private async Task ChangeRecordingAsync()
    {
        Record.IsEnabled = IsPrimaryButtonEnabled = false;
        try
        {
            if (!_recording)
            {
                ReleasePreview();
                Elapsed.Visibility = Visibility.Collapsed;
                Status.Text = "Opening microphone…";
                await _recorder.RecordWavAsync(_lifetime.Token);
                _recording = true;
                if (_closed) return;
                _clock.Restart();
                _timer.Start();
                Elapsed.Text = "0:00";
                Elapsed.Visibility = Visibility.Visible;
                Status.Text = "Recording";
                Record.Content = "Stop recording";
            }
            else
            {
                _timer.Stop();
                _clock.Stop();
                _wave = await _recorder.StopRecordingAudio();
                _recording = false;
                if (_closed) return;
                if (_wave.Length <= 44 || _wave.Length > ChatMediaAttachment.MaximumWaveBytes(InputLimits)
                    || (_wave.Length - 1024) / 32000.0 > Limit.TotalSeconds)
                    throw new InvalidOperationException("Record a shorter, nonempty clip.");
                _previewStream = _wave.AsRandomAccessStream();
                _source = MediaSource.CreateFromStream(_previewStream, "audio/wav");
                _player.Source = _source;
                Playback.Visibility = Visibility.Visible;
                Elapsed.Text = ChatMediaAttachment.Clock(_clock.Elapsed);
                Status.Text = "Preview the recording or attach it to your message.";
                Record.Content = "Record again";
                IsPrimaryButtonEnabled = true;
            }
        }
        catch (Exception ex)
        {
            _timer.Stop();
            _recorder.Dispose();
            _recording = false;
            if (!_closed)
            {
                Elapsed.Visibility = Visibility.Collapsed;
                Status.Text = ex is InvalidOperationException ? ex.Message : "Could not record audio. Check microphone access in Windows Settings.";
                Record.Content = "Try again";
            }
        }
        finally
        {
            if (!_closed) Record.IsEnabled = true;
        }
    }

    private void ReleasePreview()
    {
        _player.Pause();
        _player.Source = null;
        _source?.Dispose();
        _source = null;
        _previewStream?.Dispose();
        _previewStream = null;
        _wave?.Dispose();
        _wave = null;
        Playback.Visibility = Visibility.Collapsed;
    }

    internal async Task<string?> CaptureAsync()
    {
        if (Limit.TotalSeconds <= 0.5)
            throw new InvalidOperationException("Remove an attachment to make room for the recording.");

        Status.Text = $"Record up to {ChatMediaAttachment.Clock(Limit)}. You can listen before attaching.";
        var result = await ShowAsync();
        await _transition;
        if (result != ContentDialogResult.Primary || _wave == null) return null;
        _player.Pause();
        var file = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("Recording.wav", CreationCollisionOption.GenerateUniqueName);
        try
        {
            using var output = await file.OpenStreamForWriteAsync();
            _wave.Position = 0;
            await _wave.CopyToAsync(output);
        }
        catch
        {
            await file.DeleteAsync();
            throw;
        }
        return $"ms-appdata:///temp/{Uri.EscapeDataString(file.Name)}";
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _lifetime.CancelAsync();
        _closed = true;
        _timer.Stop();
        _timer.Tick -= Tick;
        await _transition;
        if (_recording)
        {
            try
            {
                var discarded = await _recorder.StopRecordingAudio();
                await discarded.DisposeAsync();
            }
            catch (Exception)
            {
                // Capture may already have ended when the microphone disconnected.
            }
        }
        ReleasePreview();
        Playback.SetMediaPlayer(null);
        _player.Dispose();
        _recorder.Dispose();
        _lifetime.Dispose();
    }
}
