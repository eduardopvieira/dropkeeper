# Dropkeeper Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build Dropkeeper, a Windows and Linux tray app that logs into Steam by QR code and farms trading-card drops by declaring games as "played" over one SteamKit2 session, with no game processes.

**Architecture:** `Dropkeeper.Core` has no UI dependency. It holds the pure farm planner, the badge HTML parser, the token stores, the SteamKit2 session wrapper and the `Farmer` loop. `Dropkeeper.App` (Avalonia, MVVM) holds the windows and the tray icon. `Dropkeeper.Probe` is a console app for the Phase 0 go/no-go test on the real account. The `Farmer` works only through interfaces (`ISteamSession`, `IBadgeSource`), so it can be tested with fakes and a fake clock.

**Tech Stack:** .NET 10 (LTS), C# with nullable enabled, SteamKit2 3.5.0, HtmlAgilityPack 1.13.1, Avalonia 12.2.2 (Fluent theme), CommunityToolkit.Mvvm 8.4.2, QRCoder 1.9.0, xunit.v3 4.0.4, Microsoft.Extensions.Logging.Abstractions (for `ILogger`), Microsoft.Extensions.TimeProvider.Testing 11.1.0.

**Spec:** `docs/superpowers/specs/2026-12-17-dropkeeper-design.md`

## Global Constraints

- Target framework is `net10.0`. **This changes the spec:** .NET 8 reached end of life on 2026-11-10, and .NET 10 is the current LTS. Task 1 updates the spec to match.
- Never store or request the Steam password. Never ask the user to copy cookies.
- Never write a token or cookie to disk in plaintext or to any log. Logs replace them with `***`.
- Make no network calls except to Steam (`*.steampowered.com`, `steamcommunity.com`, the Steam CM servers, and `cdn.akamai.steamstatic.com` for cover images). No telemetry, no update check.
- Farm defaults are copied from ArchiSteamFarm: `HoursUntilCardDrops = 3` (0 means every game is farmed solo), at most `32` concurrent games, `MaxFarmingTime = 10 h` solo per game per session, `FarmingDelay = 15 min`, `IdleFarmingPeriod = 8 h`, `MinFarmingDelayAfterBlock = 60 s`.
- Reconnect backoff starts at 5 s, doubles, and is capped at 5 min.
- User data lives in `%APPDATA%\Dropkeeper\` on Windows and `$XDG_CONFIG_HOME/dropkeeper/` (default `~/.config/dropkeeper/`) on Linux.
- The UI is in Portuguese (pt-BR). Every UI string lives in `Dropkeeper.App/Resources/Strings.resx`.
- The visual direction is "B" (Windows 11 style). Colors: background `#202020`, surface `#2b2b2b`, divider `#383838`, farming/action green `#6ccb5f`, accumulating blue `#60cdff`. Colors are only referenced through theme resource keys, never as literals in views.
- The license is MIT. Write everything from scratch. Never copy code from Idle Master Extended (GPL-2.0).
- The X button hides the window to the tray. Only the tray's "Sair" exits. There is no start-with-system option.

## Review Focus

1. **Badge rows that are not normal cards.** Hours with thousands separators (`1,234.5 hrs on record`), "No card drops remaining", foil rows (`border=1` in the link), and the special badges 368020 and 335590. Expected: correct numbers, and foil or special rows skipped. Tested in Task 3.
2. **Saved refresh token rejected at startup** (expired, or revoked in "Dispositivos autorizados"). Expected: the token is deleted from the store and the app shows the QR screen. It must not loop on reconnect. Tested in Task 5.
3. **Steam connection drops mid-farm.** Expected: reconnect with backoff, then declare the same games again without resetting the solo timer. Tested in Task 7.
4. **The user blocks the game being farmed right now**, or presses "▶ rodar agora" on a game with 0 cards. Expected: replan at once, and the blocked game stops being declared. Tested in Tasks 2 and 7.
5. **Linux without Secret Service**, for example a minimal WM or a headless keyring. Expected: nothing is saved, the user sees a warning and login asks for the QR every launch, with no plaintext fallback. Tested in Task 4.

---

### Task 1: Solution scaffold, repo hygiene, CI

**Files:**
- Create: `Dropkeeper.sln`, `Directory.Build.props`, `Directory.Packages.props` (central package versions; pin every version listed in Tech Stack)
- Create: `src/Dropkeeper.Core/Dropkeeper.Core.csproj`, `src/Dropkeeper.App/Dropkeeper.App.csproj` (Avalonia desktop app), `tests/Dropkeeper.Tests/Dropkeeper.Tests.csproj` (xunit.v3)
- Create: `README.md`, `LICENSE` (MIT, copyright 2026 eduardopvieira), `.github/workflows/ci.yml`
- Modify: `.gitignore` (add `.dotnet/`, `publish/`, `TestResults/`)
- Modify: `docs/superpowers/specs/2026-12-17-dropkeeper-design.md` (".NET 8 (LTS)" becomes ".NET 10 (LTS)")
- Test: `tests/Dropkeeper.Tests/SmokeTests.cs`

