using System.Globalization;
using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed record CodeVoice(string Id, string Label);

public sealed record CodeSpeechModel(string Provider, string Model, string Label, CodeVoice[] Voices,
    string? DefaultVoice = null, bool TextInput = false);

public sealed record CodeSpeechCatalog(CodeSpeechModel[] Tts, CodeSpeechModel[] Calls, string? Account = null);

public sealed record CodeSpeechSelection(string Provider, string Model, string Voice);

public sealed record CodeSpeechAudio(byte[] Audio, string MimeType, int Parts);

public sealed record CodeVoiceEvent(string Type, byte[]? Pcm = null, string? Id = null, string? Speaker = null,
    string? Text = null, bool Clip = false, string? Message = null, string? CallId = null, string? Kind = null,
    DateTimeOffset? At = null);

public sealed record CodeVoiceExchange(bool Ready, bool Closed, CodeVoiceEvent[] Events, string? SessionId = null);

public sealed record CodeVoiceTask(string TargetId, string Model, CodeReasoning Reasoning = default,
    CodePermissions? Permissions = null, string? ProjectId = null, string? ExpectedBase = null)
{
    public string? Delegation { get; init; }
    public string? AgentWorkspace { get; init; }
    public string? BranchName { get; init; }
    public CodeCheckoutOptions? Checkout { get; init; }
}

public sealed record CodeVoicePage(CodeVoiceMessage[] Messages, string? Before = null);

public sealed record CodeVoiceMessage(string Id, string Speaker, string Text, DateTimeOffset At, bool Clip = false,
    string? CallId = null, string? Kind = null);

/// <summary>Speech using a paired Code connection. This client never records audio or retries a call.</summary>
public sealed class CodeSpeechClient
{
    private sealed record Call(string Id);

    private sealed record Result(bool Closed);

    private readonly CodeSessionsClient api;

    internal CodeSpeechClient(CodeSessionsClient api) => this.api = api;

    public async Task<CodeSpeechCatalog> GetCatalogAsync(CancellationToken token = default)
    {
        var catalog = await api.ReadWorkspaceAsync<CodeSpeechCatalog>(HttpMethod.Get, "/code/speech", null, token);
        return catalog with { Tts = Available(catalog.Tts), Calls = Available(catalog.Calls) };
    }

    private static CodeSpeechModel[] Available(CodeSpeechModel[]? models) =>
        (models ?? []).Where(model => model != null && !string.IsNullOrWhiteSpace(model.Provider)
            && !string.IsNullOrWhiteSpace(model.Model) && !string.IsNullOrWhiteSpace(model.Label)
            && model.Voices is { Length: > 0 } && model.Voices.All(voice =>
                voice != null && !string.IsNullOrWhiteSpace(voice.Id) && !string.IsNullOrWhiteSpace(voice.Label)))
            .ToArray();

    public Task<CodeSpeechAudio> ReadAsync(string sessionId, int turn, CodeSpeechSelection choice, int part = 0,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentOutOfRangeException.ThrowIfNegative(turn);
        ArgumentOutOfRangeException.ThrowIfNegative(part);
        Validate(choice);
        return AudioAsync("/code/speech/read", new { sessionId, turn, choice.Provider, choice.Model, choice.Voice, part }, part, token);
    }

    /// <summary>Start a call that may delegate tasks under this session’s saved permissions.</summary>
    public Task<string> StartTaskCallAsync(string sessionId, CodeSpeechSelection choice, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        Validate(choice);
        return StartAsync(new { sessionId, choice.Provider, choice.Model, choice.Voice, @delegate = true }, token);
    }

