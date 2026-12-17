using Dropkeeper.App.Services;
using Xunit;

namespace Dropkeeper.Tests.App;

public sealed class SingleInstanceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-single").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void SecondAcquire_WhileHeld_Fails_ThenSucceedsAfterRelease()
    {
        var first = SingleInstance.TryAcquire(_dir);
        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryAcquire(_dir));

        first.Dispose();

        using var again = SingleInstance.TryAcquire(_dir);
        Assert.NotNull(again);
    }

    [Fact]
    public async Task Signal_ReachesTheRunningInstance_EveryTime()
    {
        using var first = SingleInstance.TryAcquire(_dir);
        Assert.NotNull(first);
        var shows = 0;
        var shown = new SemaphoreSlim(0);
        first.SetShowHandler(() =>
        {
            Interlocked.Increment(ref shows);
            shown.Release();
        });

        Assert.True(await SingleInstance.SignalAsync(_dir, TimeSpan.FromSeconds(5)));
        Assert.True(await shown.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.True(await SingleInstance.SignalAsync(_dir, TimeSpan.FromSeconds(5)));
        Assert.True(await shown.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(2, shows);
    }

    [Fact]
    public async Task Signal_BeforeHandlerIsSet_IsDeliveredLater()
    {
        using var first = SingleInstance.TryAcquire(_dir);
        Assert.NotNull(first);
        Assert.True(await SingleInstance.SignalAsync(_dir, TimeSpan.FromSeconds(5)));
        // Let the listener take the signal before anyone handles it.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!first.HasPendingShow && DateTime.UtcNow < deadline) await Task.Delay(20, TestContext.Current.CancellationToken);

        var shown = new TaskCompletionSource();
        first.SetShowHandler(() => shown.TrySetResult());

        await shown.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Signal_NobodyListening_ReturnsFalse() =>
        Assert.False(await SingleInstance.SignalAsync(_dir, TimeSpan.FromMilliseconds(300)));
}
