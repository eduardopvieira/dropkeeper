using Dropkeeper.App.Resources;
using Dropkeeper.App.ViewModels;
using Dropkeeper.Core.Farming;
using Xunit;

namespace Dropkeeper.Tests.App;

public sealed class GameRowViewModelTests
{
    [Fact]
    public void RunNowRow_ShowsPinnedLabel_AndOffersToGoBack()
    {
        var vm = new GameRowViewModel(new GameRow(1, "A", 3, 5, GameRowState.Dropping, 1, IsRunNow: true));

        Assert.Equal(Strings.StateRunNow, vm.StateLabel);
        Assert.Equal(Strings.GlyphRunNowCancel, vm.RunNowGlyph);
        Assert.Equal(Strings.RunNowCancelTip, vm.RunNowTip);
    }

    [Fact]
    public void AutomaticRow_ShowsItsState_AndOffersRunNow()
    {
        var vm = new GameRowViewModel(new GameRow(1, "A", 3, 5, GameRowState.Dropping, 1));

        Assert.Equal(Strings.StateDropping, vm.StateLabel);
        Assert.Equal(Strings.GlyphRunNow, vm.RunNowGlyph);
        Assert.Equal(Strings.RunNowTip, vm.RunNowTip);
    }

    [Fact]
    public void Hours_ShownWithOneDecimal_AndFollowUpdates()
    {
        var vm = new GameRowViewModel(new GameRow(1, "A", 3, 12.34, GameRowState.Queued, 1));
        Assert.Equal("12.3 h played", vm.HoursText);

        vm.Update(new GameRow(1, "A", 3, 0, GameRowState.Queued, 0));
        Assert.Equal("0 h played", vm.HoursText);
    }
}
