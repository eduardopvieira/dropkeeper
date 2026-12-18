using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dropkeeper.App.Resources;
using Dropkeeper.App.Services;
using Dropkeeper.App.ViewModels;
using Dropkeeper.App.Views;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Storage;
using Dropkeeper.Tests.Fakes;
using Xunit;

namespace Dropkeeper.Tests.App;

/// <summary>Builds the real App (theme, styles) on the headless platform with Skia, so layout and hit tests are real.</summary>
public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Dropkeeper.App.App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>Avalonia starts once per process: every headless test shares this session.</summary>
    public static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessApp)));
}

public sealed class GameListTests : IDisposable
{
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(10);

    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-gamelist").FullName;

    public void Dispose() => TempDir.Delete(_dir);

    [Fact]
    public async Task GameList_ClickRunNowAndBlock_InvokeFarmerWithAppId()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = new FakeSteamSession();
        // Both are past the threshold: A drops alone, B waits in the queue.
        var badges = new FakeBadgeSource(new GameState(10, "A", 3, 5), new GameState(20, "B", 2, 4));
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var farmer = new Farmer(session, badges, store, TimeProvider.System);
        using var covers = new CoverCache(Path.Combine(_dir, "covers"), new StubHandler(_ => throw new HttpRequestException("offline")));
        using var cts = new CancellationTokenSource();
        Task? run = null;

        // Returns a value so the Func<Task<T>> overload is used: an async Action would swallow failures.
        await HeadlessApp.Session.Value.Dispatch(async () =>
        {
            var vm = new MainViewModel(farmer, session, covers);
            run = farmer.RunAsync(cts.Token); // on the UI thread, so Changed arrives here as in the app
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await UntilAsync(() => vm.Games.Count == 2 && session.LastDeclared is [10], ct);

            Click(window, ButtonOf(window, "B", Strings.GlyphRunNow));
            await UntilAsync(() => session.LastDeclared is [20], ct);

            Click(window, ButtonOf(window, "A", Strings.GlyphBlock));
            Assert.Equal([10u], store.Load().Blocked);
            await UntilAsync(() => vm.Games.Select(g => g.AppId).SequenceEqual([20u]), ct);

            window.Close();
            return true;
        }, ct);

        await cts.CancelAsync();
        await run!.WaitAsync(StepTimeout, ct);
    }

    [Fact]
    public async Task Header_LockAndGear_OpenBlocklistAndSettings()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = new FakeSteamSession();
        var farmer = new Farmer(session, new FakeBadgeSource(), new SettingsStore(Path.Combine(_dir, "settings.json")), TimeProvider.System);
        using var covers = new CoverCache(Path.Combine(_dir, "covers"), new StubHandler(_ => throw new HttpRequestException("offline")));

        await HeadlessApp.Session.Value.Dispatch(() =>
        {
            var vm = new MainViewModel(farmer, session, covers);
            var blocklist = 0;
            var settings = 0;
            vm.OpenBlocklistRequested += () => blocklist++;
            vm.OpenSettingsRequested += () => settings++;
            var window = new MainWindow { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Click(window, Named(window, Strings.MenuBlocklist));
            Click(window, Named(window, Strings.MenuSettings));

            Assert.Equal(1, blocklist);
            Assert.Equal(1, settings);
            window.Close();
            return Task.FromResult(true);
        }, ct);
    }

    [Fact]
    public async Task ModeBand_ClickSelectsAndSavesTheMode()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = new FakeSteamSession();
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var farmer = new Farmer(session, new FakeBadgeSource(), store, TimeProvider.System);
        using var covers = new CoverCache(Path.Combine(_dir, "covers"), new StubHandler(_ => throw new HttpRequestException("offline")));

        await HeadlessApp.Session.Value.Dispatch(() =>
        {
            var vm = new MainViewModel(farmer, session, covers);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Button Segment(string text) =>
                window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, text));
            Assert.Contains("selected", Segment(Strings.ModeAuto).Classes);

            Click(window, Segment(Strings.ModeMulti));
            Dispatcher.UIThread.RunJobs();

            Assert.Contains("selected", Segment(Strings.ModeMulti).Classes);
            Assert.DoesNotContain("selected", Segment(Strings.ModeAuto).Classes);
            Assert.Equal(FarmStrategy.Multi, store.Load().Strategy);
            window.Close();
            return Task.FromResult(true);
        }, ct);
    }

    private static Button Named(Window window, string name) =>
        window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);

    /// <summary>The ▶ or ⊘ button of the row showing <paramref name="game"/>; it must be enabled.</summary>
    private static Button ButtonOf(Window window, string game, string glyph)
    {
        Dispatcher.UIThread.RunJobs();
        var row = window.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Text == game)
            .GetVisualAncestors().OfType<Grid>().First(g => g.ColumnDefinitions.Count == 5);
        var button = row.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, glyph));
        Assert.True(button.IsEffectivelyEnabled, $"{glyph} of {game} is disabled");
        return button;
    }

    /// <summary>A real left click at the button's center, through the window's input pipeline.</summary>
    private static void Click(Window window, Button button)
    {
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("button not in the window");
        window.MouseMove(center);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task UntilAsync(Func<bool> condition, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + StepTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("condition not reached");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, ct);
        }
    }
}
