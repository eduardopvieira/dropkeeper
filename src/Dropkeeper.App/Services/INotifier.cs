namespace Dropkeeper.App.Services;

/// <summary>Desktop notification. Implementations never throw and never block the caller.</summary>
public interface INotifier
{
    void Show(string title, string message);
}
