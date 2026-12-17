using Dropkeeper.Core.Storage;

namespace Dropkeeper.App.Services;

/// <summary>Runs <c>notify-send</c>; a missing binary or a failing notification daemon is ignored.</summary>
public sealed class LinuxNotifier(IProcessRunner runner) : INotifier
{
    public void Show(string title, string message) => _ = ShowAsync(title, message);

    private async Task ShowAsync(string title, string message)
    {
        try
        {
            // "--" ends the options, so a text starting with "-" is never read as a flag.
            await runner.RunAsync("notify-send", ["--app-name=Dropkeeper", "--", title, message], null);
        }
        catch (Exception)
        {
            // No notify-send, or it failed: notifications are optional.
        }
    }
}
