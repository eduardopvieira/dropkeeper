namespace Dropkeeper.Core.Farming;

public static class FarmPlanner
{
    public static FarmPlan Plan(PlannerInput input)
    {
        if (input.Paused)
            return new FarmPlan(FarmMode.Paused, []);

        var eligible = input.Games
            .Where(g => g.CardsRemaining > 0 && !input.Blocked.Contains(g.AppId))
            .ToList();

        if (eligible.Count == 0)
            return new FarmPlan(FarmMode.Done, []);

        if (input.RunNow is uint runNow && eligible.Any(g => g.AppId == runNow))
            return new FarmPlan(FarmMode.Solo, [runNow]);

        var opts = input.Options;
        var ready = eligible.Where(g => g.HoursPlayed >= opts.HoursUntilCardDrops).ToList();
        if (ready.Count > 0)
        {
            // OrderBy is stable, so ties keep badge-page order.
            var first = ready
                .OrderBy(g => (int)(input.SoloTime.GetValueOrDefault(g.AppId) / opts.SoloLimit))
                .First();
            return new FarmPlan(FarmMode.Solo, [first.AppId]);
        }

        return new FarmPlan(FarmMode.Multi,
            eligible.Take(opts.MaxConcurrentGames).Select(g => g.AppId).ToList());
    }
}
