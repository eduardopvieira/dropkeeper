using Dropkeeper.App.Resources;
using Dropkeeper.Core.Farming;

namespace Dropkeeper.App.Services;

public readonly record struct CardDrop(string Game, int Cards);

/// <summary>Finds the cards that dropped between two snapshots and words the notification for them.</summary>
public static class CardDropDetector
{
    private const int NamesShown = 3;

    /// <summary>
    /// Games whose remaining cards went down. A game that left the list dropped its last cards. Blocked games and
    /// games that appeared are ignored. Without a baseline (null or empty) nothing is reported, so the first read
    /// after opening the app or logging in again never notifies.
    /// </summary>
    public static IReadOnlyList<CardDrop> Detect(IReadOnlyList<GameRow>? before, IReadOnlyList<GameRow> after)
    {
        if (before is null || before.Count == 0) return [];
        var now = after.ToDictionary(g => g.AppId);
        var drops = new List<CardDrop>();
        foreach (var old in before)
        {
            if (old.State == GameRowState.Blocked) continue;
            if (now.TryGetValue(old.AppId, out var cur))
            {
                if (cur.State != GameRowState.Blocked && cur.CardsRemaining < old.CardsRemaining)
                    drops.Add(new CardDrop(old.Name, old.CardsRemaining - cur.CardsRemaining));
            }
            else if (old.CardsRemaining > 0)
            {
                drops.Add(new CardDrop(old.Name, old.CardsRemaining));
            }
        }
        return drops;
    }

    /// <summary>One line for all the drops of one update.</summary>
    public static string Message(IReadOnlyList<CardDrop> drops)
    {
        var total = drops.Sum(d => d.Cards);
        var names = string.Join(", ", drops.Take(NamesShown).Select(d => d.Game));
        if (drops.Count > NamesShown) names = string.Format(Strings.NotifyCardsAndMore, names, drops.Count - NamesShown);
        return total == 1
            ? string.Format(Strings.NotifyCardOne, names)
            : string.Format(Strings.NotifyCardsMany, total, names);
    }
}
