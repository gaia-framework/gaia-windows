using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Events;

namespace GaiaDesktop.Shared.Models.Chat;

/// <summary>Session-only drafts. Never serializes private images or delivery URLs to settings.</summary>
public sealed class ChatComposerDraftSession : IDisposable
{
    public sealed record Draft(string Text, IReadOnlyList<string> Uploads, IReadOnlyList<MessageContentItem> Images);
    private readonly Dictionary<string, Draft> _drafts = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly IEventAggregator _events;
    public ChatComposerDraftSession(IEventAggregator events)
    {
        _events = events;
        _events.LogoutRequested += ClearOnLogout;
    }
    public void Save(string key, string text, IEnumerable<string> uploads, IEnumerable<MessageContentItem> images)
    {
        var draft = new Draft(text, uploads.ToArray(), images.Take(4).Select(image => new MessageContentItem
        {
            Type = "image", MediaId = image.MediaId,
            FileName = image.FileName, MimeType = image.MimeType, FileSize = image.FileSize,
        }).ToArray());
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
    private void ClearOnLogout(object? sender, LogoutRequestedEvent args)
    {
        lock (_gate) _drafts.Clear();
    }
    public void Dispose()
    {
        _events.LogoutRequested -= ClearOnLogout;
        lock (_gate) _drafts.Clear();
    }
}
