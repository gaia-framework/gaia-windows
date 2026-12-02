using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Services.Assistants;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.ViewModels.Dialogs;

namespace GaiaDesktop.Shared.Factories.ViewModels
{
    public interface IEditAssistantDialogViewModelFactory
    {
        Task<EditAssistantDialogViewModel> CreateAsync(Assistant assistant);
    }

    public sealed class EditAssistantDialogViewModelFactory : IEditAssistantDialogViewModelFactory
    {
        private readonly IAssistantService _assistantService;
        private readonly IModelManagerService _modelManagerService;
        private readonly IToolService _toolService;
        private readonly ILoggerService _loggerService;

        public EditAssistantDialogViewModelFactory(
            IAssistantService assistantService,
            IModelManagerService modelManagerService,
            IToolService toolService,
            ILoggerService loggerService)
        {
            _assistantService = assistantService;
            _modelManagerService = modelManagerService;
            _toolService = toolService;
            _loggerService = loggerService;
        }

        public Task<EditAssistantDialogViewModel> CreateAsync(Assistant assistant)
        {
            var viewModel = new EditAssistantDialogViewModel(
                _assistantService,
                _modelManagerService,
                _toolService,
                _loggerService);
            viewModel.Prepare(assistant);
            return Task.FromResult(viewModel);
        }
    }
}
