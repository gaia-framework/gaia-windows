using System.Globalization;
using System.Text.RegularExpressions;

namespace Gaia.Sdk.Activity;

public sealed partial class ActivityClient
{
    private const string Selections = "/me/context/selections";

    [GeneratedRegex(@"\Ahttps://github\.com/[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_-][A-Za-z0-9_.-]*/(?:pull/[1-9][0-9]*|releases/tag/[A-Za-z0-9][A-Za-z0-9.+_-]*)/?\z",
        RegexOptions.CultureInvariant, 100)]
    private static partial Regex GitHubTarget();

    /// <summary>Accept only a GitHub pull request or release. Never send a query, fragment or credentials.</summary>
    public static string? CanonicalGitHubLink(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048)
            return null;

        var path = value.Trim().Split(['?', '#'], 2)[0];
        return GitHubTarget().IsMatch(path) ? path.TrimEnd('/') : null;
    }

    public Task<ActivitySelection> SelectLinkAsync(ActivitySignal signal, string url, CancellationToken token = default)
    {
        var link = CanonicalGitHubLink(url) ?? throw new ArgumentException("Choose a GitHub PR or release.", nameof(url));
        return SelectAsync(signal, link, null, token);
    }

    public Task<ActivitySelection> SelectPlanAsync(ActivitySignal signal, AssignmentRevision plan, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return SelectAsync(signal, null, plan, token);
    }

    private Task<ActivitySelection> SelectAsync(ActivitySignal signal, string? url, AssignmentRevision? plan, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(signal.Sequence);
        return SendJsonAsync<ActivitySelection>(HttpMethod.Post, Selections, new
        {
            signal.DeviceSessionId, signal.Sequence, signal.ProjectId, signal.AssistantId, purpose = "plan",
            observedAt = signal.ObservedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            url, assignmentId = plan?.Id, revision = plan?.Revision
        }, token);
    }

    public Task<ActivityReference> ResolveAsync(ActivitySignal signal, Guid selectionId, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return SendJsonAsync<ActivityReference>(HttpMethod.Post, $"{Selections}/resolve", new
        {
            signal.DeviceSessionId, selectionId, signal.ProjectId, signal.AssistantId
        }, token);
    }

    public async Task<bool> ClearAsync(Guid deviceSessionId, Guid selectionId, CancellationToken token = default) =>
        (await SendJsonAsync<SelectionCleared>(HttpMethod.Post, $"{Selections}/clear", new { deviceSessionId, selectionId }, token)).Cleared;

    private sealed record SelectionCleared(bool Cleared);
}
