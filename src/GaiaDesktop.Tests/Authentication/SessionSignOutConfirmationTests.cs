using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Auth;
using GaiaDesktop.Shared.Models.Dialogs;
using GaiaDesktop.Shared.ViewModels.Pages;
using System.Reflection;

namespace GaiaDesktop.Tests;

public sealed class SessionSignOutConfirmationTests
{
    [Theory]
    [InlineData(false, false, 2)]
    [InlineData(true, false, 2)]
    [InlineData(false, true, 2)]
    [InlineData(true, true, 2)]
    [InlineData(false, true, 0)]
    public async Task OnlyConfirmedScopeIsRevoked(bool everywhere, bool confirm, int others)
    {
        DeleteConfirmationRequest? presented = null;
        List<string> calls = [];
        async Task<bool> Show(DeleteConfirmationRequest request)
        {
            presented = request;
            Assert.Empty(calls);
            if (confirm) await request.ConfirmAsync!();
            return confirm;
        }
        object? Handle(MethodInfo method, object?[]? args)
        {
            switch (method.Name)
            {
                case "ListAuthorizationSessionsAsync":
                    var list = Enumerable.Range(0, others + 1).Select(i => new AuthorizationSessionDto { Current = i == 0 }).ToList();
                    return Task.FromResult<IReadOnlyList<AuthorizationSessionDto>>(list);
                case "ShowDeleteDialogAsync":
                    return Show((DeleteConfirmationRequest)args![0]!);
                case "RevokeAllAuthorizationSessionsAsync":
                case "RevokeOtherAuthorizationSessionsAsync":
                    calls.Add(method.Name);
                    return Task.FromResult(others);
                default:
                    return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            }
        }
        var ctor = typeof(SettingsPageViewModel).GetConstructors().MaxBy(c => c.GetParameters().Length)!;
        using var settings = (SettingsPageViewModel)ctor.Invoke(ctor.GetParameters().Select(p =>
        {
            var service = DispatchProxy.Create(p.ParameterType, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)service).Handler = Handle;
            return service;
        }).ToArray());
        var command = everywhere ? settings.RevokeAllAuthorizationSessionsCommand : settings.RevokeOtherAuthorizationSessionsCommand;
        await ((IAsyncRelayCommand)command).ExecuteAsync(null);
        if (!everywhere && others == 0) Assert.Null(presented);
        else
        {
            Assert.Contains(everywhere ? "3 listed sessions" : "2 listed sessions", presented!.Message);
            Assert.Contains(everywhere ? "including this one" : "stay signed in here", presented.Message);
        }
        if (confirm && presented != null)
            Assert.Equal(everywhere ? "RevokeAllAuthorizationSessionsAsync" : "RevokeOtherAuthorizationSessionsAsync", Assert.Single(calls));
        else Assert.Empty(calls);
    }
}
