using System.Net;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace Gaia.Sdk.Tests.Conversations;

public sealed class WebSourceAddressTests
{
    [Theory]
    [InlineData("0.1.2.3", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("100.63.255.255", true)]
    [InlineData("100.64.0.0", false)]
    [InlineData("100.127.255.255", false)]
    [InlineData("100.128.0.0", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.1.2", false)]
    [InlineData("172.15.255.255", true)]
    [InlineData("172.16.0.0", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("172.32.0.0", true)]
    [InlineData("192.0.9.9", false)]
    [InlineData("192.1.9.9", true)]
    [InlineData("192.2.9.9", false)]
    [InlineData("192.168.9.9", false)]
    [InlineData("198.18.9.9", false)]
    [InlineData("198.19.9.9", false)]
    [InlineData("198.51.99.255", true)]
    [InlineData("198.51.100.0", false)]
    [InlineData("203.0.113.9", false)]
    [InlineData("203.0.114.0", true)]
    [InlineData("223.255.255.255", true)]
    [InlineData("224.0.0.0", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("::ffff:192.168.10.10", false)]
    [InlineData("2001:1fff::1", false)]
    [InlineData("2001:2000::1", true)]
    [InlineData("2001:db8::1", false)]
    [InlineData("2002:1234::1", false)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("4000::1", false)]
    public void FaviconAndAddressChecksAgreeOnLiteralHosts(string literal, bool expected)
    {
        string host = literal.Contains(':') ? $"[{literal}]" : literal;
        Assert.Equal(expected, WebSourceIconUrl.IsPublicAddress(IPAddress.Parse(literal)));
        Assert.Equal(expected, WebSourceIconUrl.Parse($"https://{host}/icon.png") is not null);
    }
}
