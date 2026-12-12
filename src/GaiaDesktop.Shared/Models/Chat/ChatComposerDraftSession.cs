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
    private readonly object _gate = new();
    private readonly IEventAggregator _events;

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

    public void SetFastMode(string model, bool enabled)
    {
        lock (_gate)
        {
            if (enabled) _fastModels.Add(model);
            else _fastModels.Remove(model);
        }

        ModelOptionsChanged?.Invoke(this, model);
    }

    public string? GetVideoExecution(string model)
    {
        lock (_gate) return _videoExecution.GetValueOrDefault(model);
    }

    public void SetVideoExecution(string model, string execution)
    {
        lock (_gate) _videoExecution[model] = execution;

        // Other open chats using this model must display the same choice before the next send.
        ModelOptionsChanged?.Invoke(this, model);
    }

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
