using System.Text.Json;

namespace Dropkeeper.Core.Storage;

/// <summary>Linux Secret Service via libsecret's secret-tool. The secret only ever travels on stdin.</summary>
public sealed class SecretToolTokenStore(IProcessRunner runner) : ITokenStore
{
    private const string Tool = "secret-tool";
    private static readonly string[] Attributes = ["app", "dropkeeper", "key", "login"];

    public bool IsPersistent => true;

    public async Task<StoredLogin?> LoadAsync()
    {
        // lookup exits 1 with empty output when nothing is stored; that is "no login", not an error.
        var (exit, stdout, _) = await runner.RunAsync(Tool, ["lookup", .. Attributes], null);
        if (exit != 0 || string.IsNullOrWhiteSpace(stdout)) return null;
        try { return JsonSerializer.Deserialize<StoredLogin>(stdout); }
        catch (JsonException) { return null; }
    }

    public async Task SaveAsync(StoredLogin login)
    {
        var json = JsonSerializer.Serialize(login);
        var (exit, _, _) = await runner.RunAsync(Tool, ["store", "--label=Dropkeeper", .. Attributes], json);
        if (exit != 0) throw new InvalidOperationException($"secret-tool store failed (exit {exit}).");
    }

    public async Task DeleteAsync()
    {
        // libsecret's `clear` exits 0 when no item matches; a non-zero exit with empty stderr is
        // treated as "nothing to clear". Any error on stderr (locked keyring, no bus) must surface,
        // otherwise logout would look successful while the token stays in the keyring.
        var (exit, _, stderr) = await runner.RunAsync(Tool, ["clear", .. Attributes], null);
        if (exit != 0 && !string.IsNullOrWhiteSpace(stderr))
            throw new InvalidOperationException($"secret-tool clear failed (exit {exit}).");
    }
}
