using Xunit;
using System.Runtime.Versioning;
using System.Text;
using Dropkeeper.Core.Storage;

namespace Dropkeeper.Tests.Storage;

public class TokenStoreTests
{
    private const string Token = "eyJ.super-secret-refresh-token.sig";
    private static readonly StoredLogin Login = new("alice", 76561198000000000UL, Token);

    private sealed record Call(string File, string[] Args, string? Stdin);

    private sealed class FakeRunner(Func<IReadOnlyList<string>, (int, string, string)>? reply = null) : IProcessRunner
    {
        public List<Call> Calls { get; } = [];

        public Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string file, IReadOnlyList<string> args, string? stdin, CancellationToken ct = default)
        {
            Calls.Add(new Call(file, [.. args], stdin));
            return Task.FromResult(reply?.Invoke(args) ?? (0, "", ""));
        }
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Dpapi_RoundTrip_FileIsNotPlaintext()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only");
        var dir = Directory.CreateTempSubdirectory("dropkeeper-dpapi").FullName;
        try
        {
            var path = Path.Combine(dir, "login.bin");
            var store = new DpapiTokenStore(path);

            await store.SaveAsync(Login);

            var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            Assert.DoesNotContain(Token, Encoding.UTF8.GetString(bytes));
            Assert.DoesNotContain(Token, Encoding.Unicode.GetString(bytes));
            Assert.Equal(Login, await store.LoadAsync());
            await store.DeleteAsync();
            Assert.Null(await store.LoadAsync());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task SecretTool_Save_PassesSecretOnStdinNotArgs()
    {
        var runner = new FakeRunner();

        await new SecretToolTokenStore(runner).SaveAsync(Login);

        var call = Assert.Single(runner.Calls);
        Assert.Equal("secret-tool", call.File);
        Assert.Equal(["store", "--label=Dropkeeper", "app", "dropkeeper", "key", "login"], call.Args);
        Assert.DoesNotContain(call.Args, a => a.Contains(Token));
        Assert.Contains(Token, call.Stdin);
    }

    [Fact]
    public async Task SecretTool_LoadDelete_UseExpectedAttributes()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Login);
        var runner = new FakeRunner(args => args[0] == "lookup" ? (0, json, "") : (0, "", ""));
        var store = new SecretToolTokenStore(runner);

        var loaded = await store.LoadAsync();
        await store.DeleteAsync();

        Assert.Equal(Login, loaded);
        Assert.Equal(["lookup", "app", "dropkeeper", "key", "login"], runner.Calls[0].Args);
        Assert.Equal(["clear", "app", "dropkeeper", "key", "login"], runner.Calls[1].Args);
        Assert.All(runner.Calls, c => Assert.Null(c.Stdin));
    }

    [Fact]
    public async Task SecretTool_Delete_Failure_Throws()
    {
        var runner = new FakeRunner(_ => (1, "", "secret-tool: Cannot autolaunch D-Bus"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => new SecretToolTokenStore(runner).DeleteAsync());
    }

    [Fact]
    public async Task SecretTool_Delete_NothingToClear_Succeeds()
    {
        var runner = new FakeRunner(_ => (1, "", ""));

        await new SecretToolTokenStore(runner).DeleteAsync();
    }

    [Fact]
    public async Task SecretTool_Load_NothingStored_ReturnsNull()
    {
        var runner = new FakeRunner(_ => (1, "", ""));

        Assert.Null(await new SecretToolTokenStore(runner).LoadAsync());
    }

    [Fact]
    public async Task Factory_LinuxWithoutSecretService_ReturnsNonPersistent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux-only probe");
        var runner = new FakeRunner(_ => (1, "", "secret-tool: The name org.freedesktop.secrets was not provided by any .service files"));

        var store = await TokenStoreFactory.CreateAsync(runner);

        Assert.False(store.IsPersistent);
    }

    [Fact]
    public async Task Factory_LinuxBinaryMissing_ReturnsNonPersistent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux-only probe");
        var runner = new ThrowingRunner();

        Assert.False((await TokenStoreFactory.CreateAsync(runner)).IsPersistent);
    }

    [Fact]
    public async Task Factory_LinuxServiceWithNoItems_ReturnsPersistent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux-only probe");
        var runner = new FakeRunner(_ => (1, "", ""));

        Assert.True((await TokenStoreFactory.CreateAsync(runner)).IsPersistent);
    }

    private sealed class ThrowingRunner : IProcessRunner
    {
        public Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string file, IReadOnlyList<string> args, string? stdin, CancellationToken ct = default)
            => throw new System.ComponentModel.Win32Exception(2, "No such file");
    }
}
