using System;
using Windows.Storage;
using Gaia.Sdk.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using GaiaDesktop.Shared.Services.Chat;
using GaiaDesktop.Shared.Services.Image;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Services.Speech;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Services.Chat;
using GaiaDesktop.Services.Image;
using GaiaDesktop.Services.Media;
using GaiaDesktop.Services.Speech;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.WinUI.Factories;
using GaiaDesktop.Shared.Factories;
using GaiaDesktop.Services.Tools;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Factories.ViewModels;
using GaiaDesktop.Shared.Builders;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.Mappers.ViewModels;
using GaiaDesktop.Shared.Mappers.Interfaces;
using GaiaDesktop.Services.Common;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Common.Navigation;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.WinUI.Services.Voice;
using GaiaDesktop.Services.Audio;
using GaiaDesktop.Services.WinUI.Logging;
using GaiaDesktop.Services.WinUI.Settings;
using GaiaDesktop.Services.WinUI.Dispatching;
using GaiaDesktop.Services.WinUI.System;
using GaiaDesktop.Services.WinUI.Notification;
using GaiaDesktop.Services.WinUI.Audio;
using GaiaDesktop.Services.WinUI.FileManagement;
using GaiaDesktop.WinUI.Services.Navigation;
using GaiaDesktop.Services.WinUI.Navigation;
using GaiaDesktop.Services.WinUI.Dialogs;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Authentication;
using GaiaDesktop.Services.Authentication;
using GaiaDesktop.Services.WinUI.Authentication;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Services.Conversations;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Services.Models;
using GaiaDesktop.Shared.Services.Assistants;
using GaiaDesktop.Services.Assistants;
using GaiaDesktop.Shared.Services.Integrations;
using GaiaDesktop.Services.Integrations;
using GaiaDesktop.Shared.Services.Prompts;
using GaiaDesktop.Services.Prompts;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Services.Notifications;
using GaiaDesktop.Shared.Services.Runs;
using GaiaDesktop.Services.Runs;
using GaiaDesktop.Shared.Services.Session;
using GaiaDesktop.Services.Session;
using GaiaDesktop.Services.Voice;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using GaiaDesktop.Services.ConnectedDevices;
using GaiaDesktop.Services.Memories;
using GaiaDesktop.Shared.Services.Memories;
using GaiaDesktop.Shared.ViewModels.Settings;
using GaiaDesktop.Services.WinUI.ConnectedDevices;
using GaiaDesktop.WinUI.Services.Tray;
using GaiaDesktop.WinUI.ViewModels;

namespace GaiaDesktop.WinUI.Services
{
    public static class ServiceConfiguration
    {
        internal static bool UsesReleaseProtocol()
        {
            using var settings = (ConfigurationRoot)new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("Configuration/appsettings.json").Build();
            return string.Equals(settings["Desktop:LaunchProtocol"], "gaiadesktop", StringComparison.OrdinalIgnoreCase);
        }

        public static IHost BuildServiceHost(Action<IServiceCollection>? configure = null)
        {
            var builder = new HostBuilder().ConfigureAppConfiguration((hostContext, config) =>
            {
                config.SetBasePath(AppContext.BaseDirectory);
                config.AddJsonFile("Configuration/appsettings.json", optional: false, reloadOnChange: true);
            }).ConfigureServices((hostContext, services) =>
            {
                ConfigureServices(services, hostContext.Configuration);
                configure?.Invoke(services);
            }).UseConsoleLifetime();

            return builder.Build();
        }

