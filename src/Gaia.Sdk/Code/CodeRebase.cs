using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

public sealed record CodeRebaseConflict(string Id, string Kind, string[] Paths);

public sealed record CodeRebaseChoice(string Id, string Side);

public sealed record CodeRebasePreview(
    string Head,
    string Base,
    string Target,
    [property: JsonRequired] int Commits,
    [property: JsonRequired] bool Ready,
    CodeRebaseConflict[] Conflicts)
{
    internal void Validate(CodeSession session, CodeRebasePreview? previous = null)
    {
        if (Head != session.CommitSha || string.IsNullOrWhiteSpace(Base) || string.IsNullOrWhiteSpace(Target) ||
            session.Review?.Base is { } expected && Base != expected ||
            previous != null && (Target != previous.Target || Base != previous.Base || Commits != previous.Commits))
            throw new JsonException("The source or task changed during the rebase preview.");

        if (Commits is < 1 or > 256 || Conflicts == null || Ready != (Conflicts.Length == 0) ||
            Conflicts.Any(item => item == null || string.IsNullOrWhiteSpace(item.Id) ||
                item.Kind is not ("text" or "binary" or "rename") ||
                item.Paths is not { Length: > 0 } || item.Paths.Any(string.IsNullOrWhiteSpace)) ||
            Conflicts.DistinctBy(item => item.Id).Count() != Conflicts.Length)
            throw new JsonException("Unexpected rebase conflicts.");
    }
}

public sealed partial class CodeSessionsClient
{
    private void RequireRebase(CodeCapabilities capabilities, CodeSession session)
    {
        RequireManagedReview(capabilities, session);
        if (!capabilities.CanRebase(session))
            throw new InvalidOperationException("Choose a clean, unpublished managed commit.");
    }

    public async Task<CodeRebasePreview> PreviewRebaseAsync(CodeCapabilities capabilities, CodeSession session,
        CancellationToken token = default)
    {
        RequireRebase(capabilities, session);
        var result = await ReadWorkspaceAsync<CodeRebasePreview>(HttpMethod.Get, Path(session.Id) + "/rebase", null, token);
        result.Validate(session);
        return result;
    }

    public async Task<CodeRebasePreview> ResolveRebaseAsync(CodeCapabilities capabilities, CodeSession session,
        Guid requestId, CodeRebasePreview preview, CodeRebaseChoice[] choices, CancellationToken token = default)
    {
        RequireRebase(capabilities, session);
        var payload = RebaseBody(session, requestId, preview, choices, apply: false);
        var result = await ReadWorkspaceAsync<CodeRebasePreview>(HttpMethod.Post, Path(session.Id) + "/rebase", payload, token);
        result.Validate(session, preview);
        return result;
    }

    public async Task<CodeSession> ApplyRebaseAsync(CodeCapabilities capabilities, CodeSession session,
        Guid requestId, CodeRebasePreview preview, CodeRebaseChoice[] choices, CancellationToken token = default)
    {
        RequireRebase(capabilities, session);
        var payload = RebaseBody(session, requestId, preview, choices, apply: true);
        var result = await ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/rebase", payload, session.Id, token);
        if (result.TargetId != session.TargetId || result.Version < session.Version)
            throw new JsonException("Unexpected rebase response.");

        return result;
    }

    private static object RebaseBody(CodeSession session, Guid requestId, CodeRebasePreview preview,
        CodeRebaseChoice[] choices, bool apply)
    {
        preview.Validate(session);
        if (requestId == Guid.Empty || apply != preview.Ready || preview.Target == preview.Base ||
            choices.Length > 256 ||
            choices.Any(choice => choice == null || string.IsNullOrWhiteSpace(choice.Id) ||
                choice.Side is not ("task" or "target")) ||
            choices.DistinctBy(choice => choice.Id).Count() != choices.Length ||
            preview.Conflicts.Any(conflict => !choices.Any(choice => choice.Id == conflict.Id)))
            throw new ArgumentException("Resolve every conflict and approve a ready preview before applying.");

        return new
        {
            preview.Head,
            preview.Base,
            preview.Target,
            session.Version,
            session.Review!.Revision,
            requestId,
            choices,
            apply
        };
    }
}
