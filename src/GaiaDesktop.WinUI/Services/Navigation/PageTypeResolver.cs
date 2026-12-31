using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.WinUI.Views.Pages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Services.Navigation
{
    public class PageTypeResolver : IPageTypeResolver
    {
        public Type GetPageType(NavigationPageKeys pageKey)
        {
            switch (pageKey)
            {
                case NavigationPageKeys.ChatPage:
                    return typeof(ChatPage);
                case NavigationPageKeys.SettingsPage:
                    return typeof(SettingsPage);
                case NavigationPageKeys.AccountAccessPage:
                    return typeof(AccountAccessPage);
                case NavigationPageKeys.IntegrationsSettingsPage:
                    return typeof(IntegrationsSettingsPage);
                case NavigationPageKeys.ToolsSettingsPage:
                    return typeof(ToolsSettingsPage);
                case NavigationPageKeys.PromptsPage:
                    return typeof(PromptsPage);
                case NavigationPageKeys.KnowledgePage:
                    return typeof(KnowledgePage);
                case NavigationPageKeys.SpeechPage:
                    return typeof(SpeechPage);
                case NavigationPageKeys.ComputersPage:
                    return typeof(ComputersPage);
                case NavigationPageKeys.CodePage:
                    return typeof(CodePage);
                case NavigationPageKeys.IdentityPage:
                    return typeof(IdentityPage);
                case NavigationPageKeys.AgentTeamsPage:
                    return typeof(AgentTeamsPage);
                case NavigationPageKeys.ProjectsPage:
                    return typeof(ProjectsPage);
                case NavigationPageKeys.InsightsPage:
                    return typeof(InsightsPage);
                case NavigationPageKeys.ActivityPage:
                    return typeof(ActivityPage);
                case NavigationPageKeys.WatchersPage:
                    return typeof(WatchersPage);
                case NavigationPageKeys.WorkflowsPage:
                    return typeof(WorkflowsPage);
                case NavigationPageKeys.TasksPage:
                    return typeof(TasksPage);
                case NavigationPageKeys.AssistantsPage:
                    return typeof(AssistantsPage);
                case NavigationPageKeys.ChatsPage:
                    return typeof(ChatsPage);
                case NavigationPageKeys.LibraryPage:
                    return typeof(ImagesPage);
                case NavigationPageKeys.ConnectedDevicesPage:
                    return typeof(ConnectedDevicesPage);
                case NavigationPageKeys.NotificationsPage:
                    return typeof(NotificationsPage);
                case NavigationPageKeys.ShellPage:
                    return typeof(ShellPage);
                case NavigationPageKeys.VoiceChatPage:
                    return typeof(VoiceChatPage);
                case NavigationPageKeys.MainPage:
                    return typeof(MainWindow);
                case NavigationPageKeys.LoginPage:
                    return typeof(LoginPage);
                default:
                    throw new NotImplementedException("Page type not implemented for the given key.");
            }
        }
    }
}
