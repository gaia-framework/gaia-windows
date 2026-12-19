using GaiaDesktop.Shared.Models.Integrations;

namespace GaiaDesktop.Tests.Settings;

public class McpAuthorizationTests
{
    private const string Scheme = "com.gaiaframework.desktop.qa";
    private const string Callback = Scheme + ":/oauth/mcp/callback";
    private const string State = "mcp-test-state";
    private static readonly string Start = "https://issuer.example/authorize?state=" + State + "&redirect_uri=" + Uri.EscapeDataString(Callback);

    [Fact]
    public async Task CompletesOnlyThePendingConsentForThisPackage()
    {
        var consent = new McpAuthorization(Scheme);
        var pending = consent.AuthorizeAsync(Start, State, _ => Task.FromResult(true), CancellationToken.None);
        Assert.False(consent.Receive(new Uri("gaiadesktop://mcp/callback?state=" + State)));
        consent.Receive(new Uri(Callback + "?state=another&code=wrong&iss=https://issuer.example"));
        consent.Receive(new Uri(Callback + "?state=" + State + "&state=another&code=wrong"));
        Assert.False(pending.IsCompleted);
        consent.Receive(new Uri(Callback + "?state=" + State + "&code=once&iss=https%3A%2F%2Fissuer.example"));
        var result = await pending;
        Assert.Equal("once", result?.Code);
        Assert.Equal("https://issuer.example", result?.Issuer);
    }

    [Theory]
    [InlineData("app.test-2.client", true)]
    [InlineData("a.0", true)]
    [InlineData("App.test", false)]
    [InlineData("app..test", false)]
    public void CallbackMatchesOnlyValidPackageSchemes(string protocol, bool valid)
    {
        var consent = new McpAuthorization(protocol);
        var callback = new Uri(protocol + ":/oauth/mcp/callback");

        Assert.Equal(valid, consent.Receive(callback));
    }

    [Fact]
    public async Task InvalidOAuthSettingLeavesOrdinaryActivationsAvailable()
    {
        var consent = new McpAuthorization("gaiadesktop");
        Assert.False(consent.Receive(new Uri("gaiadesktop-review.preview://open")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => consent.AuthorizeAsync(Start, State,
            _ => throw new Xunit.Sdk.XunitException("Unexpected launch"), CancellationToken.None));
    }

    [Fact]
    public async Task RejectsWebFallbackAndDiscardsCancelledAttempt()
    {
        var consent = new McpAuthorization(Scheme);
        await Assert.ThrowsAsync<InvalidOperationException>(() => consent.AuthorizeAsync(
            "https://issuer.example/auth?state=mcp-test-state&redirect_uri=https://gaia.example/integrations", State,
            _ => throw new Xunit.Sdk.XunitException("Unexpected launch"), CancellationToken.None));
        using var stop = new CancellationTokenSource();
        var pending = consent.AuthorizeAsync(Start, State, _ => Task.FromResult(true), stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        consent.Receive(new Uri(Callback + "?state=" + State + "&code=old&iss=https://issuer.example"));
        var next = consent.AuthorizeAsync(Start, State, _ => Task.FromResult(true), CancellationToken.None);
        Assert.False(next.IsCompleted);
        consent.Receive(new Uri(Callback + "?state=" + State + "&error=access_denied"));
        Assert.Null(await next);
    }
}
