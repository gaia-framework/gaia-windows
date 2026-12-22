namespace Gaia.Sdk.Runs;

public sealed partial class RunsClient
{
    public Task<ConversationInspection> GetConversationInspectionAsync(string conversationId, string? before = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        if (conversationId is "." or "..")
            throw new ArgumentException("Invalid conversation identifier.", nameof(conversationId));

        var path = "/runs/conversations/" + Uri.EscapeDataString(conversationId) + "/inspection";
        if (before != null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(before);
            path += "?before=" + Uri.EscapeDataString(before);
        }

        return SendScopedAsync<ConversationInspection>(HttpMethod.Get, path, null, cancellationToken);
    }

    public Task<RunInspection> GetRunInspectionAsync(string runId, CancellationToken cancellationToken = default)
        => SendScopedAsync<RunInspection>(HttpMethod.Get, RunPath(runId) + "/inspection", null, cancellationToken);

    public Task<RunEvaluationSample> GetRunEvaluationSampleAsync(string runId, CancellationToken cancellationToken = default)
        => SendScopedAsync<RunEvaluationSample>(HttpMethod.Get, RunPath(runId) + "/inspection/sample", null, cancellationToken);

    public async Task SubmitRunFeedbackAsync(string runId, RunFeedback feedback, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(feedback);

        if (feedback.Rating is not ("positive" or "negative") ||
            (feedback.Rating == "positive" && feedback.Reason != null) ||
            feedback.Reason is not (null or "incorrect" or "wrong_tool" or "incomplete" or "slow" or "instructions" or "other"))
            throw new ArgumentException("Unknown feedback rating or reason.", nameof(feedback));

        var result = await SendScopedAsync<Acknowledgment>(HttpMethod.Post, RunPath(runId) + "/feedback", feedback, cancellationToken);
        if (!result.Ok)
            throw new InvalidDataException("Feedback was not acknowledged.");
    }

    public Task<RunExperienceConfig> GetRunExperienceConfigAsync(CancellationToken cancellationToken = default)
        => SendScopedAsync<RunExperienceConfig>(HttpMethod.Get, "/runs/experience/config", null, cancellationToken);

    public Task ReportRunExperienceAsync(string platform, IReadOnlyList<RunExperienceSample> samples, CancellationToken cancellationToken = default)
        => ReportExperienceAsync(platform, samples, null, cancellationToken);

    public Task ReportRunExperienceBatchAsync(string platform, IReadOnlyList<RunExperienceSample> samples,
        IReadOnlyList<RunExperienceCoverage> coverage, CancellationToken cancellationToken = default)
        => ReportExperienceAsync(platform, samples, coverage ?? throw new ArgumentNullException(nameof(coverage)), cancellationToken);

    private async Task ReportExperienceAsync(string platform, IReadOnlyList<RunExperienceSample> samples,
        IReadOnlyList<RunExperienceCoverage>? coverage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (platform is not ("windows" or "web" or "ios" or "android"))
            throw new ArgumentException("Unknown platform.", nameof(platform));

        var batch = samples.Take(25).ToArray();
        var counts = coverage?.Take(22).ToArray() ?? [];
        if (batch.Length == 0 && counts.Length == 0)
            throw new ArgumentException("At least one sample or coverage count is required.", nameof(samples));

        if (batch.Length > 24 || batch.Any(sample => sample == null ||
            sample.DurationMs is < 0 or > 3_600_000 || !KnownStage(sample.Stage)))
            throw new ArgumentException("Expected up to 24 supported measurements in milliseconds.", nameof(samples));

        if (counts.Length > 21 || counts.Any(count => count == null || !KnownStage(count.Stage) ||
            count.Outcome is not ("started" or "discarded" or "dropped") || count.Count is < 1 or > 1_000_000) ||
            counts.DistinctBy(count => (count.Stage, count.Outcome)).Count() != counts.Length)
            throw new ArgumentException("Expected unique, bounded coverage counts.", nameof(coverage));

        // Empty coverage identifies opted-in samples whose start counts were sent in a previous batch.
        var body = new { platform, samples = batch, coverage = coverage == null ? null : counts };
        var result = await SendScopedAsync<Acknowledgment>(HttpMethod.Post, "/runs/experience", body, cancellationToken);
        if (!result.Ok)
            throw new InvalidDataException("Experience report was not acknowledged.");
    }

    private static bool KnownStage(string stage) => stage is "first_text" or "first_activity" or "approval_visible" or
        "approval_resume" or "caught_up" or "final_render" or "voice_playback";

    private static string RunPath(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        if (runId is "." or "..")
            throw new ArgumentException("Invalid run identifier.", nameof(runId));

        return "/runs/" + Uri.EscapeDataString(runId);
    }

    private sealed record Acknowledgment(bool Ok);
}
