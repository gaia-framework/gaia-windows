using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed partial class CodeSessionsClient
{
    /// <summary>Fetch a displayed tool entry's captured patch or output on demand.</summary>
    public Task<CodeRunDetail> GetActivityDetailAsync(string sessionId, CodeRunEntry entry,
        CancellationToken cancellationToken = default)
    {
        if (entry is not { Kind: "tool", HasDetail: true } || !Guid.TryParseExact(entry.Id, "D", out var id))
            throw new ArgumentException("Choose a tool with captured details.", nameof(entry));

        return SendScopedAsync<CodeRunDetail>(HttpMethod.Get, $"{Path(sessionId)}/activity/{id:D}", null, cancellationToken);
    }

    /// <summary>Respond to a specific outstanding question. A finished session may start a follow-up.</summary>
    public Task<CodeSession> AnswerQuestionAsync(CodeSession session, string answer,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        if (answer.Length > 4000)
            throw new ArgumentException("Use at most 4,000 characters.", nameof(answer));

        return RespondAsync(session, answer.Trim(), cancellationToken);
    }

    public Task<CodeSession> SkipQuestionAsync(CodeSession session, CancellationToken cancellationToken = default)
        => RespondAsync(session, null, cancellationToken);

    private async Task<CodeSession> RespondAsync(CodeSession session, string? answer, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not { State: "running" or "review", Question: { } question } ||
            string.IsNullOrWhiteSpace(question.Id))
            throw new ArgumentException("Choose an open question.", nameof(session));

        object body = answer == null ? new { questionId = question.Id, skip = true } :
            new { questionId = question.Id, answer };
        var updated = await ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/answer", body, session.Id, token);
        if (updated.Version <= session.Version || updated.Question?.Id == question.Id)
            throw new JsonException("The question could not be confirmed. Refresh the session.");

        return updated;
    }

    public async Task<CodeSession> RenameSessionAsync(CodeSession session, string title,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        title = title.Trim();
        if (title.Length > 120 || title.Any(char.IsControl) || title.Contains('\u2028') || title.Contains('\u2029'))
            throw new ArgumentException("Use a single line of at most 120 characters.", nameof(title));

        var updated = await ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/rename",
            new { title, previousTitle = session.Title }, session.Id, cancellationToken);
        if (updated.Version < session.Version || updated.Title != title)
            throw new JsonException("The session name could not be confirmed. Refresh the session.");

        return updated;
    }
}
