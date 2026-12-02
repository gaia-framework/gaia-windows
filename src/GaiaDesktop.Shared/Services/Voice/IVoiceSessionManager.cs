using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Voice
{
    public interface IVoiceSessionManager : INotifyPropertyChanged, IDisposable
    {
        string ConnectionStatus { get; set; }
        string Platform { get; set; }
        string MessageText { get; set; }
        string SessionInstructions { get; set; }
        string Transcript { get; set; }
        bool BackgroundModeEnabled { get; set; }
        bool CanConnect { get; }
        bool CanDisconnect { get; }
        bool CanSendMessage { get; }
        bool CanEditSessionConfiguration { get; }
        bool IsSessionActive { get; }
        bool ShowShellVoiceDock { get; }
        string BackgroundModeSummary { get; }
        string ShellStatusText { get; }
        string TranscriptPreview { get; }
        string CombinedMessagesText { get; }
        string CombinedAudioMessagesText { get; }
        ObservableCollection<string> Messages { get; }
        ObservableCollection<string> AudioMessages { get; }
        IAsyncRelayCommand StartSessionCommand { get; }
        IAsyncRelayCommand EndSessionCommand { get; }
        IAsyncRelayCommand SendMessageCommand { get; }
        IRelayCommand CopyMessagesCommand { get; }
        IRelayCommand CopyTranscriptCommand { get; }
        IRelayCommand CopyAudioMessagesCommand { get; }
        Task HandlePageNavigatedFromAsync();
    }
}
