using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.WinUI.Services.System;
using System;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace GaiaDesktop.Services.WinUI.FileManagement
{
    public sealed class FileService : IFileService
    {
        private readonly IWindowHandleService _windowHandleService;

        public FileService(IWindowHandleService windowHandleService)
        {
            _windowHandleService = windowHandleService;
        }

        public async Task SaveToFileAsync(string filename, string data)
        {
            var savePicker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = filename,
            };

            InitializeWithWindow.Initialize(savePicker, _windowHandleService.GetWindowHandle());
            savePicker.FileTypeChoices.Add("Plain Text", new List<string> { ".txt" });

            var file = await savePicker.PickSaveFileAsync();

            if (file == null)
            {
                return;
            }

            CachedFileManager.DeferUpdates(file);
            await FileIO.WriteTextAsync(file, data);
            await CachedFileManager.CompleteUpdatesAsync(file);
        }

        public async Task SaveStreamToFileAsync(
            string filename,
            string extension,
            Func<global::System.IO.Stream, global::System.Threading.CancellationToken, Task> write,
            global::System.Threading.CancellationToken cancellationToken = default)
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = filename
            };

            picker.FileTypeChoices.Add("File", new List<string> { extension });
            InitializeWithWindow.Initialize(picker, _windowHandleService.GetWindowHandle());

            var file = await picker.PickSaveFileAsync();

            cancellationToken.ThrowIfCancellationRequested();

            if (file == null)
                return;

            CachedFileManager.DeferUpdates(file);

            try
            {
                using var transaction = await file.OpenTransactedWriteAsync().AsTask(cancellationToken);

                transaction.Stream.Size = 0;

                using var output = transaction.Stream.AsStreamForWrite();

                await write(output, cancellationToken);
                await output.FlushAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync().AsTask(cancellationToken);
            }
            finally
            {
                await CachedFileManager.CompleteUpdatesAsync(file);
            }
        }
    }
}