**Interfaces:**
- Produces: namespaces `Dropkeeper.Core` and `Dropkeeper.App`. The test project references Core and App.

- [ ] **Step 1:** Install the .NET 10 SDK locally if `dotnet --list-sdks` shows no 10.x: `curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --install-dir ~/.dotnet`, then `export PATH=$HOME/.dotnet:$PATH`. Expected: `dotnet --version` prints `10.0.x`.
- [ ] **Step 2:** Create the solution and projects. `Directory.Build.props` sets `TargetFramework=net10.0`, `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true` and `LangVersion=latest`.
- [ ] **Step 3: Write the smoke test** `SmokeTests.CoreAssemblyLoads`, asserting `typeof(Dropkeeper.Core.AssemblyMarker).Assembly.GetName().Name == "Dropkeeper.Core"` (add an empty `AssemblyMarker` class).
- [ ] **Step 4:** Run `dotnet test`. Expected: 1 passed.
- [ ] **Step 5: Write `README.md` in Portuguese.** Cover: what it is; how login works (QR in Steam Mobile, token encrypted with DPAPI or Secret Service, revocable in "Dispositivos autorizados"); that the Steam client shows an "jogando em outro computador" prompt when you open a real game, and you confirm it; on GNOME the tray needs the AppIndicator extension; a risk note about the Steam Subscriber Agreement; credit to Idle Master as inspiration with no shared code; the Linux requirement `libsecret-tools` (for `secret-tool`).
- [ ] **Step 6:** Write `ci.yml` to run `dotnet test` on `ubuntu-latest` and `windows-latest` for push and pull_request, using `actions/setup-dotnet` with `dotnet-version: 10.0.x`.
- [ ] **Step 7: Commit.** `git commit -m "chore: scaffold da solução, README, licença e CI"`. Push, then check that both CI jobs pass: `gh run watch`.

### Task 2: Farm planner (pure)

**Files:**
- Create: `src/Dropkeeper.Core/Farming/GameState.cs`, `FarmOptions.cs`, `FarmPlan.cs`, `FarmPlanner.cs`
- Test: `tests/Dropkeeper.Tests/Farming/FarmPlannerTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record GameState(uint AppId, string Name, int CardsRemaining, double HoursPlayed);`
  - `public sealed record FarmOptions(double HoursUntilCardDrops = 3, int MaxConcurrentGames = 32, TimeSpan? MaxSoloTime = null /* default 10 h */, TimeSpan? FarmingDelay = null /* 15 min */, TimeSpan? IdleFarmingPeriod = null /* 8 h */);` Expose the non-null resolved values as properties `SoloLimit`, `CheckInterval` and `IdleRecheck`.
  - `public enum FarmMode { Done, Paused, Solo, Multi }`
  - `public sealed record FarmPlan(FarmMode Mode, IReadOnlyList<uint> AppIds);`
  - `public sealed record PlannerInput(IReadOnlyList<GameState> Games, IReadOnlySet<uint> Blocked, uint? RunNow, IReadOnlyDictionary<uint, TimeSpan> SoloTime, bool Paused, FarmOptions Options);`
  - `public static class FarmPlanner { public static FarmPlan Plan(PlannerInput input); }`

Rules, in order:
1. `Paused` gives `(Paused, [])`.
2. Eligible games have `CardsRemaining > 0` and are not in `Blocked`. Keep the input order, which is the badge-page order.
3. If `RunNow` is eligible, return `(Solo, [RunNow])`.
4. Ready games have `HoursPlayed >= HoursUntilCardDrops`. A threshold of `0` makes every game ready. If any game is ready, sort the ready games by `(int)(SoloTime.GetValueOrDefault(id) / SoloLimit)` ascending, then by input order (stable), and return `(Solo, [first])`. A game that used up its 10 h goes to the back of the queue, round-robin.
5. Otherwise return `(Multi, first MaxConcurrentGames eligible ids)`.
6. If nothing is eligible, return `(Done, [])`.

- [ ] **Step 1: Write failing tests** (one `[Fact]` each):
  - `Paused_ReturnsPausedEmpty`
  - `NoEligibleGames_ReturnsDone`: all games have 0 cards or are blocked.
  - `ReadyGame_FarmedSolo`: hours 4.2 with threshold 3 gives `(Solo, [id])`.
  - `OnlyAccumulating_FarmedTogetherInBadgeOrder`: 3 games under 3 h give `(Multi, [a,b,c])`.
  - `Multi_CappedAt32`: 40 accumulating games give exactly the first 32 ids.
  - `ReadyBeatsAccumulating`
  - `ThresholdZero_EverythingSolo`
  - `RunNow_OverridesEvenIfAccumulating`
  - `RunNow_IgnoredWhenBlockedOrNoCards` (Review Focus 4): the result falls back to the normal rules.
  - `SoloLimitReached_GameMovesToBackOfQueue`: ready games A then B, A with 10 h of solo time, gives `[B]`.
  - `AllAtSoloLimit_RoundRobinStillPicksOne`
  - `BlockedGame_NeverReturned`
