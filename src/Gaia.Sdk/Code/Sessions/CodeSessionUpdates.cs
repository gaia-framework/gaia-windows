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

    /// <summary>Submit all replies, including explicit skips, in the order shown by this group.</summary>
    public Task<CodeSession> AnswerQuestionsAsync(CodeSession session, IReadOnlyList<CodeQuestionReply> replies,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(replies);
        var question = OpenQuestion(session);
        if (question.Items is not { Length: >= 2 and <= 5 } items || items.Length != replies.Count)
            throw new ArgumentException("Answer or skip every question in the group.", nameof(replies));

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var answers = new object[items.Length];
        for (int index = 0; index < items.Length; index++)
        {
            var reply = replies[index];
            if (reply == null || string.IsNullOrWhiteSpace(reply.Id) || reply.Id != items[index]?.Id || !seen.Add(reply.Id))
                throw new ArgumentException("Match each reply to its question in order.", nameof(replies));

            if (reply.Skip ? reply.Answer != null : string.IsNullOrWhiteSpace(reply.Answer) || reply.Answer.Length > 4000)
                throw new ArgumentException("Enter up to 4,000 characters or skip the question.", nameof(replies));

            answers[index] = reply.Skip
                ? new { id = reply.Id, skip = true }
                : new { id = reply.Id, answer = reply.Answer!.Trim() };
        }

        return SendAnswerAsync(session, question.Id, new { questionId = question.Id, answers }, cancellationToken);
    }

    private static CodePendingQuestion OpenQuestion(CodeSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not { State: "running" or "review", Question: { } question } ||
            string.IsNullOrWhiteSpace(question.Id))
            throw new ArgumentException("Choose an open question.", nameof(session));

        return question;
    }

    private Task<CodeSession> RespondAsync(CodeSession session, string? answer, CancellationToken token)
    {
        var question = OpenQuestion(session);
        if (question.Items != null)
            throw new ArgumentException("Submit all answers together for a question group.", nameof(session));

        object body = answer == null ? new { questionId = question.Id, skip = true } :
            new { questionId = question.Id, answer };
        return SendAnswerAsync(session, question.Id, body, token);
    }

    private async Task<CodeSession> SendAnswerAsync(CodeSession session, string questionId, object body, CancellationToken token)
    {
        var updated = await ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/answer", body, session.Id, token);
        if (updated.Version <= session.Version || updated.Question?.Id == questionId)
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
