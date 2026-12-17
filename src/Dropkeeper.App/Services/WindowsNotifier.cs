using System.Text;
using Dropkeeper.Core.Storage;

namespace Dropkeeper.App.Services;

/// <summary>
/// Shows a Windows toast through <c>powershell.exe</c> and the WinRT ToastNotificationManager, so the app
/// stays on the single <c>net10.0</c> target and needs no extra package. The script is a constant sent as
/// <c>-EncodedCommand</c>; the title and message travel on stdin as Base64 lines, so no text is ever
/// concatenated into a command line. Any failure is ignored.
/// </summary>
public sealed class WindowsNotifier(IProcessRunner runner) : INotifier
{
    private const string Script = """
        $lines = [Console]::In.ReadToEnd().Split([char]10)
        $title = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($lines[0].Trim()))
        $text = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($lines[1].Trim()))
        [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        $xml = [Windows.UI.Notifications.ToastNotificationManager]::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText02)
        $nodes = $xml.GetElementsByTagName('text')
        [void]$nodes.Item(0).AppendChild($xml.CreateTextNode($title))
        [void]$nodes.Item(1).AppendChild($xml.CreateTextNode($text))
        [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('Dropkeeper').Show([Windows.UI.Notifications.ToastNotification]::new($xml))
        """;

    private static readonly string EncodedScript = Convert.ToBase64String(Encoding.Unicode.GetBytes(Script));

    public void Show(string title, string message) => _ = ShowAsync(title, message);

    private async Task ShowAsync(string title, string message)
    {
        try
        {
            var stdin = Base64(title) + "\n" + Base64(message) + "\n";
            await runner.RunAsync(
                "powershell.exe",
                ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-EncodedCommand", EncodedScript],
                stdin);
        }
        catch (Exception)
        {
            // PowerShell missing or blocked: notifications are optional.
        }
    }

    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
}
