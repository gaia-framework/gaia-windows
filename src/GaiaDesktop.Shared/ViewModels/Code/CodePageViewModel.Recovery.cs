using Gaia.Sdk.Code;

namespace GaiaDesktop.Shared.ViewModels.Code;

public sealed record CodeTaskResults(CodeSessionChoice[] Current, CodeSessionChoice[] Archived)
{
    public CodeSessionChoice[] Attention { get; } = Current.Where(row => row.NeedsAttention).ToArray();

    public CodeSessionChoice[] Active { get; } = Current.Where(row => row.Session.InProgress).ToArray();

    public CodeSessionChoice[] Review { get; } = Current.Where(row => row.Session.State == "review").ToArray();

    public static CodeTaskResults Create(CodeSessionChoice[] choices) =>
        new(choices.Where(row => !row.Archived).ToArray(), choices.Where(row => row.Archived).ToArray());
}

public sealed partial class CodePageViewModel
{
    private CodeAssignment? Assignment => Projects?.Items.FirstOrDefault(item => item.SessionId == Detail?.Id);

    public bool Acknowledged => Detail?.Acknowledged(Assignment) == true;

    public bool Archived => Access?.Archive == true && Detail?.Archived(Assignment) == true;

    public bool CanArchive => Access?.Archive == true && Projects != null && Detail is { InProgress: false };

    public bool CanAcknowledge => Projects != null && Access.CanAcknowledge(Detail);

    public bool CanRetryCheck => Access.CanRetryCheck(Detail) && WorkspaceNotice == null && !Busy && owner == Scope;

    public Task<bool> OrganizeAsync(CodeSession selected, bool archive, CancellationToken token)
    {
        if (Busy || owner != Scope || selected != Detail || Projects is not { } projects ||
            (archive ? !CanArchive : !CanAcknowledge)) return Task.FromResult(false);

        var enabled = archive ? !Archived : !Acknowledged;
        return ExecuteAsync(async () =>
        {
            var updated = archive
                ? await client.ArchiveSessionAsync(projects.Version, selected, enabled, token)
                : await client.AcknowledgeFailureAsync(Access!, projects, selected, enabled, token);
            return () => Projects = updated;
        }, token, refreshOnConflict: true);
    }

    public async Task<bool> RetryCheckAsync(CodeSession selected, CancellationToken token)
    {
        if (Detail != selected || !CanRetryCheck) return false;
        if (LocalReview && !await VerifyWorkspaceAsync(token)) return false;
        if (Detail != selected || !CanRetryCheck) return false;

        return await SubmitAsync(new(selected.Id, selected.Version, null, null, false, "retryCheck",
            selected.Review?.Revision, FailureId: selected.Failure?.Id), token);
    }
}
