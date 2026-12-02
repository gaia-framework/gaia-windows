using GaiaDesktop.Services.Authentication;

namespace GaiaDesktop.Tests;

public sealed class AccountAccessLaunchLinkTests
{
    [Theory]
    [InlineData("gaiadesktop")]
    [InlineData("gaiadesktop-qa")]
    [InlineData("gaiadesktop-review.preview")]
    public void OpensThePackagedAppWithoutAccountParameters(string scheme)
    {
        Assert.Equal($"<a href=\"{scheme}://open\">Open GAIA</a>", DesktopLaunchLink.Render(scheme));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https")]
    [InlineData("gaiadesktop-qa://other")]
    [InlineData("gaiadesktop-qa\" onclick=\"test")]
    public void OmitsInvalidLaunchProtocols(string? scheme)
    {
        Assert.Empty(DesktopLaunchLink.Render(scheme));
    }

    [Theory]
    [InlineData(true, "gaiadesktop", true)]
    [InlineData(false, "gaiadesktop", false)]
    [InlineData(true, null, false)]
    public void OrdinarySignInOffersReturnOnlyAfterSuccessWithAPackagedProtocol(bool signedIn, string? scheme, bool expected)
    {
        var html = OAuthDesktopLoginService.RenderCallbackPage(signedIn, scheme);
        Assert.Equal(expected, html.Contains("<a href=\"gaiadesktop://open\">Open GAIA</a>", StringComparison.Ordinal));
    }
}