- [ ] **Step 2:** Run `dotnet test --filter FarmPlannerTests`. Expected: FAIL (types missing).
- [ ] **Step 3:** Implement the records and `FarmPlanner.Plan` following the rules above.
- [ ] **Step 4:** Run `dotnet test --filter FarmPlannerTests`. Expected: all PASS.
- [ ] **Step 5: Commit.** `git commit -m "feat(core): planejador de farm com padrões do ASF"`

### Task 3: Badge page parser (pure)

**Files:**
- Create: `src/Dropkeeper.Core/Badges/BadgeParser.cs`
- Create: `tests/Dropkeeper.Tests/Badges/Fixtures/badges_page1.html`, `badges_page2.html`, `gamecards_single.html`, `badges_no_drops.html`
- Test: `tests/Dropkeeper.Tests/Badges/BadgeParserTests.cs`

**Interfaces:**
- Consumes: `GameState` (Task 2).
- Produces:
  - `public static class BadgeParser`
    - `public static IReadOnlyList<GameState> ParseBadgesPage(string html)`
    - `public static int ParsePageCount(string html)`
    - `public static GameState? ParseGameCardsPage(string html, uint appId, string fallbackName)`
    - `public static bool LooksLoggedIn(string html)`

Selectors (Steam markup, English locale; pages are always requested with `l=english`):
- A row is `div` with class `badge_row` and `is_link`.
- The appid comes from `a.badge_row_overlay` `href`, regex `gamecards/(\d+)/`. Skip the row if the link contains `border=1` (foil) or the appid is 368020 or 335590.
- The name is the first text node of `div.badge_title`, HTML-decoded and trimmed.
- Hours come from `div.badge_title_stats_playtime`, regex `[\d,]*\.?\d+`. Remove commas and parse with `CultureInfo.InvariantCulture`. A missing node means 0.
- Cards come from `span.progress_info_bold`, first integer. A missing node or "No card drops remaining" means 0.
- The page count is the largest `?p=N` among `a.pagelink`, defaulting to 1.
- `LooksLoggedIn` is true when the page has a `#global_actions` element with a link to the user's own profile, or the `g_steamID = "7656…"` script variable is non-false. False for the login page.

Fixtures: write small synthetic HTML using exactly the selectors above (3 to 5 rows each). Phase 0 (Task 6) replaces them with real, anonymized pages, and the tests must still pass.

- [ ] **Step 1: Write failing tests:**
  - `ParsesNameAppIdCardsHours`
  - `HoursWithThousandsSeparator_Parsed` (Review Focus 1): `"1,234.5 hrs on record"` gives 1234.5.
  - `NoCardDropsRemaining_IsZero`
  - `FoilAndSpecialBadges_Skipped`
  - `MissingPlaytime_IsZeroHours`
  - `PageCount_FromPagelinks`, plus `PageCount_NoPagelinks_IsOne`
  - `GameCardsPage_ReturnsUpdatedState`
  - `LoginPage_NotLoggedIn`
- [ ] **Step 2:** Run `dotnet test --filter BadgeParserTests`. Expected: FAIL.
- [ ] **Step 3:** Implement with HtmlAgilityPack.
- [ ] **Step 4:** Run `dotnet test --filter BadgeParserTests`. Expected: PASS.
- [ ] **Step 5: Commit.** `git commit -m "feat(core): parser das páginas de badges"`

### Task 4: App paths, settings and token stores

**Files:**
- Create: `src/Dropkeeper.Core/Storage/AppPaths.cs`, `Settings.cs`, `SettingsStore.cs`
- Create: `src/Dropkeeper.Core/Storage/ITokenStore.cs`, `DpapiTokenStore.cs`, `SecretToolTokenStore.cs`, `NullTokenStore.cs`, `TokenStoreFactory.cs`, `IProcessRunner.cs`
- Test: `tests/Dropkeeper.Tests/Storage/SettingsStoreTests.cs`, `TokenStoreTests.cs`