    /// <summary>Configure a new task. The first accepted command supplies the task prompt.</summary>
    public Task<string> StartTaskCallAsync(CodeVoiceTask task, CodeSpeechSelection choice, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentException.ThrowIfNullOrWhiteSpace(task.TargetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(task.Model);
        Validate(choice);
        var newTask = new Dictionary<string, object?> { ["targetId"] = task.TargetId, ["model"] = task.Model };
        CodeSessionsClient.ApplyBranch(newTask, task.BranchName);
        task.Checkout?.Apply(newTask, task.TargetId, voice: true);
        CodeSessionsClient.ApplyDelegation(newTask, task.Delegation, task.AgentWorkspace);
        if (task.Reasoning.Level != null)
            task.Reasoning.Apply(newTask, task.Model);
        CodePermissions.Apply(newTask, false, task.Permissions);
        if (!string.IsNullOrWhiteSpace(task.ProjectId))
            newTask["projectId"] = task.ProjectId;
        if (task.ExpectedBase != null)
        {
            if (task.ExpectedBase.Length is not (40 or 64) || !task.ExpectedBase.All(char.IsAsciiHexDigitLower))
                throw new ArgumentException("Expected a full Git commit ID.", nameof(task));
            newTask["expectedBase"] = task.ExpectedBase;
        }

        return StartAsync(new { newTask, choice.Provider, choice.Model, choice.Voice, @delegate = true }, token);
    }

    private async Task<string> StartAsync(object body, CancellationToken token)
    {
        var result = await api.ReadWorkspaceAsync<Call>(HttpMethod.Post, "/code/voice/start", body, token);
        if (string.IsNullOrWhiteSpace(result.Id))
            throw new JsonException("Missing call ID.");

        return result.Id;
    }

    public async Task<CodeVoiceExchange> ExchangeAsync(string id, int sequence, byte[]? pcm = null, string? text = null,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        if (pcm != null && (pcm.Length is 0 or > 24000 || pcm.Length % 2 != 0 || text != null))
            throw new ArgumentException("Use one 24 kHz mono PCM16 frame up to 500 ms or a text message.");

        var body = new Dictionary<string, object> { ["id"] = id, ["sequence"] = sequence };
        if (pcm != null)
            body["pcm"] = pcm;
        if (!string.IsNullOrWhiteSpace(text))
            body["text"] = text;

        var exchange = await api.ReadWorkspaceAsync<CodeVoiceExchange>(HttpMethod.Post, "/code/voice/exchange", body, token);
        if (exchange.SessionId != null)
            _ = CodeSessionsClient.Path(exchange.SessionId);
        if (exchange.Events == null || exchange.Events.Any(item => item == null ||
            item.Type == "audio" && (item.Pcm == null || item.Pcm.Length % 2 != 0)))
            throw new JsonException("Invalid voice event.");

        return exchange;
    }

    public async Task StopAsync(string id, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var result = await api.ReadWorkspaceAsync<Result>(HttpMethod.Post, "/code/voice/stop", new { id }, token);
        if (!result.Closed)
            throw new JsonException("Call termination was not confirmed.");
    }

    public async Task<CodeVoiceMessage[]> GetHistoryAsync(string sessionId, CancellationToken token = default)
    {
        var history = await ReadHistoryAsync(sessionId, "", token);
        return history.Messages;
    }

    public async Task<CodeVoicePage> GetHistoryPageAsync(string sessionId, string? before = null,
        CancellationToken token = default)
    {
        const int pageSize = 80;
        var query = string.Create(CultureInfo.InvariantCulture, $"&limit={pageSize}");
        if (!string.IsNullOrEmpty(before))
            query += "&before=" + Uri.EscapeDataString(before);

        var page = await ReadHistoryAsync(sessionId, query, token);
        if (page.Messages.Length > pageSize ||
            page.Before != null && (string.IsNullOrWhiteSpace(page.Before) || page.Before == before))
            throw new JsonException("Unexpected voice history page or cursor.");

        return page;
    }

    private async Task<CodeVoicePage> ReadHistoryAsync(string sessionId, string query, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var history = await api.ReadWorkspaceAsync<CodeVoicePage>(HttpMethod.Get,
            "/code/voice/history?sessionId=" + Uri.EscapeDataString(sessionId) + query, null, token);
        if (history.Messages == null || history.Messages.Any(message =>
            message == null || string.IsNullOrWhiteSpace(message.Id) || message.Speaker is not ("user" or "assistant") ||
            message.At == default || message.Text == null))
            throw new JsonException("Unexpected voice transcript.");

        return history;
    }

    public Task<CodeSpeechAudio> ReplayAsync(string sessionId, string id, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return AudioAsync("/code/voice/replay", new { sessionId, id }, 0, token);
    }

    private async Task<CodeSpeechAudio> AudioAsync(string route, object body, int part, CancellationToken token)
    {
        var audio = await api.ReadWorkspaceAsync<CodeSpeechAudio>(HttpMethod.Post, route, body, token);
        if (audio.Audio is not { Length: > 0 } || audio.MimeType?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) != true ||
            audio.Parts <= part)
            throw new JsonException("Invalid audio response.");

        return audio;
    }

    private static void Validate(CodeSpeechSelection choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentException.ThrowIfNullOrWhiteSpace(choice.Provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(choice.Model);
        ArgumentException.ThrowIfNullOrWhiteSpace(choice.Voice);
    }
}
