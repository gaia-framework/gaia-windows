using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.ViewModels.Pages;
using System.Reflection;

namespace GaiaDesktop.Tests;

public sealed class LoginPageViewModelTests
{
    [Fact]
    public async Task IncompleteSignInShowsErrorAndSuccessfulRetryClearsIt()
    {
        var fixture = new Fixture();
        await fixture.SignIn();

        Assert.True(fixture.Model.HasError);
        Assert.False(fixture.Model.IsSigningIn);
        Assert.Equal(0, fixture.Navigations);
        fixture.Result = Task.FromResult("access-token");
        await fixture.SignIn();

        Assert.False(fixture.Model.HasError);
        Assert.Equal(1, fixture.Navigations);
        Assert.Equal(1, fixture.ForegroundRequests);
    }

    [Fact]
    public async Task UnexpectedFailureIsVisibleWithoutExposingExceptionDetails()
    {
        var fixture = new Fixture
        {
            Result = Task.FromException<string>(new InvalidOperationException("private diagnostic"))
        };
        await fixture.SignIn();

        Assert.True(fixture.Model.HasError);
        Assert.DoesNotContain("private diagnostic", fixture.Model.ErrorMessage);
        Assert.False(fixture.Model.IsSigningIn);
    }

    [Theory]
    [InlineData("")]
    [InlineData("late-token")]
    public async Task CancelledAttemptCannotNavigateOrShowFailure(string result)
    {
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture
        {
            Result = pending.Task
        };
        var attempt = fixture.SignIn();

        Assert.True(fixture.Model.IsSigningIn);
        fixture.Model.CancelSignInCommand.Execute(null);
        pending.SetResult(result);
        await attempt;

        Assert.False(fixture.Model.IsSigningIn);
        Assert.False(fixture.Model.HasError);
        Assert.Equal(0, fixture.Navigations);
        Assert.Equal(1, fixture.Cancellations);
    }

    private sealed class Fixture
    {
        public Task<string> Result = Task.FromResult("");
        public int Navigations, ForegroundRequests, Cancellations;

        public LoginPageViewModel Model { get; }

        public Fixture()
        {
            Model = new LoginPageViewModel(Proxy<IAuthService>(method =>
            {
                if (method == nameof(IAuthService.SignInAsync))
                    return Result;

                if (method == nameof(IAuthService.CancelSignIn))
                    Cancellations++;

                return null;
            }), Proxy<INavigationService>(method =>
            {
                if (method == nameof(INavigationService.NavigateTo))
                    Navigations++;

                return null;
            }), Proxy<IWindowManagerService>(method =>
            {
                if (method == nameof(IWindowManagerService.BringToForeground))
                    ForegroundRequests++;

                return null;
            }));
        }

        public Task SignIn() => ((IAsyncRelayCommand)Model.SignInCommand).ExecuteAsync(null);
    }

    private static T Proxy<T>(Func<string, object?> handler)
        where T : class
    {
        var proxy = DispatchProxy.Create<T, ServiceProxy>();
        ((ServiceProxy)(object)proxy).Handler = handler;

        return proxy;
    }

    public class ServiceProxy : DispatchProxy
    {
        public Func<string, object?> Handler { get; set; } = _ => null;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!.Name);
    }
}