**Interfaces:**
- Produces:
  - `public static class AppPaths { public static string DataDir { get; } public static string SettingsFile { get; } public static string LogDir { get; } public static string CoverCacheDir { get; } }`. Allow `DataDir` to be overridden by an `internal static` setter for tests.
  - `public sealed class Settings { public double HoursUntilCardDrops { get; set; } = 3; public int IdleRecheckHours { get; set; } = 8; public HashSet<uint> Blocked { get; set; } = []; public string Theme { get; set; } = "B"; public FarmOptions ToFarmOptions(); }`
  - `public sealed class SettingsStore(string path) { Settings Load(); void Save(Settings s); }`. `Save` writes a temp file, then `File.Move(overwrite: true)`. `Load` on a missing or corrupt file returns defaults and renames the corrupt file to `.bak`.
  - `public sealed record StoredLogin(string AccountName, ulong SteamId, string RefreshToken);`
  - `public interface ITokenStore { bool IsPersistent { get; } Task<StoredLogin?> LoadAsync(); Task SaveAsync(StoredLogin login); Task DeleteAsync(); }`
  - `DpapiTokenStore(string filePath)`: `ProtectedData.Protect` with `DataProtectionScope.CurrentUser` and entropy `"Dropkeeper.v1"` (UTF-8). It stores JSON of `StoredLogin`. Mark it `[SupportedOSPlatform("windows")]`.
  - `SecretToolTokenStore(IProcessRunner runner)`: `secret-tool store --label=Dropkeeper app dropkeeper key login`, with the JSON passed on **stdin** and never in argv. Uses `secret-tool lookup app dropkeeper key login` and `secret-tool clear app dropkeeper key login`.
  - `public interface IProcessRunner { Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string file, IReadOnlyList<string> args, string? stdin); }`
  - `NullTokenStore`: `IsPersistent = false`, `Load` returns null, `Save` and `Delete` do nothing.
  - `public static class TokenStoreFactory { public static Task<ITokenStore> CreateAsync(IProcessRunner runner); }`. On Windows it returns DPAPI. On Linux it runs a probe (`secret-tool search app dropkeeper`). If the binary is missing or the call fails because no Secret Service is available, it returns `NullTokenStore`.
- Add `System.Security.Cryptography.ProtectedData` to Core.

- [ ] **Step 1: Write failing tests:**
  - `Settings_RoundTrip`
  - `Settings_MissingFile_Defaults` (assert `HoursUntilCardDrops == 3`, `IdleRecheckHours == 8`)
  - `Settings_CorruptFile_DefaultsAndBackup`
  - `Dpapi_RoundTrip_FileIsNotPlaintext`: the file bytes do not contain the refresh token string. Call `Assert.Skip` when not on Windows.
  - `SecretTool_Save_PassesSecretOnStdinNotArgs`: a fake runner records the calls, and no argument contains the token.
  - `SecretTool_LoadDelete_UseExpectedAttributes`
  - `Factory_LinuxWithoutSecretService_ReturnsNonPersistent` (Review Focus 5): the fake runner returns exit 1 with "The name org.freedesktop.secrets was not provided", and the result has `IsPersistent == false`. Skip on Windows.
