using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Common;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Voice;

public sealed record VoiceInputImage(string MediaId, string Name);
/// <summary>One bounded call draft. Image transfer uses authenticated HTTP before the voice command.</summary>
public sealed class VoiceInputViewModel(IVoiceSessionDataService? data, IImageFileService? files, IWindowsClipboardService? clipboard = null) : ObservableObject, IDisposable
{
    private ILiveVoiceSession? session;
    private CancellationTokenSource? lifetime;
    private string? sessionId;
    private bool ready;
    private bool busy;
    private string text = "";
    private string error = "";

    public string Text
    {
        get => text;

        set
        {
            SetProperty(ref text, value);
            SendCommand.NotifyCanExecuteChanged();
        }
    }

    public string Error
    {
        get => error;
        private set => SetProperty(ref error, value);
    }

    public bool Busy
    {
        get => busy;

        private set
        {
            SetProperty(ref busy, value);
            RefreshCommands();
        }
    }

    public ObservableCollection<VoiceInputImage> Images { get; } = [];

    public bool HasImages => Images.Count > 0;

    private AsyncRelayCommand? attach;
    private AsyncRelayCommand? paste;
    private AsyncRelayCommand? send;
    private RelayCommand<VoiceInputImage>? remove;

    public IAsyncRelayCommand AttachCommand => attach ??= new AsyncRelayCommand(AttachAsync, () => ready && !Busy && data != null && files != null);

    public IAsyncRelayCommand PasteCommand => paste ??= new AsyncRelayCommand(PasteAsync, () => ready && !Busy && data != null && files != null && clipboard != null);

    public IAsyncRelayCommand SendCommand => send ??= new AsyncRelayCommand(async () =>
    {
        try
        {
            await SendAsync(Text, [], []);
        }
        catch
        { /* The draft and error remain visible. */
        }
    }, () => ready && !Busy && (!string.IsNullOrWhiteSpace(Text) || Images.Count > 0));

    public IRelayCommand<VoiceInputImage> RemoveCommand => remove ??= new RelayCommand<VoiceInputImage>(image =>
    {
        if (image != null)
        {
            Images.Remove(image);
            RefreshCommands();
        }
    }, image => image != null && !Busy);

    public void Bind(ILiveVoiceSession? current, string? id, bool isReady)
    {
        if (ReferenceEquals(current, session) && id == sessionId && ready == isReady)
            return;

        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = new CancellationTokenSource();

        if (!ReferenceEquals(current, session))
        {
            Text = "";
            Images.Clear();
            Error = "";
        }

        session = current;
        sessionId = id;
        ready = isReady;
        Busy = false;
        RefreshCommands();
    }

    private async Task AttachAsync()
    {
        if (files == null || data == null || sessionId == null)
            return;

        var token = lifetime!.Token;
        Busy = true;
        Error = "";

        try
        {
            var paths = (await files.ChooseImagesAsync()).ToArray();
            token.ThrowIfCancellationRequested();

            if (paths.Length + Images.Count > 4)
                throw new InvalidOperationException("Attach up to four images per message.");

            foreach (var path in paths)
            {
                var image = await UploadAsync(path, token);
                token.ThrowIfCancellationRequested();
                Images.Add(image);
                RefreshCommands();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Cancelling attachment selection leaves existing images intact.
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested)
                Error = exception.Message;
        }
        finally
        {
            if (!token.IsCancellationRequested)
                Busy = false;
        }
    }

    private async Task PasteAsync()
    {
        if (!ready || Busy || clipboard == null || files == null || data == null || sessionId == null)
            return;

        var token = lifetime!.Token;
        Busy = true;
        Error = "";

        try
        {
            if (Images.Count >= 4)
                throw new InvalidOperationException("Attach up to four images per message.");

            var bytes = await clipboard.GetImageFromClipboardAsPngAsync();
            token.ThrowIfCancellationRequested();

            if (bytes == null)
                return;

            if (bytes.Length == 0 || bytes.Length > 8 * 1024 * 1024)
                throw new InvalidOperationException("Use images up to 8 MiB.");

            var path = await files.SaveImageToTemporaryAsync(bytes);
            token.ThrowIfCancellationRequested();

            var image = await UploadAsync(path, token);
            token.ThrowIfCancellationRequested();
            Images.Add(image);
            RefreshCommands();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The caller cancelled the pending clipboard upload.
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested)
                Error = exception.Message;
        }
        finally
        {
            if (!token.IsCancellationRequested)
                Busy = false;
        }
    }

    public async Task SendAsync(string content, IReadOnlyList<string> paths, IReadOnlyList<string> mediaIds)
    {
        if (!ready || Busy || session == null || (string.IsNullOrWhiteSpace(content) && paths.Count + mediaIds.Count + Images.Count == 0))
            throw new InvalidOperationException("Voice input is not ready.");

        var current = session;
        var token = lifetime!.Token;
        Busy = true;
        Error = "";

        try
        {
            if (paths.Count + mediaIds.Count + Images.Count > 4)
                throw new InvalidOperationException("Attach up to four images per message.");

            var ids = Images.Select(image => image.MediaId).Concat(mediaIds).ToList();

            foreach (var path in paths)
            {
                ids.Add((await UploadAsync(path, token)).MediaId);
                token.ThrowIfCancellationRequested();
            }

            await current.SendInputAsync(content, ids, token);
            token.ThrowIfCancellationRequested();

            if (Text == content)
                Text = "";

            Images.Clear();
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested)
                Error = exception.Message;

            throw;
        }
        finally
        {
            if (!token.IsCancellationRequested)
                Busy = false;
        }
    }

    private async Task<VoiceInputImage> UploadAsync(string path, CancellationToken token)
    {
        if (data == null || files == null || sessionId == null)
            throw new InvalidOperationException("Image uploads are unavailable.");

        var id = sessionId;
        var dataUrl = await files.ConvertImageToDataUrl(path, 8 * 1024 * 1024, token);
        token.ThrowIfCancellationRequested();

        if (dataUrl.Length > 11_184_900)
            throw new InvalidOperationException("Use images up to 8 MiB.");

        return new(await data.UploadImageAsync(id, dataUrl, token), Path.GetFileName(path));
    }

    private void RefreshCommands()
    {
        OnPropertyChanged(nameof(HasImages));
        attach?.NotifyCanExecuteChanged();
        paste?.NotifyCanExecuteChanged();
        send?.NotifyCanExecuteChanged();
        remove?.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        session = null;
        Images.Clear();
    }
}
