using CommunityToolkit.Mvvm.ComponentModel;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Settings;

namespace GaiaDesktop.Shared.ViewModels.Dialogs;

public sealed class ImageToolsDialogViewModel(ToolsSettingsPageViewModel tools, IUserSettingsService settings) : ObservableObject
{
    public ToolFunctionSelectionViewModel? Generation { get; private set; }
    public ToolFunctionSelectionViewModel? Editing { get; private set; }
    public ToolFunctionSelectionViewModel? Layering { get; private set; }
    public bool LayeringAvailable => Layering != null;
    public ToolFunctionSelectionViewModel? Video { get; private set; }
    public ToolFunctionSelectionViewModel? Music { get; private set; }
    public bool MusicAvailable => Music != null;
    public bool VideoAvailable => Video != null;
    public bool GenerationAvailable => Generation != null;
    public bool EditingAvailable => Editing != null;
    public bool IsLoading { get; private set; } = true;
    public string ErrorMessage { get; private set; } = "";
    public bool HasError => ErrorMessage.Length > 0;
    public bool HasLoadError { get; private set; }
    public bool ToolsEnabled
    {
        get => settings.Get<bool>(UserSettings.ToolsEnabled);
        set { settings.Set(UserSettings.ToolsEnabled, value); OnPropertyChanged(); }
    }
    public async Task LoadAsync()
    {
        IsLoading = true;
        OnPropertyChanged(nameof(IsLoading));
        try
        {
            await tools.LoadAsync();
            var functions = tools.VisibleGroups.SelectMany(group => group.Functions).ToList();
            Generation = functions.FirstOrDefault(function => function.FunctionName == "generate_image");
            Music = functions.FirstOrDefault(function => function.FunctionName == "generate_music");
            Video = functions.FirstOrDefault(function => function.FunctionName == "generate_video");
            Editing = functions.FirstOrDefault(function => function.FunctionName == "edit_image");
            Layering = functions.FirstOrDefault(function => function.FunctionName == "layerize_image");
            HasLoadError = tools.HasError;
            if (tools.HasError)
                ErrorMessage = tools.ErrorMessage;
            else if (Generation == null || Editing == null || Video == null)
                ErrorMessage = "Some media tools are unavailable on this server. Disabled options cannot be enabled here.";
            else
                ErrorMessage = "";
        }
        catch (Exception)
        {
            HasLoadError = true;
            Generation = null;
            Editing = null;
            Layering = null;
            Video = null;
            Music = null;
            ErrorMessage = "Media tools could not load. Try again when the server is available.";
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(string.Empty);
        }
    }
}
