using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using GaiaDesktop.Shared.Models.Media;

namespace GaiaDesktop.WinUI.Controls;

/// <summary>Only delivery/decoder completion hides this status, never a message or URL update.</summary>
public sealed partial class MediaLoadingIndicator : UserControl
{
    private bool _loading = true;
    private object? _boundIdentity;
    public MediaLoadingIndicator()
    {
        InitializeComponent();
        DataContextChanged += (_, args) =>
        {
            var identity = MediaPresentationIdentity.Resolve(args.NewValue);
            if (Equals(_boundIdentity, identity)) return;
            _boundIdentity = identity;
            Start();
        };
    }
    public void Start()
    {
        _loading = true;
        StatusLabel.Text = "Loading media…";
        Visibility = Visibility.Visible;
        Progress.Visibility = Visibility.Visible;
        Progress.IsActive = IsLoaded;
    }
    public void Complete()
    {
        _loading = false;
        Progress.IsActive = false;
        Visibility = Visibility.Collapsed;
    }
    public void Fail()
    {
        _loading = false;
        Progress.IsActive = false;
        Progress.Visibility = Visibility.Collapsed;
        StatusLabel.Text = "Media unavailable";
        Visibility = Visibility.Visible;
    }
    private void IndicatorLoaded(object sender, RoutedEventArgs e) => Progress.IsActive = _loading;
    private void IndicatorUnloaded(object sender, RoutedEventArgs e) => Progress.IsActive = false;
}