        /// <summary>
                ///Configure services for dependency injection
                /// </summary>
                /// <param name = "services"></param>
                /// <param name = "appsettings"></param>
                private static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
        {
            services.AddSingleton<VoiceRoomAudioFactory>();
            services.AddTransient<ILiveCamera, LiveCamera>();
            services.AddSingleton<IVoiceRoomAudioFactory>(provider => provider.GetRequiredService<VoiceRoomAudioFactory>());
            services.AddSingleton<ILoggerService, NLogService>();
            services.AddSingleton<IAppNotificationService, AppNotificationService>();
            // App Configuration
            services.AddSingleton<DesktopServerSelection>();
            services.AddSingleton<IAppSettingsService, AppSettingsService>();
            services.AddLogging(builder =>
            {
                builder.AddConsole();
                builder.AddDebug();
            });
            // Event Aggregators
            services.AddSingleton<IEventAggregator, EventAggregator>();
            services.AddSingleton<IGenericEventAggregator, GenericEventAggregator>();
            // Factories
            services.AddSingleton<IDialogFactory, DialogFactory>();
            services.AddSingleton<IPageTypeResolver, PageTypeResolver>();
            services.AddSingleton<IEditChatDialogViewModelFactory, EditChatDialogViewModelFactory>();
            services.AddSingleton<IEditAssistantDialogViewModelFactory, EditAssistantDialogViewModelFactory>();
            services.AddSingleton<IChatMessageViewModelFactory, ChatMessageViewModelFactory>();
            services.AddSingleton<IChatSettingsFactory, ChatSettingsFactory>();
            // Mappers
            services.AddSingleton<IChatMessageViewModelMapper, ChatMessageViewModelMapper>();
            // Services
            services.AddSingleton<IWindowHandleService, WindowHandleService>();
            services.AddSingleton<IWindowManagerService, WindowManagerService>();
            services.AddSingleton<IGaiaEndpointProvider, GaiaSdkEndpointProvider>();
            services.AddSingleton<GaiaDesktop.Services.Authentication.AuthorizationState>();
            services.AddSingleton<IGaiaTokenProvider, GaiaSdkTokenProvider>();
            services.AddSingleton<IGaiaAuthRefreshHandler, GaiaSdkAuthRefreshHandler>();
            services.AddGaiaSdk(true);
            services.AddSingleton<OAuthDesktopLoginService>();
            services.AddSingleton<IAccountAccessService, AccountAccessService>();
            services.AddSingleton<ITokenStorageService, TokenStorageService>();
            services.AddSingleton(_ => new GaiaDesktop.Shared.Models.Integrations.McpAuthorization(configuration["Desktop:McpOAuthProtocol"] ?? "com.gaiaframework.desktop"));
            services.AddSingleton<IDeepLinkService, DeepLinkService>();
            services.AddSingleton<IModelService, ModelService>();
            services.AddSingleton<IUserSettingsService, UserSettingsService>();
            services.AddSingleton<IAuthService, AuthService>();
            services.AddSingleton<INavigationService, NavigationService>();
            services.AddSingleton<IChatPageNavigationService, ChatPageNavigationService>();
            services.AddSingleton<IDispatcherService, DispatcherService>();
            services.AddSingleton<IToolService, ToolService>();
            services.AddSingleton<GaiaDesktop.Shared.Models.Chat.Interactive.IAnswerStateClient, GaiaDesktop.Services.Chat.AnswerStateClient>();
            services.AddTransient<GaiaDesktop.Shared.Models.Chat.Interactive.InteractiveSession>();
            services.AddSingleton<GaiaDesktop.Services.Chat.AnswerResources>();
            services.AddSingleton<IIntegrationsService, IntegrationsService>();
            services.AddSingleton<IUriLauncherService, UriLauncherService>();
            services.AddSingleton<IFileDownloadService, FileDownloadService>();
            services.AddSingleton<IImageFileService, ImageFileService>();
            services.AddSingleton<IFileService, FileService>();
            services.AddSingleton<IFolderService<StorageFolder>, FolderService>();
            services.AddSingleton<IDialogService, DialogService>();
            services.AddHttpClient<IFileDownloadService, FileDownloadService>();
            services.AddSingleton<IChatFileService, ChatFileService>();
            services.AddSingleton<IImageGenerationService, GaiaImageService>();
            services.AddSingleton<IImageService, ImageService>();
            services.AddSingleton<IMediaService, MediaService>();
            services.AddSingleton<GaiaDesktop.Shared.Services.Media.IMediaImageService, GaiaDesktop.Services.Media.MediaImageService>();
            services.AddSingleton<GaiaDesktop.Shared.Services.Image.IImageCapabilitiesService, GaiaDesktop.Services.Image.ImageCapabilitiesService>();
            services.AddSingleton<IWindowsClipboardService, WindowsClipboardService>();
            services.AddSingleton<IAudioRecorderService, AudioRecorderService>();
            services.AddSingleton<IInAppNotificationService, InAppNotificationService>();
            services.AddSingleton<IWindowsPushChannelService, WindowsPushChannelService>();
            services.AddSingleton<IAudioMediaPlayerService, AudioMediaPlayerService>();
            services.AddSingleton<ISpeechService, SpeechService>();
            services.AddTransient<IMessageReadAloudService, MessageReadAloudService>();
            services.AddSingleton<IModelManagerService, ModelManagerService>();
            services.AddTransient<IAudioCommunicationsCapture, CommunicationsAudioCapture>();
            services.AddTransient<IAudioSessionService, AudioSessionService>();
            services.AddSingleton<IRunService, RunService>();
            services.AddSingleton<RunExperienceService>();

            services.AddSingleton<GaiaDesktop.Shared.Services.Subagents.ISubagentsService, GaiaDesktop.Services.Subagents.SubagentsService>();
            services.AddSingleton<IConversationService, ConversationService>();
            services.AddSingleton<INotificationService, NotificationService>();
            services.AddSingleton(provider => (IInsightUpdates)provider.GetRequiredService<INotificationService>());
            services.AddSingleton<IUserSessionService, UserSessionService>();
            services.AddSingleton<IConnectedDevicesService, ConnectedDevicesService>();
            services.AddSingleton<IMemoryService, MemoryService>();
            services.AddSingleton<ILocalAgentStartOptionsProvider, LocalAgentStartOptionsProvider>();
            services.AddSingleton<ILocalAgentProcessService, LocalAgentProcessService>();
            services.AddSingleton<ILocalAgentStartupTaskService, LocalAgentStartupTaskService>();
            services.AddSingleton<ITrayIconService, TrayIconService>();
            services.AddSingleton<IVoiceService, VoiceService>();
            services.AddSingleton<IRealtimeProviderService, RealtimeProviderService>();
            services.AddSingleton<IRealtimeVoiceSessionService, RealtimeVoiceSessionService>();
            services.AddSingleton<VoiceMessageReplayService>();
            services.AddSingleton<IVoiceSessionDataService, VoiceSessionDataService>();
            services.AddSingleton<IInsightOfferPlayer, WindowsInsightOfferPlayer>();
            services.AddSingleton<InsightVoiceOffer>();
            services.AddSingleton<IVoiceCallCoordinator, VoiceCallCoordinator>();
            services.AddSingleton<IVoiceSessionManager>(serviceProvider => serviceProvider.GetRequiredService<VoiceChatViewModel>());
            services.AddSingleton<IVoiceCompanionWindowService, VoiceCompanionWindowService>();
            services.AddSingleton<IAssistantService, AssistantService>();
            services.AddSingleton<IPromptsService, PromptsService>();
            services.AddSingleton<IDefaultPromptResolver, DefaultPromptResolver>();
            services.AddSingleton<IXamlRootProvider, XamlRootProvider>();
            services.AddSingleton<IGithubInstallationsDialogService, GithubInstallationsDialogService>();
            // Transformers
            // Builders
            services.AddSingleton<DefaultChatRequestBuilder>();
            services.AddSingleton<IChatRequestBuilderFactory, ChatRequestBuilderFactory>();
            // View Models
            services.AddTransient<ChatPageViewModel>();
            services.AddHttpClient<GaiaDesktop.Shared.ViewModels.Companion.ICompanionDirectionService,
                GaiaDesktop.Services.Voice.CompanionDirectionService>();
            services.AddSingleton<GaiaDesktop.Shared.ViewModels.Companion.CompanionViewModel>();
            services.AddTransient<NotificationsPageViewModel>();
            services.AddTransient<SettingsPageViewModel>();
            services.AddTransient<AccountAccessPageViewModel>();
            services.AddTransient<IntegrationsSettingsPageViewModel>();
            services.AddSingleton<IntegrationPermissionWrites>();
            services.AddTransient<ToolsSettingsPageViewModel>();
            services.AddSingleton<GaiaDesktop.Shared.Models.Chat.ChatComposerDraftSession>();
            services.AddTransient<MemorySettingsViewModel>();
            services.AddTransient<IdentityJournalViewModel>();
            services.AddSingleton<TrayIconViewModel>();
            services.AddSingleton<ShellPageViewModel>();
            services.AddTransient<CodePageViewModel>();
            services.AddTransient<AssistantDialogViewModel>();
            services.AddTransient<AssistantsPageViewModel>();
            services.AddTransient<ChatsPageViewModel>();
            services.AddTransient<NewChatDialogViewModel>();
            services.AddTransient<PromptsPageViewModel>();
            services.AddTransient<TasksPageViewModel>();
            services.AddTransient<WatchersPageViewModel>();
            services.AddTransient<GaiaDesktop.Shared.ViewModels.Insights.InsightsViewModel>();
            services.AddTransient<GaiaDesktop.Shared.ViewModels.Activity.ActivityViewModel>();
            services.AddTransient<GaiaDesktop.Shared.ViewModels.Desk.DeskViewModel>();
            services.AddSingleton<GaiaDesktop.Shared.Models.Integrations.MailScheduleLookup>();
            services.AddTransient<WorkflowsPageViewModel>();
            services.AddTransient<LibraryPageViewModel>();
            services.AddSingleton<GaiaDesktop.Shared.ViewModels.Media.VideoRenderService>();
            services.AddSingleton<GaiaDesktop.Shared.ViewModels.Media.MusicRenderService>();
            services.AddTransient<NewImageDialogViewModel>();
            services.AddSingleton<VoiceChatViewModel>();
            services.AddTransient<LoginPageViewModel>();
            services.AddTransient<PromptsPageViewModel>();
        }
    }
}
