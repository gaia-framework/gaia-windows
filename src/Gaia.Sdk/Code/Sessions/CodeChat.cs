namespace Gaia.Sdk.Code;

/// <summary>The checkout a user explicitly chose on a chat follow-up.</summary>
public sealed record CodeRepositorySelection(string TargetId, string? BranchName = null,
    CodeCheckoutOptions? Checkout = null, string? ExpectedBase = null);

/// <summary>Model settings for starting a chat or attaching its first repository.</summary>
public readonly record struct CodeChatOptions(string? Model = null, CodeReasoning Reasoning = default);

public sealed partial class CodeSessionsClient
{
    public Task<CodeSession> StartChatAsync(CodeCapabilities access, Guid requestId, string prompt,
        CodeChatOptions options = default, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        if (!access.CanStartSession || !access.RepositoryOptional)
            throw new InvalidOperationException("This connection requires a repository.");

        var body = ChatBody(requestId, prompt, options);
        body["chatOnly"] = true;
        return ReadSessionAsync(HttpMethod.Post, Sessions, body, null, cancellationToken);
    }

    public Task<CodeSession> AttachRepositoryAsync(CodeCapabilities access, CodeSession session, Guid requestId,
        CodeRepositorySelection selection, string prompt, CodeChatOptions options = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selection);
        if (!access.CanAttachRepository(session) || session.Version <= 0)
            throw new InvalidOperationException("Only an idle chat can accept a repository.");

        var target = access.Targets?.FirstOrDefault(item => item.Id == selection.TargetId)
            ?? throw new ArgumentException("Choose an available repository.", nameof(selection));
        ValidateSelection(access, target, selection);

        var body = ChatBody(requestId, prompt, options);
        body["version"] = session.Version;
        body["targetId"] = target.Id;
        ApplyBranch(body, selection.BranchName);
        selection.Checkout?.Apply(body, target.Id);
        if (selection.ExpectedBase != null) body["expectedBase"] = selection.ExpectedBase;

        return ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/turns", body, session.Id, cancellationToken);
    }

    private static void ValidateSelection(CodeCapabilities access, CodeTarget target, CodeRepositorySelection choice)
    {
        if (choice.BranchName != null && !access.CustomBranches)
            throw new ArgumentException("This connection does not support task branch names.", nameof(choice));
        if (choice.ExpectedBase != null && (!target.Local || !CodeConnection.ValidBase(choice.ExpectedBase)))
            throw new ArgumentException("Expected the selected local commit.", nameof(choice));
        if (choice.Checkout?.AccessMode is { } mode && (target.AccessModes?.Contains(mode) != true ||
            mode == "full" && !target.Local))
            throw new ArgumentException("Choose a supported permission level.", nameof(choice));
        if (choice.Checkout?.AdditionalTargetIds is { } ids && (target.RelatedTargetIds == null ||
            ids.Except(target.RelatedTargetIds).Any()))
            throw new ArgumentException("Choose only related repositories.", nameof(choice));
    }

    private static Dictionary<string, object?> ChatBody(Guid key, string prompt, CodeChatOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var body = new Dictionary<string, object?> { ["requestId"] = key, ["prompt"] = prompt };
        if (options.Model is { } model)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(model);
            body["model"] = model;
        }

        options.Reasoning.Apply(body, options.Model);
        return body;
    }
}