- [ ] **Step 2:** Run `dotnet test --filter "SettingsStoreTests|TokenStoreTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the same filter. Expected: PASS (the DPAPI test is skipped on Linux and runs on CI windows).
- [ ] **Step 5: Commit.** `git commit -m "feat(core): configurações e cofre de tokens (DPAPI / Secret Service)"`

### Task 5: Steam session and badge source

**Files:**
- Create: `src/Dropkeeper.Core/Steam/ISteamSession.cs`, `SteamSession.cs`, `ItemAnnouncementsHandler.cs`, `Backoff.cs`, `SteamWebCookies.cs`, `RedactingLog.cs`
- Create: `src/Dropkeeper.Core/Badges/IBadgeSource.cs`, `SteamBadgeSource.cs`
- Test: `tests/Dropkeeper.Tests/Steam/BackoffTests.cs`, `SteamWebCookiesTests.cs`, `RedactingLogTests.cs`, `tests/Dropkeeper.Tests/Badges/SteamBadgeSourceTests.cs`

**Interfaces:**
- Consumes: `StoredLogin`, `ITokenStore` (Task 4), `BadgeParser`, `GameState` (Tasks 2 and 3).
- Produces:
  - `public enum SessionStatus { Disconnected, Connecting, NeedsLogin, LoggedIn }`
  - `public interface ISteamSession : IAsyncDisposable`
    - `SessionStatus Status { get; }`
    - `ulong SteamId { get; }`
    - `string? AccountName { get; }`
    - `event Action<SessionStatus>? StatusChanged;`
    - `event Action<bool>? PlayingBlockedChanged;` (true while the user plays elsewhere)
    - `event Action? NewItemsReceived;`
    - `Task<bool> TryResumeAsync(CancellationToken ct);` Logs on with the stored token. Returns false and **deletes the token** if Steam rejects it (Review Focus 2).
    - `Task LoginWithQrAsync(Action<string> onChallengeUrl, CancellationToken ct);` Calls `onChallengeUrl` for the first URL and every time `QrAuthSession.ChallengeURLChanged` fires, then saves `StoredLogin` and logs on.
    - `Task SetGamesPlayedAsync(IReadOnlyList<uint> appIds);` Sends `CMsgClientGamesPlayed` on `EMsg.ClientGamesPlayedWithDataBlob`. An empty list clears.
    - `Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken ct);` Uses `SteamAuthentication.GenerateAccessTokenForAppAsync(steamId, refreshToken, allowRenewal: true)`. If a renewed refresh token comes back, save it.
    - `Task LogoutAsync();` Tries `IAuthenticationService` RevokeRefreshToken and ignores failure, then deletes the stored token and disconnects.
  - `SteamSession(ITokenStore store, ILogger log)` implements it with a dedicated `CallbackManager` loop thread. It reconnects on `DisconnectedCallback` with `Backoff`. It maps `PlayingSessionStateCallback.PlayingBlocked` to `PlayingBlockedChanged`, and treats `LoggedOffCallback` with `EResult.LoggedInElsewhere` as blocked plus a reconnect. After reconnecting it does not call `SetGamesPlayedAsync` itself; the Farmer re-declares.
  - `ItemAnnouncementsHandler : ClientMsgHandler` raises an event on `EMsg.ClientItemAnnouncements` when `count_new_items > 0`.
  - `public sealed class Backoff { public TimeSpan Next(); public void Reset(); }`: 5 s, 10 s, 20 s and so on, capped at 5 min.
  - `public static class SteamWebCookies { public static CookieContainer Build(ulong steamId, string accessToken); }`: `steamLoginSecure = "{steamId}%7C%7C{accessToken}"` and a random 24-hex-character `sessionid`, for domain `steamcommunity.com`. In memory only.
  - `RedactingLog`: a logger wrapper that replaces any registered secret, and any `eyJ…` JWT-looking substring, with `***`. File log in `AppPaths.LogDir`, rotating 5 × 1 MB.
  - `public interface IBadgeSource { Task<IReadOnlyList<GameState>> GetAllAsync(CancellationToken ct); Task<GameState?> GetGameAsync(uint appId, string name, CancellationToken ct); }`
  - `SteamBadgeSource(ISteamSession session, HttpMessageHandler? handler = null)` fetches `https://steamcommunity.com/profiles/{id}/badges/?p={n}&l=english` and `/gamecards/{appid}/?l=english`. If `LooksLoggedIn` is false, it calls `GetAccessTokenAsync(forceRefresh: true)` and retries once, then throws `SessionExpiredException`. Requests are spaced by at least 1 s.

- [ ] **Step 1: Write failing tests:**
  - `Backoff_DoublesFrom5sCappedAt5min`
  - `Backoff_ResetStartsOver`
  - `Cookies_ContainSteamLoginSecureAndSessionId`
  - `RedactingLog_HidesRegisteredSecretAndJwt`
  - `BadgeSource_ReadsAllPages`: a fake handler serves the Task 3 fixtures, and 2 pages are merged.
  - `BadgeSource_LoggedOut_RefreshesTokenOnceThenThrows`: a fake `ISteamSession` counts `GetAccessTokenAsync(forceRefresh: true)` and it equals 1.
  - `TryResume_RejectedToken_DeletesAndReturnsFalse` (Review Focus 2): test it through a small extracted method `HandleLogOnResult(EResult) -> ResumeOutcome`. Cover `InvalidPassword`, `AccessDenied` and `Expired`, each giving delete-and-NeedsLogin. `TryAnotherCM` and `ServiceUnavailable` give a retry.
- [ ] **Step 2:** Run `dotnet test --filter "Steam|SteamBadgeSource"`. Expected: FAIL.
- [ ] **Step 3:** Implement. SteamKit2 network code beyond the extracted pure pieces has no unit tests; Task 6 verifies it live.
- [ ] **Step 4:** Run the same filter. Expected: PASS.
- [ ] **Step 5: Commit.** `git commit -m "feat(core): sessão SteamKit2 com login QR e leitura de badges"`

### Task 6: Phase 0 probe (GO/NO-GO GATE, run by the owner)

**Files:**
- Create: `src/Dropkeeper.Probe/Dropkeeper.Probe.csproj` (console), `Program.cs`
- Create: `docs/phase0-results.md`
- Modify: the Task 3 fixtures (replace them with real anonymized pages)

**Interfaces:**
- Consumes: `SteamSession`, `SteamBadgeSource`, `TokenStoreFactory`.

The commands are subcommands of `dotnet run --project src/Dropkeeper.Probe --`:
- `login`: prints the QR in the terminal (QRCoder `AsciiQRCode`) and saves the token.
- `badges`: lists eligible games (appid, name, cards, hours) and saves the raw HTML of page 1 and of one `gamecards` page into `probe-out/`, which is gitignored.
- `idle solo <appid> <minutes>` and `idle multi <minutes>`: declare the games, re-read the badges every 15 min, and log every event with a timestamp (`NewItemsReceived`, `PlayingBlockedChanged`, status).

