using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gaia.Sdk.Core;
using Gaia.Sdk.Protocol;
using Gaia.Sdk.Protocol.Models;

namespace Gaia.Sdk.Speech;

public sealed record TranscriptionOptions(string? Platform = null, string? Model = null, string? Prompt = null,
    string[]? Keywords = null, string[]? Languages = null, string? Mode = null, bool? Diarization = null, bool? Timestamps = null);

public sealed record TranscriptSegment(string Id, string Text, string? Speaker, double? StartSeconds, double? EndSeconds);
public sealed record TranscriptWord(string Text, string? Speaker, double? StartSeconds, double? EndSeconds);
public sealed record TranscriptLanguage(string Code);
public sealed record Transcript([property: JsonRequired] string Text, TranscriptSegment[]? Segments, TranscriptLanguage[]? Languages, TranscriptWord[]? Words);

public abstract record TranscriptEvent;
public sealed record TranscriptDelta(string Delta) : TranscriptEvent;
public sealed record TranscriptSnapshot(Transcript Result) : TranscriptEvent;
public sealed record TranscriptCompleted(Transcript Result) : TranscriptEvent;

public static class TranscriptionWorkflows
{
    public static async Task<Transcript> TranscribeAsync(this GaiaProtocolClient client, UploadFile file,
        TranscriptionOptions? options = null, CancellationToken cancellationToken = default)
    {
        using var response = await client.RecognizeSpeechAudioAliasAsync(Form(file, options, false), cancellationToken);
        return await response.Content.ReadFromJsonAsync<Transcript>(GaiaJson.Options, cancellationToken)
            ?? throw new JsonException("Expected a transcript.");
    }

    public static async IAsyncEnumerable<TranscriptEvent> StreamTranscriptionAsync(this GaiaProtocolClient client, UploadFile file,
        TranscriptionOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var response = await client.RecognizeSpeechAudioAliasAsync(Form(file, options, true), cancellationToken);
        bool completed = false;
        await foreach (var item in ServerEvent.ReadAsync(response.Content, cancellationToken))
        {
            using var document = JsonDocument.Parse(item.Data);
            var value = document.RootElement;
            switch (value.GetProperty("type").GetString())
            {
                case "transcript.failure":
                    throw new InvalidDataException(value.TryGetProperty("message", out var message) ? message.GetString() : "Transcription failed.");
                case "transcript.delta":
                    yield return new TranscriptDelta(value.GetProperty("delta").GetString() ?? throw new JsonException("Missing transcript delta."));
                    break;
                case "transcript.snapshot":
                    yield return new TranscriptSnapshot(ReadResult(value));
                    break;
                case "transcript.completed":
                    completed = true;
                    yield return new TranscriptCompleted(ReadResult(value));
                    break;
            }
        }
        if (!completed) throw new InvalidDataException("Transcription stream ended before completion.");
    }

    private static Transcript ReadResult(JsonElement value) =>
        value.GetProperty("result").Deserialize<Transcript>(GaiaJson.Options) ?? throw new JsonException("Missing transcript result.");

    private static RecognizeSpeechAudioAliasForm Form(UploadFile file, TranscriptionOptions? options, bool stream)
    {
        ArgumentNullException.ThrowIfNull(file);
        return new()
        {
            File = file, Platform = options?.Platform, Model = options?.Model, Mode = options?.Mode, Prompt = options?.Prompt,
            Keywords = options?.Keywords is { } keywords ? JsonSerializer.Serialize(keywords) : null,
            Languages = options?.Languages is { } languages ? JsonSerializer.Serialize(languages) : null,
            Diarization = options?.Diarization?.ToString().ToLowerInvariant(), Timestamps = options?.Timestamps?.ToString().ToLowerInvariant(),
            Stream = stream ? "true" : null
        };
    }
}
