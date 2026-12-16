// The app's clipboard, so that a text box's Ctrl+C, Ctrl+X and Ctrl+V work from a USB keyboard as they do on a PC. The
// console has no clipboard that titles share, so it's the app's own: it lasts as long as the app runs.
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace Adk360.Platform;

sealed class AppClipboard : IClipboard
{
    IAsyncDataTransfer data;

    public Task ClearAsync()
    {
        data?.Dispose();
        data = null;
        return Task.CompletedTask;
    }

    public Task SetDataAsync(IAsyncDataTransfer dataTransfer)
    {
        if (!ReferenceEquals(dataTransfer, data))
            data?.Dispose();
        data = dataTransfer;
        return Task.CompletedTask;
    }

    public Task FlushAsync() => Task.CompletedTask;
    public Task<IAsyncDataTransfer> TryGetDataAsync() => Task.FromResult(data);
    public Task<IAsyncDataTransfer> TryGetInProcessDataAsync() => Task.FromResult(data);
}
