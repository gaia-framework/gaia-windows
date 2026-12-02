using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Voice;
using System.Reflection;

namespace GaiaDesktop.Tests;

public sealed class VoicePresentationClipboardCompositionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ComposedPasteFollowsReadyStateAndNeverReadsClipboardBeforeReady(bool standalone)
    {
        var clipboard = new EmptyClipboard();
        using var presentation = Create(standalone, clipboard);
        var input = presentation.Live.Input;

        Assert.False(input.PasteCommand.CanExecute(null));
        await input.PasteCommand.ExecuteAsync(null);

        Assert.Equal(0, clipboard.Reads);
        input.Bind(null, "session", true);

        Assert.True(input.AttachCommand.CanExecute(null));
        Assert.True(input.PasteCommand.CanExecute(null));
        input.Bind(null, "session", false);

        Assert.False(input.PasteCommand.CanExecute(null));
        await input.PasteCommand.ExecuteAsync(null);

        Assert.Equal(0, clipboard.Reads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ComposedPasteUsesTheSuppliedClipboardAndLeavesEmptyClipboardUnchanged(bool standalone)
    {
        var clipboard = new EmptyClipboard();
        using var presentation = Create(standalone, clipboard);
        var input = presentation.Live.Input;
        input.Bind(null, "session", true);
        await input.PasteCommand.ExecuteAsync(null);

        Assert.Equal(1, clipboard.Reads);
        Assert.Empty(input.Images);
        Assert.Equal("", input.Error);
        Assert.False(input.Busy);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    public async Task ComposedPasteRemainsFencedWhenImageServicesAreUnavailable(bool standalone, bool hasData, bool hasFiles)
    {
        var clipboard = new EmptyClipboard();
        using var presentation = Create(standalone, clipboard, hasData, hasFiles);
        var input = presentation.Live.Input;
        input.Bind(null, "session", true);

        Assert.False(input.PasteCommand.CanExecute(null));
        await input.PasteCommand.ExecuteAsync(null);

        Assert.Equal(0, clipboard.Reads);
        Assert.Empty(input.Images);
    }

    private static Presentation Create(
        bool standalone,
        EmptyClipboard clipboard,
        bool hasData = true,
        bool hasFiles = true)
    {
        var type = standalone ? typeof(VoiceChatViewModel) : typeof(ChatPageViewModel);
        var constructor = Assert.Single(type.GetConstructors());
        var arguments = constructor.GetParameters().Select(parameter =>
        {
            if (parameter.ParameterType == typeof(IWindowsClipboardService))
                return clipboard;

            if (parameter.ParameterType == typeof(IImageFileService))
                return hasFiles ? DispatchProxy.Create(parameter.ParameterType, typeof(InertDependency)) : null;

            if (parameter.ParameterType == typeof(IVoiceSessionDataService))
                return hasData ? DispatchProxy.Create(parameter.ParameterType, typeof(InertDependency)) : null;

            if (parameter.HasDefaultValue)
                return parameter.DefaultValue;

            Assert.True(parameter.ParameterType.IsInterface);

            return DispatchProxy.Create(parameter.ParameterType, typeof(InertDependency));
        }).ToArray();
        var owner = constructor.Invoke(arguments);
        var live = owner is VoiceChatViewModel voice ? voice.LiveCall : ((ChatPageViewModel)owner).LiveCall;

        return new(owner, live);
    }

    private sealed class Presentation(object owner, LiveCallViewModel live) : IDisposable
    {
        public LiveCallViewModel Live { get; } = live;

        public void Dispose()
        {
            Live.Dispose();

            if (owner is IDisposable disposable)
                disposable.Dispose();
        }
    }

    // These constructor dependencies never connect to a session, device, service or provider.
    public class InertDependency : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var type = targetMethod!.ReturnType;

            if (type == typeof(void))
                return null;

            if (type == typeof(Task))
                return Task.CompletedTask;

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var valueType = type.GenericTypeArguments[0];
                var value = valueType.IsValueType ? Activator.CreateInstance(valueType) : null;

                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(valueType).Invoke(null, [value]);
            }

            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }

    private sealed class EmptyClipboard : IWindowsClipboardService
    {
        public int Reads { get; private set; }

        public Task<byte[]?> GetImageFromClipboardAsPngAsync()
        {
            Reads++;

            return Task.FromResult<byte[]?>(null);
        }

        public Task<byte[]?> GetImageFromClipboardAsync() => throw new NotSupportedException();

        public void CopyToClipboard(string text) => throw new NotSupportedException();

        public void CopyToClipboard(ChatMessageDto message) => throw new NotSupportedException();
    }
}
