using Dropkeeper.App.Services;
using Dropkeeper.Core.Farming;
using Xunit;

namespace Dropkeeper.Tests.App;

public class CardDropDetectorTests
{
    private static GameRow Row(uint id, string name, int cards, GameRowState state = GameRowState.Dropping) =>
        new(id, name, cards, 1, state, 0);

    private static FarmerSnapshot Snap(params GameRow[] rows) =>
        new(FarmerStatus.Farming, rows, rows.Sum(r => r.CardsRemaining), rows.Length, 0, 0, null);

    [Fact]
    public void NoBaseline_NeverReports()
    {
        Assert.Empty(CardDropDetector.Detect(null, Snap(Row(1, "A", 3)).Games));
        Assert.Empty(CardDropDetector.Detect(Array.Empty<GameRow>(), Snap(Row(1, "A", 3)).Games));
    }

    [Fact]
    public void FewerCards_ReportsTheDifference()
    {
        var drops = CardDropDetector.Detect(Snap(Row(1, "A", 3), Row(2, "B", 2)).Games, Snap(Row(1, "A", 2), Row(2, "B", 2)).Games);
        Assert.Equal([new CardDrop("A", 1)], drops);
    }

    [Fact]
    public void GameThatLeftTheList_CountsItsLastCards()
    {
        var drops = CardDropDetector.Detect(Snap(Row(1, "A", 1), Row(2, "B", 2)).Games, Snap(Row(2, "B", 2)).Games);
        Assert.Equal([new CardDrop("A", 1)], drops);
    }

    [Fact]
    public void MoreCardsOrNewGames_AreIgnored()
    {
        var drops = CardDropDetector.Detect(Snap(Row(1, "A", 1)).Games, Snap(Row(1, "A", 4), Row(2, "B", 5)).Games);
        Assert.Empty(drops);
    }

    [Fact]
    public void BlockedGames_AreIgnoredOnEitherSide()
    {
        var before = Snap(Row(1, "A", 3), Row(2, "B", 3)).Games;
        var after = Snap(Row(1, "A", 2, GameRowState.Blocked), Row(2, "B", 3)).Games;
        Assert.Empty(CardDropDetector.Detect(before, after));
        Assert.Empty(CardDropDetector.Detect(after, Snap(Row(1, "A", 1, GameRowState.Blocked), Row(2, "B", 3)).Games));
    }

    [Fact]
    public void Message_OneGame_OneCard() =>
        Assert.Equal("New card: A", CardDropDetector.Message([new CardDrop("A", 1)]));

    [Fact]
    public void Message_SeveralCardsSameGame() =>
        Assert.Equal("2 new cards: A", CardDropDetector.Message([new CardDrop("A", 2)]));

    [Fact]
    public void Message_ManyGames_ListsThreeThenCountsTheRest() =>
        Assert.Equal(
            "5 new cards: A, B, C and 2 more",
            CardDropDetector.Message([new("A", 1), new("B", 1), new("C", 1), new("D", 1), new("E", 1)]));
}

public class CardDropTrackerTests
{
    private static FarmerSnapshot Snap(FarmerStatus status, int cards) =>
        new(status, cards == 0 ? [] : [new GameRow(1, "A", cards, 1, GameRowState.Dropping, 0)], cards, cards == 0 ? 0 : 1, 0, 0, null);

    [Fact]
    public void FirstSnapshot_IsOnlyABaseline()
    {
        var t = new CardDropTracker();
        Assert.Empty(t.Observe(Snap(FarmerStatus.Farming, 3)));
        Assert.Equal([new CardDrop("A", 1)], t.Observe(Snap(FarmerStatus.Farming, 2)));
    }

    [Theory]
    [InlineData(FarmerStatus.Connecting)]
    [InlineData(FarmerStatus.NeedsLogin)]
    [InlineData(FarmerStatus.Error)]
    public void UntrustedStatus_ForgetsTheBaseline(FarmerStatus status)
    {
        var t = new CardDropTracker();
        t.Observe(Snap(FarmerStatus.Farming, 3));
        Assert.Empty(t.Observe(Snap(status, 0)));
        Assert.Empty(t.Observe(Snap(FarmerStatus.Farming, 1))); // new baseline, nothing reported
    }

    [Fact]
    public void LastGameFinishing_IsReported()
    {
        var t = new CardDropTracker();
        t.Observe(Snap(FarmerStatus.Farming, 1));
        Assert.Equal([new CardDrop("A", 1)], t.Observe(Snap(FarmerStatus.Done, 0)));
    }
}
