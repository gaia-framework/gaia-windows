using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

public sealed record CodeExtension(string Id, string TargetId, string Name, string Image, string Command, string Revision)
{
    internal bool Valid => !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(TargetId) &&
        !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Image) &&
        !string.IsNullOrWhiteSpace(Command) && !string.IsNullOrWhiteSpace(Revision);
}

public sealed record CodeMergePreview(string Path, string Revision, string Base, string Ours, string Theirs,
    string Merged, [property: JsonRequired] int Conflicts, string MergeRevision)
{
    internal bool Valid => CodeConnection.Relative(Path) && !string.IsNullOrWhiteSpace(Revision) &&
        !string.IsNullOrWhiteSpace(MergeRevision) && Base != null && Ours != null && Theirs != null &&
        Merged != null && Conflicts >= 0;
}

public sealed partial class CodeSessionsClient
{
    private void RequireManagedReview(CodeCapabilities capabilities, CodeSession session)
    {
        if (!Paired || !capabilities.CanReview || !capabilities.CanUseTerminal(session) ||
            session.Version <= 0 || string.IsNullOrWhiteSpace(session.Review?.Revision))
            throw new InvalidOperationException("An interactive paired managed review is required.");
    }

    public async Task<CodeReview> RangeAsync(CodeCapabilities capabilities, CodeSession session,
        string from, string to, CancellationToken token = default)
    {
        RequireManagedReview(capabilities, session);
        var choices = session.GetSavedRevisions();
        if (!capabilities.Ranges || from == to || !choices.Contains(from) || !choices.Contains(to))
            throw new ArgumentException("Choose two different saved revisions.");
        var route = Path(session.Id) + "/diff?scope=range&from=" + Uri.EscapeDataString(from) +
            "&to=" + Uri.EscapeDataString(to);
        var result = await ReadWorkspaceAsync<CodeReview>(HttpMethod.Get, route, null, token);
        if (result.Base != from || result.Revision != to || result.Diff == null)
            throw new JsonException("Comparison does not match the selected revisions.");
        return result;
    }

    public async Task<CodeMergePreview> PreviewMergeAsync(CodeCapabilities capabilities, CodeSession session,
        CodeFile current, CancellationToken token = default)
    {
        RequireManagedReview(capabilities, session);
        if (!capabilities.MergePreview || !CodeConnection.Relative(current.Path))
            throw new ArgumentException("Choose a managed file to preview.");
        var result = await ReadWorkspaceAsync<CodeMergePreview>(HttpMethod.Get,
            Path(session.Id) + "/file?path=" + Uri.EscapeDataString(current.Path) + "&merge=target", null, token);
        if (!result.Valid || result.Path != current.Path || result.Revision != current.Revision || result.Ours != current.Content)
            throw new JsonException("The preview does not match the current file.");
        return result;
    }

    public async Task<CodeSession> SaveMergeAsync(CodeCapabilities capabilities, CodeSession session, Guid requestId,
        CodeMergePreview preview, string content, CancellationToken token = default)
    {
        RequireManagedReview(capabilities, session);
        ArgumentNullException.ThrowIfNull(content);
        if (!capabilities.MergePreview || requestId == Guid.Empty || !preview.Valid || content.Contains('\0'))
            throw new ArgumentException("Expected an approved merge preview and request ID.");
        var saved = await ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/file",
            new { requestId, session.Version, preview.Path, content, preview.Revision, preview.MergeRevision }, session.Id, token);
        if (saved.TargetId != session.TargetId || saved.Version < session.Version)
            throw new JsonException("Unexpected merge response.");
        return saved;
    }

    public async Task<CodeCommandResult> RunExtensionAsync(CodeCapabilities capabilities, CodeSession session,
        Guid requestId, CodeExtension extension, CancellationToken token = default)
    {
        RequireManagedReview(capabilities, session);
        if (requestId == Guid.Empty || !capabilities.AvailableExtensions(session).Contains(extension))
            throw new ArgumentException("Choose an approved extension for this target.");
        var result = await ReadWorkspaceAsync<CodeCommandResult>(HttpMethod.Post, Path(session.Id) + "/terminal",
            new { requestId, session.Version, extension.Command, extensionId = extension.Id, extensionRevision = extension.Revision }, token);
        if (result.Session == null || result.Session.Id != session.Id || result.Session.TargetId != session.TargetId ||
            result.Session.Version < session.Version || result.Output == null)
            throw new JsonException("Unexpected extension result.");
        return result;
    }
}
