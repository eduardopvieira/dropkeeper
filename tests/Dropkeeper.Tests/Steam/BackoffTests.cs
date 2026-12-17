using Dropkeeper.Core.Steam;
using Xunit;

namespace Dropkeeper.Tests.Steam;

public class BackoffTests
{
    [Fact]
    public void Backoff_DoublesFrom5sCappedAt5min()
    {
        var backoff = new Backoff();
        var seconds = Enumerable.Range(0, 9).Select(_ => backoff.Next().TotalSeconds).ToArray();
        Assert.Equal([5d, 10, 20, 40, 80, 160, 300, 300, 300], seconds);
    }

    [Fact]
    public void Backoff_ResetStartsOver()
    {
        var backoff = new Backoff();
        backoff.Next();
        backoff.Next();
        backoff.Next();
        backoff.Reset();
        Assert.Equal(TimeSpan.FromSeconds(5), backoff.Next());
        Assert.Equal(TimeSpan.FromSeconds(10), backoff.Next());
    }
}