- [ ] **Step 1:** Implement the probe and build it. Expected: `dotnet build` succeeds.
- [ ] **Step 2: Owner runs the checklist** (pause and ask the user; this needs their phone and hours of real time). Record each result in `docs/phase0-results.md`:
  1. QR login works, and `badges` works in a second run without a QR (token resume).
  2. `badges` lists the same games and card counts as the browser.
  3. `idle multi 60`: the profile shows "In-Game", and the hours of the accumulating games grow by about 1 h.
  4. `idle solo <ready game> 120`: at least one card drops. Note whether `NewItemsReceived` fired.
  5. During `idle solo`, opening a real game on the PC shows the Steam prompt; after confirming, the probe logs `PlayingBlocked=true`, and after closing the game it logs `false`.
- [ ] **Step 3: Gate.** If 3 or 4 fails, **stop the plan** and report to the user. The fallback is approach B: another implementation of the "declare games" seam (`ISteamSession.SetGamesPlayedAsync`, the spec's `IIdleDriver`) using Steamworks processes, which needs a new plan. If 4 passes but `NewItemsReceived` never fires, keep going (the 15-min polling covers it) and note it.
- [ ] **Step 4:** Anonymize the saved HTML (replace the SteamID, persona name and avatar URLs) and make it the Task 3 fixtures. Run `dotnet test --filter BadgeParserTests`. Expected: PASS. Fix the selectors in `BadgeParser` if needed.
- [ ] **Step 5: Commit.** `git commit -m "test: probe da Fase 0, resultados e fixtures reais"`

### Task 7: Farmer loop

**Files:**
- Create: `src/Dropkeeper.Core/Farming/Farmer.cs`, `FarmerSnapshot.cs`
- Test: `tests/Dropkeeper.Tests/Farming/FarmerTests.cs`, `tests/Dropkeeper.Tests/Fakes/FakeSteamSession.cs`, `FakeBadgeSource.cs`

**Interfaces:**
- Consumes: `ISteamSession`, `IBadgeSource`, `FarmPlanner`, `Settings` and `SettingsStore`, `TimeProvider`.
- Produces:
  - `public enum FarmerStatus { NeedsLogin, Connecting, Farming, PausedByUser, PlayingElsewhere, Done, Error }`
  - `public sealed record GameRow(uint AppId, string Name, int CardsRemaining, double HoursPlayed, GameRowState State, double HoursProgress /* 0..1 toward threshold */);`
  - `public enum GameRowState { Dropping, Accumulating, Queued, Blocked }`
  - `public sealed record FarmerSnapshot(FarmerStatus Status, IReadOnlyList<GameRow> Games, int TotalCards, int GameCount, int SoloCount, int MultiCount, string? ErrorMessage);`
  - `public sealed class Farmer(ISteamSession session, IBadgeSource badges, SettingsStore settings, TimeProvider time)`
    - `event Action<FarmerSnapshot>? Changed;`
    - `FarmerSnapshot Current { get; }`
    - `Task RunAsync(CancellationToken ct);`
    - `void Pause();` and `void Resume();` (user pause)
    - `void RunNow(uint appId);`
    - `void Block(uint appId);` and `void Unblock(uint appId);` (persist to settings, then replan right away)
    - `Task RefreshAllAsync();`

Behavior:
- After `LoggedIn`, run `GetAllAsync`, then plan, then `SetGamesPlayedAsync(plan.AppIds)`.
- Replan only when the plan changed. Then wait for the first of these: `CheckInterval` (15 min), a `NewItemsReceived` event, a user action, or a status change.
- On re-check in Solo mode: `GetGameAsync` for the current game. In Multi mode: `GetAllAsync`.
- Track `SoloTime` per appid in memory using `TimeProvider` elapsed time; it resets only when the app restarts.
- `PlayingBlockedChanged(true)` gives `SetGamesPlayedAsync([])` and status `PlayingElsewhere`. On `false`, wait 60 s (`MinFarmingDelayAfterBlock`), then replan.
- Reconnect (status back to `LoggedIn`): declare the current plan again, keeping `SoloTime` (Review Focus 3).
- Plan `Done` sets status `Done`, then `GetAllAsync` again after `IdleRecheck` (8 h).
- `SessionExpiredException` or `NeedsLogin` gives status `NeedsLogin` and stops declaring games.
- Raise `Changed` on the caller's `SynchronizationContext`; if there is none, raise it directly.

- [ ] **Step 1: Write failing tests** using `FakeTimeProvider` and the fakes:
  - `Start_DeclaresPlannedGames`
  - `NewItem_RechecksCurrentGame_MovesOnWhenZeroCards`
  - `NoEvents_RechecksEvery15Minutes`
  - `PlayingElsewhere_ClearsGames_ResumesAfter60s`
  - `Reconnect_RedeclaresSameGames_KeepsSoloTime` (Review Focus 3)
  - `BlockCurrentGame_StopsDeclaringImmediately_AndPersists` (Review Focus 4)
  - `RunNow_SwitchesToThatGame`
  - `UserPause_ClearsGames_ResumeRedeclares`
  - `AllDone_StatusDone_RechecksAfter8Hours`
  - `SoloOver10Hours_RotatesToNextReadyGame`
  - `SessionExpired_StatusNeedsLogin_ClearsGames`
- [ ] **Step 2:** Run `dotnet test --filter FarmerTests`. Expected: FAIL.
- [ ] **Step 3:** Implement `Farmer` as a single async loop over a `Channel<FarmerSignal>`, so that all state changes run on one logical thread.
- [ ] **Step 4:** Run `dotnet test --filter FarmerTests`. Expected: PASS.
- [ ] **Step 5: Commit.** `git commit -m "feat(core): loop do Farmer com pausa, rodar agora e reconexão"`

### Task 8: App shell, theme B, tray and login window

**Files:**
- Create: `src/Dropkeeper.App/App.axaml(.cs)`, `Program.cs`, `Themes/ThemeB.axaml`, `Resources/Strings.resx`, `Assets/tray-{farming,paused,playing,done,login}.png`, `Assets/app.ico`
- Create: `src/Dropkeeper.App/Services/INotifier.cs`, `WindowsNotifier.cs`, `LinuxNotifier.cs`, `TrayController.cs`
- Create: `src/Dropkeeper.App/ViewModels/LoginViewModel.cs`, `Views/LoginWindow.axaml(.cs)`
- Test: `tests/Dropkeeper.Tests/App/LoginViewModelTests.cs`, `TrayStateTests.cs`

**Interfaces:**
- Consumes: `ISteamSession`, `Farmer`, `FarmerStatus`.
- Produces:
  - `public interface INotifier { void Show(string title, string message); }`. Linux runs `notify-send` and ignores a missing binary. Windows is the builder's choice (WinRT toast or the tray balloon), with no extra NuGet that phones home.
  - `public static class TrayState { public static (string IconAsset, string Tooltip) For(FarmerStatus s); }` maps the 5 icons. `PlayingElsewhere` uses `tray-playing`, `PausedByUser` uses `tray-paused`, and `NeedsLogin`/`Error` use `tray-login`.
  - `LoginViewModel(ISteamSession session, ITokenStore store)` with `[ObservableProperty] Bitmap? QrImage` (made with QRCoder `PngByteQRCode` from the challenge URL), `[ObservableProperty] string StatusText`, `bool PersistenceWarning` (true when `ITokenStore.IsPersistent == false`), and `IAsyncRelayCommand StartCommand`.
- App lifetime: `ShutdownMode = OnExplicitShutdown`. Closing a window cancels the close and hides it, unless no tray is available (`TrayIcon` not supported); then it minimizes. The tray menu has "Abrir", "Pausar"/"Continuar" (the label follows the status) and "Sair". "Sair" calls `SetGamesPlayedAsync([])`, disposes the session and shuts down. The tray icon updates from `Farmer.Changed`.
- Startup: build the token store and session, then `TryResumeAsync`. On success show the main window; on failure show `LoginWindow`. When the QR login succeeds, open the main window. Start `Farmer.RunAsync` once logged in.
- On `Done`, notify "Todas as cartas foram coletadas". On `NeedsLogin` after having been logged in, notify "Faça login de novo" and show `LoginWindow`.

- [ ] **Step 1: Write failing tests:**
  - `TrayState_MapsEveryStatus` (each `FarmerStatus` value gives a non-empty asset that exists among the asset files)
  - `Login_ChallengeUrlChange_RegeneratesQr` (a fake session calls `onChallengeUrl` twice; the `QrImage` instance changes)
  - `Login_NonPersistentStore_ShowsWarning`
- [ ] **Step 2:** Run `dotnet test --filter "TrayStateTests|LoginViewModelTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement the shell, `ThemeB.axaml` (colors from Global Constraints as `SolidColorBrush` resources: `Bg`, `Surface`, `Divider`, `Accent`, `AccentAccum`) and the login window. Window: centered QR, the text "Escaneie com o app Steam Mobile", and a yellow warning bar when `PersistenceWarning`.
- [ ] **Step 4:** Run the same filter. Expected: PASS. Then run the app manually with `dotnet run --project src/Dropkeeper.App`. Expected: the QR appears; after approving on the phone the app moves on; the X hides to the tray; tray "Sair" exits.
- [ ] **Step 5: Commit.** `git commit -m "feat(app): shell, tema B, bandeja e login por QR"`

### Task 9: Main window, blocklist and settings

**Files:**
- Create: `src/Dropkeeper.App/ViewModels/MainViewModel.cs`, `GameRowViewModel.cs`, `BlocklistViewModel.cs`, `SettingsViewModel.cs`
- Create: `src/Dropkeeper.App/Views/MainWindow.axaml(.cs)`, `Views/GameList.axaml` (a `UserControl` with a swappable `DataTemplate`, ready for theme C), `BlocklistWindow.axaml`, `SettingsWindow.axaml`
- Create: `src/Dropkeeper.App/Services/CoverCache.cs`
- Test: `tests/Dropkeeper.Tests/App/MainViewModelTests.cs`, `SettingsViewModelTests.cs`, `CoverCacheTests.cs`

**Interfaces:**
- Consumes: `Farmer`, `FarmerSnapshot`, `GameRow`, `SettingsStore`, `ISteamSession.LogoutAsync`.
- Produces:
  - `MainViewModel(Farmer farmer, ISteamSession session, CoverCache covers)` exposes:
    - `ObservableCollection<GameRowViewModel> Games`
    - `string StatusText`, plus `string CardsText` ("87 em 31 jogos")
    - `string AccountName`
    - `IRelayCommand PauseResumeCommand`, `IRelayCommand<uint> RunNowCommand`, `IRelayCommand<uint> BlockCommand`
    - `IAsyncRelayCommand LogoutCommand`, plus commands that open the blocklist and settings windows
  - `GameRowViewModel` exposes `Name`, `CardsRemaining`, `StateLabel` ("dropando", "acumulando", "na fila"), `StateBrushKey`, `HoursProgress`, `ShowProgress` (true only when accumulating) and `Bitmap? Cover`.
  - `CoverCache(string dir, HttpMessageHandler? handler = null)` provides `Task<string?> GetPathAsync(uint appId)`. It downloads `https://cdn.akamai.steamstatic.com/steam/apps/{appId}/header.jpg` once into `dir/{appId}.jpg` and returns null on failure; the UI then shows a neutral placeholder.
  - `SettingsViewModel` edits `HoursUntilCardDrops` (0 to 10, step 0.5) and `IdleRecheckHours` (1 to 48). Theme is shown as a disabled select with only "B" (other themes are future work).
- Layout follows the approved mockup (`.superpowers/brainstorm/*/content/visual-style.html`, card B) and the spec's UI sketch. The header shows the app name and an account menu (Sair da conta). Below it come two stat cards (STATUS with a colored dot, CARTAS) and a Pausar/Continuar button. Below that is the game list with cover, name, an optional progress bar, a state pill, the card count and ▶ / ⊘ buttons.
- Keep the snapshot diff stable: update rows in place by `AppId` so that the scroll position survives.

- [ ] **Step 1: Write failing tests:**
  - `Snapshot_MapsRowsAndTexts` (the state labels and `CardsText` format)
  - `Snapshot_UpdatesRowsInPlaceByAppId` (the same row instance after the second snapshot)
  - `Block_CallsFarmerBlock`
  - `PauseResume_TogglesLabel`
  - `Settings_ClampsRanges_SavesToStore`
  - `CoverCache_DownloadsOnce_ReturnsNullOnFailure`
- [ ] **Step 2:** Run `dotnet test --filter "MainViewModelTests|SettingsViewModelTests|CoverCacheTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement the view models and views.
- [ ] **Step 4:** Run the same filter. Expected: PASS. Then run the app manually with a real account. Expected: the list matches the badges; ▶ switches the farmed game; ⊘ removes it at once and it shows up in the blocklist window; "Sair da conta" goes back to the QR.
- [ ] **Step 5: Commit.** `git commit -m "feat(app): janela principal, lista de bloqueio e configurações"`

### Task 10: Release pipeline

**Files:**
- Create: `.github/workflows/release.yml`
- Modify: `README.md` (download and verify section)

- [ ] **Step 1:** Write `release.yml`. On a tag `v*`, use a matrix of `win-x64` on `windows-latest` and `linux-x64` on `ubuntu-latest`. Run `dotnet test`, then `dotnet publish src/Dropkeeper.App -c Release -r <rid> --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/<rid>`. Rename the output to `Dropkeeper-<version>-<rid>(.exe)`, write `SHA256SUMS.txt`, and upload everything with `softprops/action-gh-release` (pinned to a commit SHA).
- [ ] **Step 2:** Run the same publish command locally for `linux-x64`. Expected: one executable under ~120 MB that starts and shows the QR window.
- [ ] **Step 3:** Update the README with how to download from Releases and how to check the SHA-256 (`sha256sum -c` and `Get-FileHash`). Explain that the Windows SmartScreen warning is expected because the build is unsigned.
- [ ] **Step 4: Commit.** `git commit -m "ci: pipeline de release para Windows e Linux"`. Push, then create a test tag: `git tag v0.1.0 && git push --tags`. Expected: `gh run watch` succeeds, and the Release has 2 binaries plus `SHA256SUMS.txt`. The repo stays private.
