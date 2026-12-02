using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using System.Windows.Input;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public class LoginPageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private readonly IAuthService _authService;
        private readonly INavigationService _navigationService;
        private readonly IWindowManagerService _windowManagerService;
        private int _signInAttempt;
        private bool _isSigningIn;
        private string _errorMessage = string.Empty;

        public string ErrorMessage
        {
            get => _errorMessage;

            private set
            {
                if (SetProperty(ref _errorMessage, value))
                    OnPropertyChanged(nameof(HasError));
            }
        }

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

        public LoginPageViewModel(IAuthService authService, INavigationService navigationService, IWindowManagerService windowManagerService)
        {
            _authService = authService;
            _navigationService = navigationService;
            _windowManagerService = windowManagerService;
            SignInCommand = new AsyncRelayCommand(SignInAsync);
            CancelSignInCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(CancelSignIn);
        }

        public ICommand SignInCommand { get; }

        public ICommand CancelSignInCommand { get; }

        public bool IsSigningIn
        {
            get => _isSigningIn;
            private set => SetProperty(ref _isSigningIn, value);
        }

        private async Task SignInAsync()
        {
            var attempt = Interlocked.Increment(ref _signInAttempt);
            ErrorMessage = string.Empty;
            IsSigningIn = true;

            try
            {
                string backendToken = await _authService.SignInAsync();

                if (attempt != Volatile.Read(ref _signInAttempt))
                    return;

                if (!string.IsNullOrEmpty(backendToken))
                {
                    _navigationService.NavigateTo(Enums.NavigationPageKeys.ShellPage);
                    _windowManagerService.BringToForeground();
                }
                else
                {
                    ErrorMessage = "Sign-in did not complete. Check that your GAIA server is available, then try again and finish signing in in your browser.";
                }
            }
            catch (TimeoutException)
            {
                if (attempt == Volatile.Read(ref _signInAttempt))
                    ErrorMessage = "The browser sign-in window expired. Start sign-in again from this app.";
            }
            catch (InvalidDataException)
            {
                if (attempt == Volatile.Read(ref _signInAttempt))
                    ErrorMessage = "GAIA could not verify the saved server. Choose Change server to review its address.";
            }
            catch (Exception)
            {
                if (attempt == Volatile.Read(ref _signInAttempt))
                    ErrorMessage = "Sign-in could not start. Check your connection to GAIA and try again.";
            }
            finally
            {
                if (attempt == Volatile.Read(ref _signInAttempt))
                {
                    IsSigningIn = false;
                }
            }
        }

        private void CancelSignIn()
        {
            Interlocked.Increment(ref _signInAttempt);
            _authService.CancelSignIn();
            ErrorMessage = string.Empty;
            IsSigningIn = false;
        }
    }
}
