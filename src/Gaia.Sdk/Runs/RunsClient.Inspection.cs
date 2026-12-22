namespace Gaia.Sdk.Runs;

public sealed partial class RunsClient
{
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

    public async Task ReportRunExperienceAsync(string platform, IReadOnlyList<RunExperienceSample> samples, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (platform is not ("windows" or "web" or "ios" or "android"))
            throw new ArgumentException("Unknown platform.", nameof(platform));

        var batch = samples.Take(25).ToArray();
        if (batch.Length is < 1 or > 24 || batch.Any(sample => sample is null ||
            sample.DurationMs is < 0 or > 3_600_000 ||
            sample.Stage is not ("first_text" or "first_activity" or "approval_visible" or "approval_resume" or
                "caught_up" or "final_render" or "voice_playback")))
            throw new ArgumentException("Expected 1–24 supported measurements in milliseconds.", nameof(samples));

        var result = await SendScopedAsync<Acknowledgment>(HttpMethod.Post, "/runs/experience", new { platform, samples = batch }, cancellationToken);
        if (!result.Ok)
            throw new InvalidDataException("Experience report was not acknowledged.");
    }

    private static string RunPath(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        if (runId is "." or "..")
            throw new ArgumentException("Invalid run identifier.", nameof(runId));

        return "/runs/" + Uri.EscapeDataString(runId);
    }

    private sealed record Acknowledgment(bool Ok);
}
