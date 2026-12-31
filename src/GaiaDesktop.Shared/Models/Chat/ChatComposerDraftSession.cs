using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Models.Image;

namespace GaiaDesktop.Shared.Models.Chat;

/// <summary>Session-only drafts. Never serializes private images or delivery URLs to settings.</summary>
public sealed class ChatComposerDraftSession : IDisposable
{
    public sealed record VideoReview(string Source, string Mode, string Start, string End);

    public sealed record AudioReview(string Source, bool UseRange, string Start, string End);

    public sealed record Draft(string Text, IReadOnlyList<string> Uploads, IReadOnlyList<MessageContentItem> Images,
        PaintedSelection? Selection = null, IReadOnlyDictionary<string, ChatFileDetails>? Details = null,
        VideoReview? Review = null, AudioReview? Audio = null);

    private readonly Dictionary<string, string> _videoExecution = new(StringComparer.Ordinal);
    private readonly HashSet<string> _fastModels = new(StringComparer.Ordinal);

    private readonly Dictionary<string, Draft> _drafts = new(StringComparer.Ordinal);
    private readonly System.Threading.Lock _gate = new();
    private readonly IEventAggregator _events;
    private int _sessionVersion;

    internal int SessionVersion => Volatile.Read(ref _sessionVersion);

    public ChatComposerDraftSession(IEventAggregator events)
    {
        _events = events;
        _events.LogoutRequested += ClearOnLogout;
    }

    public event EventHandler<string>? ModelOptionsChanged;

    public bool UsesFastMode(string model)
    {
        lock (_gate) return _fastModels.Contains(model);
    }

    internal void ApplyModelOptions(int session, string model, bool? fastMode, string? execution)
    {
        lock (_gate)
        {
            // A settings request can finish after the user has switched accounts.
            if (session != _sessionVersion) return;

            if (fastMode == true) _fastModels.Add(model);
            if (fastMode == false) _fastModels.Remove(model);
            if (execution != null) _videoExecution[model] = execution;
        }

        // Keep other open chats using this model in sync.
        ModelOptionsChanged?.Invoke(this, model);
    }

    public string? GetVideoExecution(string model)
    {
        lock (_gate) return _videoExecution.GetValueOrDefault(model);
    }

    public void SetVideoExecution(string model, string execution) =>
        ApplyModelOptions(SessionVersion, model, null, execution);

    public void Save(string key, string text, IEnumerable<string> uploads, IEnumerable<MessageContentItem> images,
        PaintedSelection? selection = null, IReadOnlyDictionary<string, ChatFileDetails>? details = null,
        VideoReview? review = null, AudioReview? audio = null)
    {
        var paths = uploads.ToArray();
        var activeDetails = details == null ? null : paths.Distinct().ToDictionary(path => path, path => details.GetValueOrDefault(path));
        var draft = new Draft(text, paths, images.Select(image => new MessageContentItem
        {
            Type = "image", MediaId = image.MediaId,
            FileName = image.FileName, MimeType = image.MimeType, FileSize = image.FileSize,
        }).ToArray(), selection, activeDetails, review, audio);
        lock (_gate)
        {
            if (string.IsNullOrEmpty(text) && draft.Uploads.Count == 0 && draft.Images.Count == 0) _drafts.Remove(key);
            else _drafts[key] = draft;
        }
    }

    public Draft? Take(string key)
    {
        lock (_gate) return _drafts.Remove(key, out var draft) ? draft : null;
    }

    public void RemoveAcceptedSelection(string key, string message, IReadOnlyList<string> uploads,
        IReadOnlyList<MessageContentItem> images, PaintedSelection? selection)
    {
        lock (_gate)
        {
            if (_drafts.TryGetValue(key, out var draft) && ReferenceEquals(selection, draft.Selection)
                && message == draft.Text && draft.Uploads.SequenceEqual(uploads)
                && draft.Images.Select(i => i.MediaId).SequenceEqual(images.Select(i => i.MediaId)))
                _drafts.Remove(key);
        }
    }

    private void ClearOnLogout(object? sender, LogoutRequestedEvent args) => Clear();

    private void Clear()
    {
        lock (_gate)
        {
            _sessionVersion++;
            _drafts.Clear();
            _videoExecution.Clear();
            _fastModels.Clear();
        }
    }

    public void Dispose()
    {
        _events.LogoutRequested -= ClearOnLogout;
        Clear();
    }
}
