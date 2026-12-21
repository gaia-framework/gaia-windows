using Gaia.Sdk.Core;
using Gaia.Sdk.Tasks;
using GaiaDesktop.Services.Chat;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using System.Net;
using System.Text;

namespace GaiaDesktop.Tests;

public sealed class InteractiveAnswerSessionTests
{
    [Theory]
    [InlineData("read")]
    [InlineData("save")]
    [InlineData("reminder")]
    public async Task AccountChangePreventsAnUnauthorizedRequestFromRetryingAsTheNewOwner(string operation)
    {
        var owner = new Authority();
        using var handler = new ExpiredRequest(() => owner.Renew(changeAccount: true));
        using var http = new HttpClient(handler);
        var state = new AnswerStateClient(http, owner, owner, owner);
        var tasks = new ScheduledTasksClient(http, owner, owner, owner);
        var resources = new AnswerResources(http, owner, owner, owner, tasks, null!, null!);
        var key = new AnswerKey("chat", "message", "call");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation switch
        {
            "read" => state.GetAsync(key),
            "save" => state.PutAsync(key, new(1, new() { ["food"] = "70" })),
            _ => resources.SaveReminderAsync("Reminder", DateTime.Now.AddHours(1))
        });

        Assert.Equal(1, handler.Requests);
        Assert.Equal(0, owner.Subscribers);
    }

    [Fact]
    public async Task RenewingTheSameAccountStillAllowsASave()
    {
        var owner = new Authority();
        using var handler = new ExpiredRequest(() => owner.Renew(changeAccount: false));
        using var http = new HttpClient(handler);
        var state = new AnswerStateClient(http, owner, owner, owner);
        var key = new AnswerKey("chat", "message", "call");

        var saved = await state.PutAsync(key, new(1, new() { ["food"] = "70" }));

        Assert.Equal(2, handler.Requests);
        Assert.Equal(2, saved.Revision);
        Assert.Equal("70", saved.Values["food"]);
        Assert.Equal(0, owner.Subscribers);
    }

    [Fact]
    public async Task DelayedAccountCallbackIsSafeAfterTheRequestIsDisposed()
    {
        var owner = new Authority();
        Action? snapshot = null;
        using var handler = new ExpiredRequest(() => snapshot = owner.CaptureCallbacks());
        using var http = new HttpClient(handler);
        var state = new AnswerStateClient(http, owner, owner, owner);

        await state.GetAsync(new("chat", "message", "call"));
        Assert.NotNull(snapshot);
        Assert.Equal(0, owner.Subscribers);

        owner.Renew(changeAccount: true);
        snapshot();
    }

    private sealed class ExpiredRequest(Action renew) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (Requests == 1)
            {
                renew();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"revision":2,"values":{"food":"70"}}""", Encoding.UTF8, "application/json")
            });
        }
    }

    internal sealed class Authority : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthorizationNotifications, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://gaia.test";

        public long AuthorizationGeneration { get; private set; }

        public string GetAccessToken() => "test";

        public event Action? AuthorizationChanged;

        public int Subscribers => AuthorizationChanged?.GetInvocationList().Length ?? 0;

        public Action? CaptureCallbacks() => AuthorizationChanged;

        public void Renew(bool changeAccount)
        {
            if (changeAccount) AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<string?>("renewed");
        }
    }
}
