using System.Net;
using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Model;
using Gaia.Sdk.Media;
using Gaia.Sdk.Models;
using Gaia.Sdk.Protocol;
using Gaia.Sdk.Protocol.Models;
using Gaia.Sdk.Runs;

namespace Gaia.Sdk.Tests;

public sealed class TypedClientTests
{
    private sealed class Host(string? refreshedToken = "second") : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://example.test/custom/v1";
        public string GetAccessToken() => "first";
        public Task<string?> RefreshTokenAsync(CancellationToken token = default) => Task.FromResult(refreshedToken);
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request);
    }

    private static HttpResponseMessage Reply(string text, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(text) };

    [Fact]
    public async Task VoiceSessionCursorKeepsItsPositionWhenPendingFilterIsAvailable()
    {
        var paths = new List<string>();
        using var http = new HttpClient(new Handler(request =>
        {
            paths.Add(request.RequestUri?.PathAndQuery ?? throw new InvalidOperationException("Missing sessions URI."));
            return Task.FromResult(Reply("""{"sessions":[]}"""));
        }));
        var host = new Host();
        var client = new GaiaProtocolClient(http, host, host, host);

        await client.ListVoiceSessionsAsync("chat", "page/2", default);
        await client.ListVoiceSessionsAsync("chat", pendingOnly: "true", before: "page/2");
        using var legacy = VoiceSessionsRequests.ListVoiceSessions("chat", "page/2");

        Assert.Equal("voice/sessions?conversationId=chat&before=page%2F2", legacy.RequestUri?.OriginalString);
        Assert.Equal("/custom/v1/voice/sessions?conversationId=chat&before=page%2F2", paths[0]);
        Assert.Equal("/custom/v1/voice/sessions?conversationId=chat&pendingOnly=true&before=page%2F2", paths[1]);
    }

    [Fact]
    public void ExistingActivityVariantsAndImageInitializersKeepTheirWireShape()
    {
        var plan = UpdateActivityContinuityBody.FromPlan9(new() { GoalId = "goal", Revision = 7 });
        Assert.Equal("goal", plan.AsPlan9().GoalId);
        var routine = UpdateActivityContinuityBody.FromPlan10(new() { RoutineId = "routine", Revision = 8 });
        Assert.Equal("routine", routine.AsPlan10().RoutineId);
        var assignment = UpdateActivityContinuityBody.FromPlan11(new()
        {
            AssignmentId = "assignment",
            AssignmentRevision = 2,
            Revision = 9
        });
        Assert.Equal(2, assignment.AsPlan11().AssignmentRevision);
        var image = new CreateImageLayerDocumentBody { SourceMediaId = "image" };
        Assert.Equal("""{"sourceMediaId":"image"}""", JsonSerializer.Serialize(image, GaiaJson.Options));
        Assert.NotNull(typeof(GaiaProtocolClient).GetMethod(nameof(GaiaProtocolClient.WorkspacesAuthorizeIsolatedCloneAsync),
            [typeof(Dictionary<string, JsonElement>), typeof(CancellationToken)]));
    }

    [Fact]
    public async Task CompanionRequestsKeepVoiceCaptionsSeparateFromRunActivity()
    {
        const string json = """{"gesture":"compare","face":"Scanning","mood":"curious","delivery":"natural","style":"balanced"}""";
        var requests = new List<string>();
        using var http = new HttpClient(new Handler(async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("Bearer first", request.Headers.Authorization?.ToString());
            requests.Add(request.RequestUri!.PathAndQuery);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var root = body.RootElement;
            if (requests.Count == 1)
            {
                Assert.Equal("researching", root.GetProperty("activity").GetString());
                Assert.False(root.TryGetProperty("lines", out _));
                Assert.False(root.TryGetProperty("personalize", out _));
            }
            else
            {
                Assert.Equal("Walk or train?", root.GetProperty("lines")[0].GetProperty("text").GetString());
                Assert.False(root.TryGetProperty("activity", out _));
            }
            return Reply(json);
        }));
        var host = new Host();
        var client = new GaiaProtocolClient(http, host, host, host);

        var run = await client.DecideRunCompanionAsync("run-1",
            DecideRunCompanionBody.FromVariant2(new() { Activity = "researching" }));
        var voice = await client.DecideVoiceCompanionAsync("call-1",
            DecideVoiceCompanionBody.FromVariant1(new() { Lines = [new() { Speaker = "user", Text = "Walk or train?" }] }));

        Assert.Equal("/custom/v1/runs/run-1/companion/decisions", requests[0]);
        Assert.Equal("/custom/v1/voice/sessions/call-1/companion-direction", requests[1]);
        Assert.Equal("compare", run.Gesture);
        Assert.Equal("Scanning", voice.Face);
    }

    [Fact]
    public async Task ListModelsKeepsTheTypedCatalogAndProviderFields()
    {
        const string json = """{"models":[{"id":"chat","custom":42}],"defaultModel":"chat"}""";
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("/custom/v1/models?type=llm", request.RequestUri!.PathAndQuery);
            return Task.FromResult(Reply(json));
        }));
        var host = new Host();
        var client = new GaiaProtocolClient(http, host, host, host);

        ListModelsResponse result = await client.ListModelsAsync("llm");
        Dictionary<string, JsonElement> model = Assert.Single(result.Models);
        Assert.Equal("chat", result.DefaultModel);
        Assert.Equal(42, model["custom"].GetInt32());
    }

    [Fact]
    public async Task ExpandedModelCatalogPreservesOptionalChatLimits()
    {
        const string json = """
            {"models":[
              {"id":"limited","supportsFastMode":true,"inputLimits":{"maxAttachments":20,"maxImages":18,"maxVideos":10,"maxAudioFiles":9,
                "maxInlineBytes":25165824,"maxAudioDurationSeconds":7200,"maxDecodedAudioBytes":67108864,"maxVideoUploadBytes":1073741824,
                "uploadPartBytes":8388608,"maxAudioUploadBytes":268435456,"audioSegmentSeconds":900,"maxAudioRecordingSeconds":120},
               "videoUnderstanding":{"allowedExecutionModes":["client","server"],"defaultExecutionMode":"client",
                 "reviewModes":["auto","full","range"],"hostedFileExpirySeconds":3600,"maxHostedVideoBytes":500000000}},
              {"id":"legacy"},
              {"id":"future","inputLimits":{"maxVideos":12,"unknown":true}}
            ]}
            """;
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("/custom/v1/models?type=llm", request.RequestUri!.PathAndQuery);
            Assert.Contains(request.Headers.Accept, type => type.MediaType == "application/vnd.gaia.model-catalog+json");
            return Task.FromResult(Reply(json));
        }));
        var host = new Host();
        var client = new ModelsClient(http, host, host, host);

        var models = await client.GetLanguageModelsAsync();
        var limits = models[0].InputLimits;

        Assert.NotNull(limits);
        Assert.Equal(20, limits.MaxAttachments);
        Assert.Equal(18, limits.MaxImages);
        Assert.Equal(10, limits.MaxVideos);
        Assert.Equal(9, limits.MaxAudioFiles);
        Assert.Equal(25165824L, limits.MaxInlineBytes);
        Assert.Equal(7200, limits.MaxAudioDurationSeconds);
        Assert.Equal(120, limits.MaxAudioRecordingSeconds);
        Assert.Equal(900, limits.AudioSegmentSeconds);
        Assert.Equal(8388608, limits.UploadPartBytes);
        Assert.Equal(268435456L, limits.MaxAudioUploadBytes);
        Assert.Equal(67108864L, limits.MaxDecodedAudioBytes);
        Assert.Equal(1073741824L, limits.MaxVideoUploadBytes);
        Assert.True(models[0].SupportsFastMode);
        Assert.Null(models[1].SupportsFastMode);
        var video = Assert.IsType<VideoUnderstandingCapabilities>(models[0].VideoUnderstanding);
        Assert.Equal("client", video.DefaultExecutionMode);
        Assert.Equal(["client", "server"], video.AllowedExecutionModes);
        Assert.Equal(["auto", "full", "range"], video.ReviewModes);
        Assert.Equal(3600, video.HostedFileExpirySeconds);
        Assert.Equal(500000000L, video.MaxHostedVideoBytes);
        Assert.Null(models[1].InputLimits);
        Assert.Null(models[1].VideoUnderstanding);
        Assert.Equal(12, models[2].InputLimits?.MaxVideos);
        Assert.Null(models[2].InputLimits?.MaxAttachments);
    }

    [Fact]
    public async Task PersonalMcpUsesSignedInTransportForAllSevenOperations()
    {
        const string id = "tasks /?";
        const string encoded = "tasks%20%2F%3F";
        var calls = new Queue<(HttpMethod Method, string Path, string? Body, string Response)>([
            (HttpMethod.Get, "servers", null, """{"servers":[{"id":"tasks","connected":false}]}"""),
            (HttpMethod.Post, $"servers/{encoded}/connect", null, """{"authorizationUrl":"https://tasks.example/authorize","state":"opaque"}"""),
            (HttpMethod.Post, $"servers/{encoded}/complete", """{"state":"opaque","code":"one-time","issuer":"https://tasks.example"}""", """{"connected":true}"""),
            (HttpMethod.Delete, $"servers/{encoded}", null, """{"connected":false}"""),
            (HttpMethod.Get, "endpoints", null, """{"mode":"approved-origins","origins":["https://docs.example"],"servers":[{"label":"Docs","url":"https://docs.example/mcp","tools":["search"],"id":"doc"}]}"""),
            (HttpMethod.Post, "endpoints", """{"label":"Docs","url":"https://docs.example/mcp","tools":["search"]}""", """{"id":"doc"}"""),
            (HttpMethod.Delete, $"endpoints/{encoded}", null, """{"connected":false}"""),
        ]);
        using var http = new HttpClient(new Handler(async request =>
        {
            var expected = calls.Dequeue();
            Assert.Equal(expected.Method, request.Method);
            Assert.Equal("/custom/v1/integrations/mcp/" + expected.Path, request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer first", request.Headers.Authorization?.ToString());
            if (expected.Body == null) Assert.Null(request.Content);
            else
            {
                Assert.Equal("application/json", request.Content!.Headers.ContentType?.MediaType);
                var body = await request.Content.ReadAsStringAsync();
                Assert.True(JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(expected.Body), JsonSerializer.Deserialize<JsonElement>(body)));
            }
            return Reply(expected.Response);
        }));
        var host = new Host();
        var client = new GaiaProtocolClient(http, host, host, host);

        var service = Assert.Single((await client.IntegrationsListPersonalMcpAsync()).Servers);
        Assert.Equal("tasks", service.Id);
        Assert.False(service.Connected);
        var start = await client.IntegrationsStartPersonalMcpAsync(id);
        Assert.Equal("https://tasks.example/authorize", start.AuthorizationUrl);
        Assert.True((await client.IntegrationsCompletePersonalMcpAsync(id, new() { State = start.State, Code = "one-time", Issuer = "https://tasks.example" })).Connected);
        Assert.False((await client.IntegrationsDisconnectPersonalMcpAsync(id)).Connected);
        var catalog = await client.IntegrationsListMcpEndpointsAsync();
        Assert.Equal("approved-origins", catalog.Mode);
        Assert.Equal("https://docs.example", Assert.Single(catalog.Origins));
        var endpoint = Assert.Single(catalog.Servers);
        Assert.Equal("search", Assert.Single(endpoint.Tools));
        var saved = await client.IntegrationsSaveMcpEndpointAsync(new() { Label = endpoint.Label, Url = endpoint.Url, Tools = endpoint.Tools });
        Assert.Equal(endpoint.Id, saved.Id);
        Assert.False((await client.IntegrationsDeleteMcpEndpointAsync(id)).Connected);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task McpEndpointSavePreservesOptionalTokenAndPolicyError()
    {
        using var http = new HttpClient(new Handler(async request =>
        {
            var body = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync());
            Assert.Equal("fixture", body.GetProperty("token").GetString());
            return Reply("""{"error":"Personal MCP endpoints are disabled."}""", HttpStatusCode.Forbidden);
        }));
        var host = new Host();
        var client = new GaiaProtocolClient(http, host, host, host);
        var error = await Assert.ThrowsAsync<GaiaApiException>(() => client.IntegrationsSaveMcpEndpointAsync(new()
            { Label = "Docs", Url = "https://docs.example/mcp", Tools = ["search"], Token = "fixture" }));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Personal MCP endpoints are disabled.", error.Message);
    }

    [Theory]
    [InlineData("clip /?&")]
    [InlineData(null)]
    public async Task BothVideoNotificationMethodsKeepTheAuthenticatedRequestAndPreviewLimit(string? mediaId)
    {
        var preview = new string('x', 160);
        var expected = mediaId == null
            ? JsonSerializer.SerializeToElement(new
            {
                type = "media.video_failed", title = "Result", preview,
                action = new { type = "open_url", label = "Open library", href = "/library" }
            })
            : JsonSerializer.SerializeToElement(new
            {
                type = "media.video_saved", title = "Result", preview, sourceType = "media", sourceId = mediaId,
                action = new { type = "open_url", label = "View video", href = "/library?video=clip%20%2F%3F%26" }
            });
        var posts = 0;
        using var http = new HttpClient(new Handler(async request =>
        {
            posts++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/custom/v1/notifications", request.RequestUri!.PathAndQuery);
            Assert.Equal("Bearer first", request.Headers.Authorization?.ToString());
            Assert.Equal("application/json", request.Content!.Headers.ContentType?.MediaType);
            var body = JsonSerializer.Deserialize<JsonElement>(await request.Content.ReadAsStringAsync());
            Assert.True(JsonElement.DeepEquals(expected, body));
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }));
        var host = new Host();
        var client = new MediaCreationClient(http, host, host, host);

        await client.CreateVideoNotificationAsync("Result", preview + "extra", mediaId);
        Assert.Equal(1, posts);
        Assert.Null(await client.CreateVideoNotificationWithResultAsync("Result", preview + "extra", mediaId));
        Assert.Equal(2, posts);
    }

    [Fact]
    public async Task VideoNotificationResultReadsTheCreatedNotificationForLiveEventMatching()
    {
        const string created = """
            {"id":"notice-1","userId":"owner","type":"media.video_saved","title":"Video saved","preview":"Ready",
             "sourceType":"media","sourceId":"clip","read":false,"archived":false,"priority":"normal",
             "action":{"type":"open_url","label":"View video","href":"/library?video=clip"},
             "createdAt":"2026-12-15T08:00:00.000Z","updatedAt":"2026-12-15T08:00:00.000Z"}
            """;
        using var http = new HttpClient(new Handler(_ => Task.FromResult(Reply(created, HttpStatusCode.Created))));
        var host = new Host();
        var client = new MediaCreationClient(http, host, host, host);

        await client.CreateVideoNotificationAsync("Video saved", "Ready", "clip");
        var notice = await client.CreateVideoNotificationWithResultAsync("Video saved", "Ready", "clip");

        Assert.NotNull(notice);
        Assert.Equal("notice-1", notice.Id);
        Assert.Equal("owner", notice.UserId);
        Assert.Equal("media.video_saved", notice.Type);
        Assert.Equal("media", notice.SourceType);
        Assert.Equal("clip", notice.SourceId);
        Assert.Equal("/library?video=clip", notice.Action?.Href);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task EmptyVideoNotificationSuccessDoesNotInventAnId(string body)
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(Reply(body, HttpStatusCode.Created))));
        var host = new Host();
        var client = new MediaCreationClient(http, host, host, host);

        await client.CreateVideoNotificationAsync("Failed", "Try again", null);
        Assert.Null(await client.CreateVideoNotificationWithResultAsync("Failed", "Try again", null));
    }

    [Fact]
    public async Task LegacyVideoNotificationStillIgnoresNonJsonSuccessBodies()
    {
        var posts = 0;
        using var http = new HttpClient(new Handler(_ =>
        {
            posts++;
            return Task.FromResult(Reply("Accepted"));
        }));
        var host = new Host();
        var client = new MediaCreationClient(http, host, host, host);

        await client.CreateVideoNotificationAsync("Video saved", "Ready", "clip");
        Assert.Equal(1, posts);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("null", null)]
    public async Task VideoFailureRetainsProviderOutcome(string value, bool? expected)
    {
        var calls = 0;
        using var http = new HttpClient(new Handler(_ =>
        {
            calls++;
            return Task.FromResult(Reply($$"""{"error":"Generation failed","code":"video_provider_failed","uncertain":{{value}}}""", HttpStatusCode.BadGateway));
        }));
        var client = new GaiaProtocolClient(http, new Host());
        var error = await Assert.ThrowsAsync<GaiaApiException>(() => client.GenerateVideoAsync(new() { Prompt = "A blue cube" }));
        Assert.Equal("video_provider_failed", error.Code);
        Assert.Equal(expected, error.Uncertain);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void NestedMessageContentCanBeConstructedAndReadWithoutBuildingJson()
    {
        var body = new CreateRunBody { ConversationId = "c", Content = [CoreMessageInput.FromImage(new() { MediaId = "photo" })] };
        var copy = JsonSerializer.SerializeToElement(body, GaiaJson.Options).Deserialize<CreateRunBody>(GaiaJson.Options)!;
        var part = Assert.Single(copy.Content);
        Assert.Equal("photo", part.AsImage().MediaId);
        Assert.Throws<JsonException>(() => part.AsAudio());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task SessionHelpersHandleSignedOutResponsesAndPropagateUnexpectedErrors(HttpStatusCode status)
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(Reply("{}", status))));
        var client = new GaiaProtocolClient(http, new Host());
        if (status == HttpStatusCode.Unauthorized) Assert.Null(await client.GetMeAsync());
        else Assert.Equal(status, (await Assert.ThrowsAsync<GaiaApiException>(() => client.GetMeAsync())).StatusCode);
        if (status == HttpStatusCode.BadGateway)
            Assert.Equal(status, (await Assert.ThrowsAsync<GaiaApiException>(() => client.LogoutAsync())).StatusCode);
        else await client.LogoutAsync();
    }

    [Fact]
    public async Task ExpiredSessionWithoutAReplacementTokenIsSignedOut()
    {
        var attempts = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            attempts++;
            Assert.Equal("first", request.Headers.Authorization?.Parameter);
            return Task.FromResult(Reply("{}", HttpStatusCode.Unauthorized));
        }));
        var host = new Host(null);
        var client = new GaiaProtocolClient(http, host, host, host);
        Assert.Null(await client.GetMeAsync());
        await client.LogoutAsync();
        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.UsersGetCurrentAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task UserEventStreamResumesAndReportsTheCursorOfEachEvent()
    {
        using var http = new HttpClient(new Handler(req =>
        {
            Assert.Equal("?after=40", req.RequestUri!.Query);
            return Task.FromResult(Reply("retry: 3000\n\nid: 42\nevent: notification.deleted\ndata: {\"sequence\":41,\"type\":\"notification.deleted\",\"payload\":{\"notificationId\":\"n\"}}\n\n"
                + "event: project.updated\ndata: {\"sequence\":43,\"type\":\"project.updated\",\"payload\":{\"projectId\":\"p\"}}\n\n"));
        }));
        var events = new List<UserStreamEvent>();
        await foreach (var item in new GaiaProtocolClient(http, new Host()).StreamUserEventsAsync(40)) events.Add(item);
        Assert.Collection(events, e => { Assert.Equal(42, e.Cursor); Assert.Equal("n", e.Event.Payload.NotificationId); },
            e => { Assert.Equal(43, e.Cursor); Assert.Equal("p", e.Event.Payload.ProjectId); });
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task CloningCapabilitiesOnlyTreatAMissingEndpointAsUnavailable(HttpStatusCode status)
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(Reply("{}", status))));
        var client = new GaiaProtocolClient(http, new Host());
        if (status == HttpStatusCode.NotFound)
        {
            var capabilities = await client.GetCloningCapabilitiesAsync();
            Assert.False(capabilities.Available);
            Assert.Equal("elevenlabs", capabilities.Provider);
        }
        else
        {
            var error = await Assert.ThrowsAsync<GaiaApiException>(() => client.GetCloningCapabilitiesAsync());
            Assert.Equal(status, error.StatusCode);
        }
    }

    [Fact]
    public async Task MultipartRetryCreatesFreshFileContentAndRetainsProjectAndAuth()
    {
        var opens = 0;
        var tokens = new List<string?>();
        using var http = new HttpClient(new Handler(async req =>
        {
            Assert.Equal("/custom/v1/embeddings/documents", req.RequestUri!.AbsolutePath);
            tokens.Add(req.Headers.Authorization!.Parameter);
            var multipart = Assert.IsType<MultipartFormDataContent>(req.Content);
            Assert.Equal("project", await multipart.Single(p => p.Headers.ContentDisposition!.Name!.Trim('"') == "projectId").ReadAsStringAsync());
            Assert.Equal("notes", await multipart.Single(p => p.Headers.ContentDisposition!.FileName != null).ReadAsStringAsync());
            return tokens.Count == 1 ? Reply("", HttpStatusCode.Unauthorized) : Reply("""{"id":"doc"}""");
        }));
        var host = new Host();
        var client = new GaiaProtocolClient(http, host, host, host);
        var result = await client.UploadKnowledgeDocumentAsync(new()
        {
            File = new("notes.txt", () => { opens++; return new StringContent("notes"); }), ProjectId = "project"
        });
        Assert.Equal("doc", result.Id);
        Assert.Collection(tokens, t => Assert.Equal("first", t), t => Assert.Equal("second", t));
        Assert.Equal(2, opens);
    }

    [Fact]
    public async Task FormUsesCorrectGrantAndHttpErrorsKeepStatusForNonObjectJson()
    {
        using var http = new HttpClient(new Handler(async req =>
        {
            Assert.Null(req.Headers.Authorization);
            Assert.Equal("application/x-www-form-urlencoded", req.Content!.Headers.ContentType!.MediaType);
            var text = await req.Content.ReadAsStringAsync();
            Assert.Contains("grant_type=refresh_token", text);
            Assert.Contains("refresh_token=a%2Bb", text);
            Assert.DoesNotContain("code_verifier", text);
            return Reply("[]", HttpStatusCode.Unauthorized);
        }));
        var host = new Host();
        var client = new GaiaProtocolClient(http, host, host, host);
        var ex = await Assert.ThrowsAsync<GaiaApiException>(() => client.OauthExchangeTokenAsync(
            new OauthExchangeTokenRefreshTokenForm { ClientId = "cli", RefreshToken = "a+b" }));
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public void OptionalJsonPropertiesKeepOmissionAndExplicitNullDistinct()
    {
        var omitted = JsonSerializer.SerializeToElement(new UpdateAssistantBody { Name = "new" }, GaiaJson.Options);
        Assert.False(omitted.TryGetProperty("voiceDelegationMode", out _));
        var cleared = JsonSerializer.SerializeToElement(new UpdateAssistantBody { VoiceDelegationMode = new(null) }, GaiaJson.Options);
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("voiceDelegationMode").ValueKind);
        var read = cleared.Deserialize<UpdateAssistantBody>(GaiaJson.Options)!;
        Assert.True(read.VoiceDelegationMode.IsSpecified);
        Assert.False(read.Tools.IsSpecified);
    }

    [Fact]
    public async Task RedirectOperationsExposeOnlyTheirDocumentedRedirectStatus()
    {
        using var http = new HttpClient(new Handler(_ =>
        {
            var response = Reply("", HttpStatusCode.Found);
            response.Headers.Location = new Uri("https://identity.example.test/authorize");
            return Task.FromResult(response);
        }));
        var client = new GaiaProtocolClient(http, new Host());
        using var redirect = await client.AuthAuthorizeAppleAsync("https://app.example.test/callback");
        Assert.Equal(HttpStatusCode.Found, redirect.StatusCode);
        Assert.Equal("identity.example.test", redirect.Headers.Location!.Host);
        await Assert.ThrowsAsync<GaiaApiException>(() => client.GetAssistantAsync("a"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DomainAssistantReadsSupportBareAndWrappedResponses(bool wrap)
    {
        var assistant = new { id = "a", resolvedInstructions = "Resolved" };
        var json = wrap ? JsonSerializer.Serialize(new { assistant }) : JsonSerializer.Serialize(assistant);
        using var http = new HttpClient(new Handler(_ => Task.FromResult(Reply(json))));
        var host = new Host();
        var client = new Gaia.Sdk.Assistants.AssistantsClient(http, host, host, host);
        Assert.Equal("Resolved", (await client.GetAssistantAsync("a")).ResolvedInstructions);
    }

    [Theory]
    [InlineData("entry", true)]
    [InlineData("different-entry", false)]
    public async Task EntryExportChecksRecordingIdentityBeforeDownloading(string entry, bool available)
    {
        var reads = 0;
        using var http = new HttpClient(new Handler(req =>
        {
            reads++;
            if (req.RequestUri!.AbsolutePath.EndsWith("/replay", StringComparison.Ordinal))
                return Task.FromResult(Reply(JsonSerializer.Serialize(new
                {
                    scope = "message", sessionId = "session", entryId = entry, revision = 1,
                    status = "available", mediaId = "audio-id"
                })));
            Assert.Equal("/custom/v1/media/audio-id/audio/download", req.RequestUri.AbsolutePath);
            return Task.FromResult(Reply("recording"));
        }));
        var client = new GaiaProtocolClient(http, new Host());
        using var output = new MemoryStream();
        if (available)
        {
            await client.ExportEntryRecordingAsync("session", "entry", output);
            Assert.Equal("recording", System.Text.Encoding.UTF8.GetString(output.ToArray()));
            Assert.Equal(2, reads);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => client.ExportEntryRecordingAsync("session", "entry", output));
            Assert.Equal(1, reads);
            Assert.Equal(0, output.Length);
        }
    }

    [Theory]
    [InlineData("run.completed", true)]
    [InlineData("run.failed", false)]
    [InlineData("run.cancelled", false)]
    public async Task StreamStopsAtTerminalAndUsesInlineResultOnlyOnCompletion(string terminal, bool completed)
    {
        var paths = new List<string>();
        using var http = new HttpClient(new Handler(req =>
        {
            paths.Add(req.RequestUri!.AbsolutePath);
            return Task.FromResult(req.Method == HttpMethod.Post
                ? Reply("""{"runId":"r","conversationId":"c","status":"queued"}""")
                : Reply($"id: 1\nevent: message.delta\ndata: {{\"delta\":\"a\"}}\n\nid: 2\nevent: {terminal}\ndata: {{\"message\":{{\"id\":\"m\",\"content\":[]}}}}\n\n"));
        }));
        var host = new Host();
        var client = new RunsClient(http, host, host, host);
        var seen = new List<RunEvent>();
        var run = await client.CreateAndStreamResultAsync(new() { ConversationId = "c" },
            e => { seen.Add(e); return Task.CompletedTask; });
        Assert.Equal(terminal, run.TerminalEvent!.Name);
        Assert.Equal(2, run.TerminalEvent.Sequence);
        Assert.Equal(completed ? "m" : null, run.Result?.Message?.Id);
        Assert.Equal(2, seen.Count);
        Assert.Collection(paths, p => Assert.Equal("/custom/v1/runs", p), p => Assert.Equal("/custom/v1/runs/r/events", p));
    }

    [Theory]
    [InlineData("completed", true)]
    [InlineData("failed", false)]
    public async Task PollRetrievesResultOnlyForACompletedRun(string status, bool completed)
    {
        var polls = 0;
        using var http = new HttpClient(new Handler(req => Task.FromResult(Reply(req.RequestUri!.AbsolutePath switch
        {
            "/custom/v1/runs" => """{"runId":"r"}""",
            "/custom/v1/runs/r" => JsonSerializer.Serialize(new { status = ++polls == 1 ? "running" : status }),
            "/custom/v1/runs/r/result" when completed => """{"status":"completed"}""",
            _ => throw new InvalidOperationException()
        }))));
        var host = new Host();
        var client = new RunsClient(http, host, host, host);
        var result = await client.CreateAndPollResultAsync(new() { ConversationId = "c" }, TimeSpan.Zero);
        Assert.Equal(2, polls);
        Assert.Equal(status, result.Final.Status);
        Assert.Equal(completed, result.Result != null);
    }
}
