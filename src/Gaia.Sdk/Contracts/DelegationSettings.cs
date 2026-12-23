namespace Gaia.Sdk.Contracts;

public sealed record DelegationSettings(bool Enabled = false)
{
    public string? Mode { get; init; }

    public string? TeamId { get; init; }
}
