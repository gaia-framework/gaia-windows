using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Models.Speech;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Gaia.Sdk.Speech;

public sealed class SpeechClient : GaiaApiClient, ISpeechClient
{
    public SpeechClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public Task<GetVoicesResponseDto?> GetVoicesAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonOrDefaultAsync<GetVoicesResponseDto>("/audio/voices", cancellationToken);
    }

    public async Task<bool> CloneVoiceAsync(CloneVoiceParamsDto parameters, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(parameters.FilePath))
        {
            return false;
        }

        using var response = await SendAsync(token =>
        {
            var formData = new MultipartFormDataContent();
            var fileStream = File.OpenRead(parameters.FilePath);
            var fileContent = new StreamContent(fileStream);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");

            formData.Add(fileContent, "files", Path.GetFileName(parameters.FilePath));
            formData.Add(new StringContent(parameters.Name), "name");
            formData.Add(new StringContent(parameters.Description), "description");

            if (!string.IsNullOrEmpty(parameters.Labels))
            {
                formData.Add(new StringContent(parameters.Labels), "labels");
            }

            if (!string.IsNullOrEmpty(parameters.Provider))
            {
                formData.Add(new StringContent(parameters.Provider), "provider");
            }

            var request = new HttpRequestMessage(HttpMethod.Post, BuildUri("/audio/voices/clone"))
            {
                Content = formData,
            };
            ApplyBearer(request, token);
            return request;
        }, cancellationToken);

        return response.IsSuccessStatusCode;
    }

    public async Task<string> RecognizeAsync(
        byte[] audio,
        string fileName = "recording.mp3",
        string? platform = null,
        string? model = null,
        CancellationToken cancellationToken = default)
    {
        if (audio.Length == 0)
        {
            throw new ArgumentException("Recorded audio is empty.", nameof(audio));
        }

        using var response = await SendAsync(token =>
        {
            var formData = new MultipartFormDataContent();
            var audioContent = new ByteArrayContent(audio);
            audioContent.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
            formData.Add(audioContent, "audio", fileName);
            if (!string.IsNullOrWhiteSpace(platform))
            {
                formData.Add(new StringContent(platform), "platform");
            }
            if (!string.IsNullOrWhiteSpace(model))
            {
                formData.Add(new StringContent(model), "model");
            }

            var request = new HttpRequestMessage(HttpMethod.Post, BuildUri("/audio/speech/stt/recognize"))
            {
                Content = formData,
            };
            ApplyBearer(request, token);
            return request;
        }, cancellationToken);

        var result = await response.Content.ReadFromJsonAsync<SpeechRecognitionResponseDto>(cancellationToken: cancellationToken);
        return result?.Text?.Trim() ?? string.Empty;
    }

    public async Task<SpeechAudioResult> SynthesizeAsync(SpeechSynthesisRequestDto request, CancellationToken cancellationToken = default)
    {
        const int maximumBytes = 32 * 1024 * 1024;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(120));
        using var response = await SendAsync(
            token => CreateJsonRequest(HttpMethod.Post, "/audio/speech/tts/synthesize", request, token),
            HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        if (response.Content.Headers.ContentLength > maximumBytes)
        {
            throw new InvalidDataException("Speech audio exceeds the 32 MiB limit.");
        }
        await using var source = await response.Content.ReadAsStreamAsync(deadline.Token);
        var stream = new MemoryStream();
        try
        {
            var buffer = new byte[81920];
            int count;
            while ((count = await source.ReadAsync(buffer, deadline.Token)) != 0)
            {
                if (stream.Length + count > maximumBytes)
                {
                    throw new InvalidDataException("Speech audio exceeds the 32 MiB limit.");
                }
                await stream.WriteAsync(buffer.AsMemory(0, count), deadline.Token);
            }
            deadline.Token.ThrowIfCancellationRequested();
            if (stream.Length == 0) throw new InvalidDataException("Speech audio is empty.");
            stream.Position = 0;
            return new SpeechAudioResult(stream, response.Content.Headers.ContentType?.MediaType);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }
}
