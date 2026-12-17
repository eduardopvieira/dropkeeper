namespace Dropkeeper.Core.Storage;

public static class TokenStoreFactory
{
    public static async Task<ITokenStore> CreateAsync(IProcessRunner runner)
    {
        if (OperatingSystem.IsWindows())
            return new DpapiTokenStore(Path.Combine(AppPaths.DataDir, "login.bin"));

        try
        {
            // `search` exits 1 with no output when the service works but holds no item.
            // Unavailability shows up as a non-zero exit with a D-Bus / secrets error on stderr.
            // Its stdout may contain secrets when items exist; it is ignored and never logged.
            var (exit, _, stderr) = await runner.RunAsync("secret-tool", ["search", "app", "dropkeeper"], null);
            if (exit == 0) return new SecretToolTokenStore(runner);
            return string.IsNullOrWhiteSpace(stderr) ? new SecretToolTokenStore(runner) : new NullTokenStore();
        }
        catch (Exception)
        {
            // Binary missing (process start failure) or runner failure: no Secret Service.
            return new NullTokenStore();
        }
    }
}
