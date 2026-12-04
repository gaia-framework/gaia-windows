using Gaia.Sdk.Core;
using Gaia.Sdk.Images;
using System.Net;
using System.Text.Json;

namespace Gaia.Sdk.Tests.Images;

public sealed class ImagesClientTests
{
    [Fact]
    public async Task UploadEditMaskSendsTheSourceAndPngAsAnAuthenticatedRequest()
    {
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10];
        using var handler = new MaskHandler(png);
        using var http = new HttpClient(handler);
        var authority = new Authority();
        var client = new ImagesClient(http, authority, authority, authority);

        Assert.Equal("stored-mask", await client.UploadEditMaskAsync("source", png));
    }

    private sealed class MaskHandler(byte[] expectedPng) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://gaia.test/api/v1/images/edits/masks", request.RequestUri!.AbsoluteUri);
            Assert.Equal("fixture-token", request.Headers.Authorization?.Parameter);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("source", body.RootElement.GetProperty("maskSourceMediaId").GetString());
            Assert.Equal("data:image/png;base64," + Convert.ToBase64String(expectedPng), body.RootElement.GetProperty("dataUrl").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"mediaId":"stored-mask"}""") };
        }
    }

    private sealed class Authority : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://gaia.test/api/v1";
        public string GetAccessToken() => "fixture-token";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
