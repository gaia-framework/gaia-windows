using Gaia.Sdk.Contracts.Dto.Chat;

namespace Gaia.Sdk.Runs;

public interface IRunsClient
{
    Task<ConversationInspection> GetConversationInspectionAsync(string conversationId, string? before = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Conversation inspection is unavailable.");

    Task<RunInspection> GetRunInspectionAsync(string runId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Run inspection is unavailable.");

    Task<RunEvaluationSample> GetRunEvaluationSampleAsync(string runId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Run samples are unavailable.");

    Task SubmitRunFeedbackAsync(string runId, RunFeedback feedback, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Run feedback is unavailable.");

    Task<RunExperienceConfig> GetRunExperienceConfigAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new RunExperienceConfig());

    Task ReportRunExperienceAsync(string platform, IReadOnlyList<RunExperienceSample> samples, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Run experience reporting is unavailable.");

    Task ReportRunExperienceBatchAsync(string platform, IReadOnlyList<RunExperienceSample> samples,
        IReadOnlyList<RunExperienceCoverage> coverage, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Run experience coverage is unavailable.");

    Task<IReadOnlyList<RunDto>> ListRunsAsync(string conversationId, int limit = 50, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RunDto>> ListRunsAsync(string conversationId, int limit, bool activeOnly, CancellationToken cancellationToken = default)
        => ListRunsAsync(conversationId, limit, cancellationToken);

    Task<IReadOnlyList<RunDto>> ListSubagentParentRunsAsync(string conversationId, int limit, CancellationToken cancellationToken = default)
        => ListRunsAsync(conversationId, limit, cancellationToken);

    Task<CreateRunResponseDto> CreateRunAsync(CreateRunRequestDto request, CancellationToken cancellationToken = default);

    Task<RunDto> GetRunAsync(string runId, CancellationToken cancellationToken = default);

    Task<RunResultResponseDto> GetRunResultAsync(string runId, CancellationToken cancellationToken = default);

    Task<RunRecoveryResponseDto> GetRunRecoveryAsync(string runId, CancellationToken cancellationToken = default);

    Task ApproveRunApprovalAsync(string runId, string approvalRequestId, CancellationToken cancellationToken = default);

    Task RejectRunApprovalAsync(string runId, string approvalRequestId, CancellationToken cancellationToken = default);

    Task AnswerVoiceClarificationAsync(
        VoiceClarificationContextDto context,
        string text,
        string commandId,
        CancellationToken cancellationToken = default) => throw new NotSupportedException("Voice clarification is unavailable.");

    Task<RunExecutionStatusDto> GetRunExecutionStatusAsync(string runId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Run execution status is unavailable.");

    Task<RunPolicyRevisionDto> ExtendExecutionPolicyAsync(string runId, RunPolicyExtensionDto extension, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Run execution policy changes are unavailable.");

    Task<System.Text.Json.JsonElement> ExtendSharedBudgetAsync(string runId, RunPolicyExtensionDto extension, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Run shared budget changes are unavailable.");

    Task ResumeInterruptedRunAsync(string runId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Run resume is unavailable.");

    Task CancelRunAsync(string runId, CancellationToken cancellationToken = default);

    IAsyncEnumerable<string> StreamRunEventBlocksAsync(string runId, int? afterSequence = null, CancellationToken cancellationToken = default);
}
