using System.Text;
using Dropkeeper.Core.Storage;

namespace Dropkeeper.App.Services;

/// <summary>
/// Shows a Windows toast through Windows PowerShell and the WinRT ToastNotificationManager, so the app
/// stays on the single <c>net10.0</c> target and needs no extra package. PowerShell is started by its full
/// path in the system directory (never found through the search path), with plain flags only, and reads
/// the script from stdin (<c>-Command -</c>). The title and message travel inside that script as Base64
/// literals, decoded by the script itself, so no text is ever spliced into code or a command line.
/// The process is killed after <see cref="DefaultTimeout"/>; any failure is ignored.
/// </summary>
public sealed class WindowsNotifier(IProcessRunner runner, TimeSpan? timeout = null) : INotifier
{
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>One statement per line: <c>-Command -</c> runs stdin line by line.</summary>
    private const string Script = """
        $title = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($titleB64))
        $text = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($textB64))
        [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        $xml = [Windows.UI.Notifications.ToastNotificationManager]::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText02)
        $nodes = $xml.GetElementsByTagName('text')
        [void]$nodes.Item(0).AppendChild($xml.CreateTextNode($title))
        [void]$nodes.Item(1).AppendChild($xml.CreateTextNode($text))
        [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('Dropkeeper').Show([Windows.UI.Notifications.ToastNotification]::new($xml))
        """;

    internal static string PowerShellPath =>
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    internal static readonly string[] Arguments = ["-NoProfile", "-NonInteractive", "-Command", "-"];

    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    public void Show(string title, string message) => _ = ShowAsync(title, message);

    /// <summary>Never throws.</summary>
    internal async Task ShowAsync(string title, string message)
    {
        try
        {
            using var cts = new CancellationTokenSource(_timeout);
            await runner.RunAsync(PowerShellPath, Arguments, BuildStdin(title, message), cts.Token);
        }
        catch (Exception)
        {
            // PowerShell missing, blocked or stuck (killed at the timeout): notifications are optional.
        }
    }

    /// <summary>Base64 has only [A-Za-z0-9+/=], so the single-quoted literals cannot break out.</summary>
    internal static string BuildStdin(string title, string message) =>
        $"$titleB64 = '{Base64(title)}'\n$textB64 = '{Base64(message)}'\n{Script.ReplaceLineEndings("\n")}\n";

    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
}
