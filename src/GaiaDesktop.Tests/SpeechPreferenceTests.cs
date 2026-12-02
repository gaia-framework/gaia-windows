using Gaia.Sdk.Speech;
using GaiaDesktop.Services.Speech;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Models.Speech;
using Gaia.Sdk.Contracts.Models.Model;
using GaiaDesktop.Shared.Services.Common;
using Newtonsoft.Json;

namespace GaiaDesktop.Tests;

public sealed class SpeechPreferenceTests
{
    [Theory]
    [InlineData("Google", "google/model", "google/model")]
    [InlineData("GOOGLE", "model", "google/model")]
    [InlineData("openai", "google/model", null)]
    [InlineData("google", "chat-model", null)]
    public void LegacyModelMigration_UsesCaseInsensitiveProviderAndOnlySpeechModels(string provider, string legacy, string? expected)
    {
        ModelInfo[] catalog = [
            new() { Id = "google/model", ProviderModel = "model", Provider = "google", Type = "text_to_speech" },
            new() { Id = "chat-model", Provider = "google", Type = "llm" },
        ];
        Assert.Equal(expected, UserSettings.FindLegacyTtsModel(catalog, provider, legacy));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("openai/tts-1", null)]
    [InlineData("google/gemini-3.8-flash-tts", "google/gemini-3.8-flash-tts")]
    public async Task ReadAloud_UsesDynamicSettingFallbackAndProviderScopedModel(string? saved, string? expected)
    {
        var client = new Client();
        var service = new SpeechService(client, new Settings(saved));
        using var cancellation = new CancellationTokenSource();
        await service.SynthesizeSpeechAsync("google", "hello", cancellation.Token);
        Assert.Equal(expected, client.Request!.Model);
        Assert.Equal("Kore", client.Request.VoiceName);
        Assert.Equal(cancellation.Token, client.Cancellation);
    }

    private sealed class Settings(string? saved) : IUserSettingsService
    {
        public event EventHandler<string>? SettingChanged { add { } remove { } }
        public T? Get<T>(string key) => key == UserSettings.VoiceName
            ? (T)(object)"Kore" : throw new KeyNotFoundException(key);
        public T Get<T>(string key, T fallback) => saved is T value ? value : fallback;
        public void Set<T>(string key, T value) => throw new NotSupportedException();
        public T? GetAndDeserialize<T>(string key, JsonSerializerSettings settings) => throw new NotSupportedException();
        public void SetAndSerialize<T>(string key, T value, JsonSerializerSettings settings) => throw new NotSupportedException();
    }

    private sealed class Client : ISpeechClient
    {
        public SpeechSynthesisRequestDto? Request { get; private set; }
        public CancellationToken Cancellation { get; private set; }
        public Task<SpeechAudioResult> SynthesizeAsync(SpeechSynthesisRequestDto request, CancellationToken cancellationToken = default)
        {
            Request = request;
            Cancellation = cancellationToken;
            return Task.FromResult<SpeechAudioResult>(null!);
        }
        public Task<GetVoicesResponseDto?> GetVoicesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> CloneVoiceAsync(CloneVoiceParamsDto parameters, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> RecognizeAsync(byte[] audio, string fileName = "recording.mp3", string? platform = null, string? model = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
