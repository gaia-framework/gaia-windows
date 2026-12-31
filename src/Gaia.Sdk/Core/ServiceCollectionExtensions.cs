using Gaia.Sdk.Assistants;
using Gaia.Sdk.Auth;
using Gaia.Sdk.ConnectedDevices;
using Gaia.Sdk.Conversations;
using Gaia.Sdk.Images;
using Gaia.Sdk.Integrations;
using Gaia.Sdk.Media;
using Gaia.Sdk.Models;
using Gaia.Sdk.Memories;
using Gaia.Sdk.Notifications;
using Gaia.Sdk.Prompts;
using Gaia.Sdk.Realtime;
using Gaia.Sdk.Voice;
using Gaia.Sdk.RealtimeMedia;
using Gaia.Sdk.Runs;
using Gaia.Sdk.Subagents;
using Gaia.Sdk.Speech;
using Gaia.Sdk.Tools;
using Gaia.Sdk.Users;
using Microsoft.Extensions.DependencyInjection;

namespace Gaia.Sdk.Core;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddGaiaSdk(this IServiceCollection services, bool selfHosted = false)
    {
        if (selfHosted)
            services.AddSingleton(_ => new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }));
        else
            services.AddSingleton<HttpClient>();
        services.AddSingleton<Gaia.Sdk.Authentication.WebSocketRenewalFactory>();
        services.AddSingleton<Gaia.Sdk.Protocol.GaiaProtocolClient>();
        services.AddSingleton<IAuthClient, AuthClient>();
        services.AddSingleton<IAuthorizationSessionsClient, AuthorizationSessionsClient>();
        services.AddSingleton<IAccountAccessClient, AccountAccessClient>();
        services.AddSingleton<IConnectedDevicesClient, ConnectedDevicesClient>();
        services.AddSingleton<IAssistantsClient, AssistantsClient>();
        services.AddSingleton<IConversationsClient, ConversationsClient>();
        services.AddSingleton<IImagesClient, ImagesClient>();
        services.AddSingleton<GoogleIntegrationTransport>();
        services.AddSingleton<IIntegrationsClient>(provider => new IntegrationsClient(
            provider.GetRequiredService<GoogleIntegrationTransport>().Client,
            provider.GetRequiredService<IGaiaEndpointProvider>(), provider.GetRequiredService<IGaiaTokenProvider>(),
            provider.GetRequiredService<IGaiaAuthRefreshHandler>()));
        services.AddSingleton(provider => new Gaia.Sdk.Integrations.Desk.DeskClient(
            provider.GetRequiredService<GoogleIntegrationTransport>().Client,
            provider.GetRequiredService<IGaiaEndpointProvider>(),
            provider.GetRequiredService<IGaiaTokenProvider>(),
            provider.GetRequiredService<IGaiaAuthRefreshHandler>()));
        services.AddSingleton<IMediaClient, MediaClient>();
        services.AddSingleton<MediaCreationTransport>();
        services.AddSingleton(provider => new MediaCreationClient(
            provider.GetRequiredService<MediaCreationTransport>().Client,
            provider.GetRequiredService<IGaiaEndpointProvider>(),
            provider.GetRequiredService<IGaiaTokenProvider>(),
            provider.GetRequiredService<IGaiaAuthRefreshHandler>()));
        services.AddSingleton<IModelsClient, ModelsClient>();
        services.AddSingleton<IMemoriesClient, MemoriesClient>();
        services.AddSingleton<Gaia.Sdk.Identity.IdentityClient>();
        services.AddSingleton<Gaia.Sdk.Insights.InsightsClient>();
        services.AddSingleton<Gaia.Sdk.Activity.ActivityClient>();
        services.AddSingleton<INotificationsClient, NotificationsClient>();
        services.AddSingleton<IPromptsClient, PromptsClient>();
        services.AddSingleton<Gaia.Sdk.Projects.ProjectsClient>();
        services.AddSingleton<Gaia.Sdk.Watchers.IWatchersService, Gaia.Sdk.Watchers.WatchersClient>();
        services.AddSingleton<Gaia.Sdk.Workflows.WorkflowsClient>();
        services.AddSingleton<Gaia.Sdk.Contracts.Services.Tasks.IScheduledTasksService, Gaia.Sdk.Tasks.ScheduledTasksClient>();
        services.AddSingleton<IRealtimeClient, RealtimeClient>();
        services.AddSingleton<IVoiceClient, VoiceClient>();
        services.AddSingleton<IRealtimeMediaClient, RealtimeMediaClient>();
        services.AddSingleton<Gaia.Sdk.Contracts.Services.ConnectedDevices.IRealtimeMediaService>(provider => provider.GetRequiredService<IRealtimeMediaClient>());
        services.AddSingleton<IRunsClient, RunsClient>();
        services.AddSingleton<Gaia.Sdk.Code.CodeSessionsClient>();
        services.AddSingleton<Gaia.Sdk.Computers.ComputersClient>();
        services.AddSingleton<Gaia.Sdk.Computers.WorkspaceGuiClient>();
        services.AddSingleton<ISubagentsClient, SubagentsClient>();
        services.AddSingleton<IAgentTeamsClient, AgentTeamsClient>();
        services.AddSingleton<ISpeechClient, SpeechClient>();
        services.AddSingleton<IToolsClient, ToolsClient>();
        services.AddSingleton<IUsersClient, UsersClient>();

        return services;
    }
}

internal sealed class GoogleIntegrationTransport : IDisposable
{
    public HttpClient Client { get; } = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(120)
    };

    public void Dispose() => Client.Dispose();
}

internal sealed class MediaCreationTransport : IDisposable
{
    public HttpClient Client { get; } = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromMinutes(30)
    };

    public void Dispose() => Client.Dispose();
}
