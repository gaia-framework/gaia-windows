namespace GaiaDesktop.Shared.Models.Dialogs
{
    public sealed class DeleteConfirmationRequest
    {
        public DeleteConfirmationRequest(
            string title,
            string message,
            string confirmButtonText = "Delete",
            Func<Task<string?>>? confirmAsync = null)
        {
            Title = title;
            Message = message;
            ConfirmButtonText = confirmButtonText;
            ConfirmAsync = confirmAsync;
        }

        public string Title { get; }

        public string Message { get; }

        public string ConfirmButtonText { get; }
        public Func<Task<string?>>? ConfirmAsync { get; }
    }
}
