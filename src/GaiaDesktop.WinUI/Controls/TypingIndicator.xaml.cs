using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Controls
{
    public sealed partial class TypingIndicator : UserControl
    {
        private long _visibilityChangedToken;

        public TypingIndicator()
        {
            InitializeComponent();
        }

        private void TypingIndicator_Loaded(object sender, RoutedEventArgs e)
        {
            _visibilityChangedToken = RegisterPropertyChangedCallback(VisibilityProperty, OnVisibilityChanged);
            UpdateAnimationState();
        }

        private void TypingIndicator_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_visibilityChangedToken != 0)
            {
                UnregisterPropertyChangedCallback(VisibilityProperty, _visibilityChangedToken);
                _visibilityChangedToken = 0;
            }

            TypingStoryboard.Stop();
        }

        private static void OnVisibilityChanged(DependencyObject sender, DependencyProperty property)
        {
            ((TypingIndicator)sender).UpdateAnimationState();
        }

        private void UpdateAnimationState()
        {
            if (Visibility == Visibility.Visible)
            {
                TypingStoryboard.Begin();
                return;
            }

            TypingStoryboard.Stop();
        }
    }
}
