using GaiaDesktop.Shared.Services.ConnectedDevices;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests.Code;

public sealed class DeviceTransferTests
{
    private sealed class Startup(bool active = true) : ILocalAgentStartupTaskService
    {
        internal bool Active = active;
        internal int Enabled;
        internal int Disabled;
        internal bool IgnoreDisable;
        internal bool ThrowAfterDisable;
        public Task<bool> IsEnabledAsync() => throw new InvalidOperationException("Unexpected legacy cleanup");
        public Task<bool> ReadStartupRegistrationAsync() => Task.FromResult(Active);
        public Task EnableAsync()
        {
            Enabled++;
            Active = true;
            return Task.CompletedTask;
        }
        public Task DisableAsync()
        {
            Disabled++;
            if (!IgnoreDisable) Active = false;
            if (ThrowAfterDisable) throw new IOException();
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    [InlineData(true, true, 1)]
    public async Task OnlyRegisteredStartupIsChangedAfterProof(bool requested, bool active, int disables)
    {
        var startup = new Startup(active);
        int probes = 0;
        int saves = 0;
        bool result = await DeviceTransfer.SwitchAsync(startup, () => Task.FromResult(++probes > 0),
            () => requested, value => { saves++; Assert.False(value); });
        Assert.True(result);
        Assert.Equal(disables, startup.Disabled);
        Assert.Equal(0, startup.Enabled);
        Assert.Equal(requested ? 1 : 0, saves);
        Assert.Equal(requested ? 2 : 1, probes);
    }

    [Fact]
    public async Task FailedIdentityCheckDoesNotChangeStartup()
    {
        var startup = new Startup();
        Assert.False(await DeviceTransfer.SwitchAsync(startup, () => Task.FromResult(false), () => true,
            _ => Assert.Fail("Unexpected save")));
        Assert.Equal(0, startup.Disabled);
        Assert.Equal(0, startup.Enabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LostConnectionAfterVerificationRestoresOnlyOriginalRegistration(bool active)
    {
        var startup = new Startup(active);
        int probes = 0;
        Assert.False(await DeviceTransfer.SwitchAsync(startup, () => Task.FromResult(++probes == 1),
            () => true, _ => Assert.Fail("Unexpected save")));
        Assert.Equal(active, startup.Active);
        Assert.Equal(active ? 1 : 0, startup.Enabled);
    }

    [Fact]
    public async Task IgnoredWindowsDisableCannotReportSuccess()
    {
        var startup = new Startup { IgnoreDisable = true };
        Assert.False(await DeviceTransfer.SwitchAsync(startup, () => Task.FromResult(true), () => true,
            _ => Assert.Fail("Unexpected save")));
        Assert.True(startup.Active);
        Assert.Equal(0, startup.Enabled);
    }

    [Fact]
    public async Task UserChangingToggleDuringCheckTakesPriority()
    {
        var startup = new Startup();
        bool enabled = true;
        int probes = 0;
        Task<bool> VerifyAsync()
        {
            if (++probes == 2) enabled = false;
            return Task.FromResult(true);
        }
        Assert.False(await DeviceTransfer.SwitchAsync(startup, VerifyAsync, () => enabled,
            _ => Assert.Fail("Unexpected save")));
        Assert.False(startup.Active);
        Assert.Equal(0, startup.Enabled);
    }

    [Theory]
    [InlineData("registration")]
    [InlineData("server")]
    [InlineData("settings")]
    public async Task FailureDuringSwitchRestoresOriginalState(string failure)
    {
        var startup = new Startup { ThrowAfterDisable = failure == "registration" };
        bool enabled = true;
        int probes = 0;
        Task<bool> VerifyAsync() => ++probes == 2 && failure == "server"
            ? Task.FromException<bool>(new IOException()) : Task.FromResult(true);
        void Save(bool value)
        {
            enabled = value;
            if (failure == "settings" && !value) throw new IOException();
        }
        await Assert.ThrowsAsync<IOException>(() => DeviceTransfer.SwitchAsync(startup, VerifyAsync, () => enabled, Save));
        Assert.True(enabled);
        Assert.True(startup.Active);
        Assert.Equal(1, startup.Enabled);
    }
}
