using System.Net;
using GaiaDesktop.Shared.Models.Image;
using GaiaDesktop.Shared.Services.Models;

namespace GaiaDesktop.Tests;

public sealed class ImageFailureDiagnosticsTests
{
    [Fact]
    public void ReportsFailureKindAndStatusWithoutPrivateExceptionContent()
    {
        var error = new HttpRequestException("PRIVATE signed URL and prompt", new InvalidOperationException("PRIVATE inner"), HttpStatusCode.Forbidden);
        error.Data["request"] = "PRIVATE bearer";
        var diagnostic = ImageFailureDiagnostics.Describe(error);
        Assert.Contains("Type=HttpRequestException", diagnostic);
        Assert.Contains("HResult=0x", diagnostic);
        Assert.Contains("HttpStatus=403", diagnostic);
        Assert.DoesNotContain("PRIVATE", diagnostic);
    }

    [Fact]
    public void AdapterCanSupplyTypedStatusWithoutSerializingProviderErrors()
    {
        Assert.EndsWith("HttpStatus=429", ImageFailureDiagnostics.Describe(new InvalidOperationException("PRIVATE"), 429));
        Assert.EndsWith("HttpStatus=unavailable", ImageFailureDiagnostics.Describe(new InvalidOperationException("PRIVATE")));
    }

    [Fact]
    public void CatalogLookupRequiresAnExplicitImplementation() =>
        Assert.True(typeof(IModelManagerService).GetMethod(nameof(IModelManagerService.FindModel))!.IsAbstract);
}
