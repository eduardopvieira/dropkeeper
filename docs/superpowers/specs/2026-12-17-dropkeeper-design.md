# Dropkeeper: design

Date: 2026-12-17

## Intent and the why

The project owner used **Idle Master Extended**
(github.com/jonas-med-ett-s/idle_master_extended). That program simulates open games on
Steam to receive the trading cards for games they already bought. They want their own version
because:

1. the original's login uses **cookies copied from the browser** (`sessionid`,
   `steamLoginSecure`...), saved **in plain text** in `user.config`. Whoever has that cookie
   has the account's entire web session, including inventory and trades;
2. the repository was archived and the project discontinued;
3. they do not trust third-party software and want code they control themselves;
4. the original opens **one `steam-idle.exe` process per game** (up to 30) and uses a lot of
   CPU.

Success means: they open the program, approve the login on their phone once, and the program
farms all the cards on its own and quietly, from the tray, while they use the PC normally.
Nothing sensitive is saved unencrypted, and CPU use is negligible.

## How the original works (reference)

- **Idle:** `steam-idle.exe <appid>` sets `SteamAppId` and calls `SteamAPI.Init()`
  (Steamworks), relying on the open Steam client. It is one process per game, each with a
  WinForms window.
- **What is left to farm:** using the cookies, it reads `steamcommunity.com/profiles/<id>/badges`
  (all pages) and `/gamecards/<appid>`, and parses them with HtmlAgilityPack. The pages
  show "X card drops remaining" and the hours played, information that only appears to the
  logged-in owner.
- **Check interval:** every 15 min, or 5 min when 1 card is left.
- License **GPL-2.0**. See Constraints.

## Goals

- Login **by QR code** approved in the Steam Mobile app. The program never sees the password.
- Session token stored **only encrypted**, in an operating system vault.
- Idle **without game processes**: one SteamKit2 connection tells Steam which games are
  "running".
- Works **without the Steam client open**.
- Automatic, mixed farming strategy (see Algorithm).
- Automatic pause and resume when the user opens a real game.
- Modern graphical window (visual direction "B", see UI) and a tray icon.
- Builds for **Windows and Linux**. The user downloads the one for their platform.
- **Ready to be distributed:** first only to the owner, then to friends and maybe the
  public. The GitHub repository starts **private**.

## Non-goals (v1)

- Starting with the system. **The user wants to open the program manually.**
- Shutting down the PC when done (the user is using the PC).
- Manual whitelist. In its place, a "run this one now" button.
- Multiple accounts.
- Trading, market or selling cards, and crafting badges.
- macOS.
- Executable code signing (it costs money). Left for when the project is public.
- Alternative themes (A and C). **Left for later**, but the code is built ready for them
  from the start (see UI).

## Anti-goals (what would make the project a failure even if it works)

- Asking for or storing the Steam password, or asking the user to copy cookies.
- Any token or cookie written in plain text, on disk or in a log.
- Sending data anywhere other than Steam itself: no telemetry, no own server, no update
  check on a third-party domain.
- Going back to noticeable CPU use.
- Closing on its own. It only closes through the tray's "Exit".

## Constraints

- **Language/platform:** C# / .NET 10 (LTS).
- **UI:** Avalonia (MVVM). Chosen because it runs on Windows and Linux with the same code.
- **Steam:** SteamKit2 for the connection, QR login (`SteamAuthentication` /
  `BeginAuthSessionViaQRAsync`), "playing" (`ClientGamesPlayed`) and callbacks.
- **HTML:** HtmlAgilityPack for the badges, as in the original.
- **License:** the original is GPL-2.0. This project is **written from scratch**, using the
  original only as a behavior reference (URLs, selectors, timing). No code is copied.
  *My decision:* MIT license. SteamKit2 (LGPL-2.1, used as a library) and Avalonia (MIT)
  are compatible with that.
- Steam allows at most **32** "running" games per session.

## Approaches considered

| | Approach | Pros | Cons |
|---|---|---|---|
| **A (chosen)** | One Avalonia executable with **one SteamKit2 session** that does QR login, "playing" and badge reading | Light, no open Steam client, one file per system | Depends on SteamKit2 keeping up with Valve's protocol changes |
| B | SteamKit2 only for login and badges; idle through Steamworks processes like the original | To Steam it looks the same as a real local game | Requires the open client and brings back the CPU use |
| C | Background service + separate window | The farm survives the window | Double the complexity, no real gain: the user opens and closes the program manually |

Also discarded: UI in Electron/Tauri (heavy or mixed languages).
**The user chose A.**

## Behavior (decided with the user)

- The user opens the program manually. It does **not** start with the system.
- It stays as an icon in the **tray** while they use the PC.
- The window's **X hides** the program to the tray. Only the **tray menu's "Exit"** quits.
- Tray menu: **Open · Pause/Resume · Exit**.
- The tray icon changes with state: farming / paused / playing another game / done /
  login needed.
- First use: the window shows a QR code to approve in Steam Mobile.
- **Log out** button: deletes the saved token.
- **Blocklist:** games that are never farmed (⊘ button on the game row and a screen to
  unblock).
- **▶ run this one now** button on each game.
- When everything is finished: system notification, the program stays in the tray and
  **checks again every few hours** (for games bought later).
- If the user opens a real game: automatic pause and resume when they close it.

## Architecture

One process and one application project, with the core separated from the UI so it can be
tested:

```
Dropkeeper.App   (Avalonia: windows, tray, ViewModels, themes)
        │
Dropkeeper.Core  (no UI dependency)
   ├─ SteamSession      SteamKit2 connection, QR login, reconnection, callbacks
   ├─ TokenStore        writes/reads the refresh token in an OS vault
   ├─ BadgeReader       fetches and parses /badges and /gamecards
   ├─ FarmPlanner       pure algorithm: game state → what to run now
   ├─ Farmer            main loop: applies the plan, reacts to events, handles timing
   └─ Settings          simple JSON (blocklist, hours threshold, theme...)
Dropkeeper.Tests
```

### Login and tokens

1. `SteamSession` connects and starts an authentication session **via QR**. The UI shows
   the QR and generates a new one when Steam rotates the code or it expires.
2. Once approved on the phone, the session receives `RefreshToken` + `AccessToken` and
   logs on with the refresh token.
3. `TokenStore` writes **only the refresh token** (and the account name/SteamID):
   - **Windows:** DPAPI (`ProtectedData`, `CurrentUser` scope) in a file under
     `%APPDATA%\Dropkeeper\`.
   - **Linux:** Secret Service (libsecret: GNOME Keyring or KWallet).
   - **My decision:** if no Secret Service is available on Linux, the program
     **saves nothing** and asks for the QR on every launch, stating the reason on screen.
     There is never a fallback to a plain-text file.
4. Next launches: direct logon with the refresh token. If it is rejected or has
   expired, it goes back to the QR screen.
5. **Log out:** revokes the token on Steam, if the API allows it (see "For the builder"),
   deletes it from the vault and goes back to the QR screen.
6. **Logs never contain tokens or cookies.** The log is a local file with rotation.

### Reading the badges (what is left to farm)

- Web cookies are built **in memory** from the access token
  (`steamLoginSecure = <steamid>||<access_token>`, plus a random `sessionid`). They never
  go to disk. The access token is renewed with the refresh token when it expires.
- It walks all the pages of `/profiles/<steamid>/badges` and extracts, per game: appid, name,
  remaining cards and hours played. It uses `/gamecards/<appid>` to refresh a single game.
- The parser is isolated and tested with saved HTML (fixtures).

### Farming algorithm (`FarmPlanner`, pure function)

Input: games with remaining cards > 0, not on the blocklist, with each one's hours;
"run now" override; pause state. Output: the set of appids to declare as
"playing" (0 to 32).

Default rule (mixed mode, inspired by the logic observed by the community and used by
ArchiSteamFarm):

**The owner asked for the same defaults as ArchiSteamFarm** ("Complex" algorithm, per the
ASF wiki's Performance page). According to ASF, the drop rate with more than one game at
the same time is "close to zero", so several games together serve only to accumulate hours.

1. **Ready** = games with hours ≥ threshold (`HoursUntilCardDrops`, default **3h** as in ASF,
   configurable; **0** turns off multiple mode and farms everything solo).
   **Idling** = the rest.
2. If a ready game exists: run **only it** (solo), until the cards run out or until
   **10h straight** on it in this session (ASF's `MaxFarmingTime`). Then move on to the
   next one, and the game goes back to the end of the queue.
   Order: the same as the badges page (ASF does not impose an order by default).
3. If there is no ready game: run **up to 32 "idling" games together** until one
   reaches the threshold and becomes ready.
4. "▶ run this one now" moves the game to the front of the queue and runs it solo, even if
   it is still idling.

Phase 0 confirms this behavior with the real account. The planner is an isolated function
and easy to swap.

### Drop detection and timing (`Farmer`)

- **Immediate reaction:** when a notification of a new inventory item arrives through the
  SteamKit2 session, the program rereads `/gamecards/<appid>` for the current game and replans.
- **Safety net:** rereads the current game every **15 min** even without a notification
  (ASF's `FarmingDelay`). In multiple mode, it rereads the hours at the same interval.
- **Everything done:** notification, "done" state, a new full read every **8h**
  (ASF's `IdleFarmingPeriod`), configurable.
- **User playing a real game:** when Steam reports that the account is playing in another
  session (game session state callback / `LoggedInElsewhere`), the program stops
  declaring games, shows "paused: you are playing" and resumes on its own when the other
  session stops, waiting at least **60 s** before coming back (ASF's `MinFarmingDelayAfterBlock`).
  It never kicks the user's game.
- **Decided by the owner:** it is acceptable for the Steam client to show the warning "this
  account is playing on another computer" when they open a real game. They confirm, and our
  session is dropped and pauses. We do **not** watch local processes to avoid the warning.
- **Connection drop:** reconnects with growing wait (5 s → at most 5 min).

## UI

**Chosen visual direction: "B", clean, Windows 11 style.** Neutral dark gray
(`#202020` / `#2b2b2b`), rounded corners, green `#6ccb5f` for actions/farming, blue
`#60cdff` for idling, colored labels per state. The approved mockup is in
`.superpowers/brainstorm/*/content/visual-style.html`.

Main window:

```
┌ Dropkeeper ────────────────────────── someone ▾ ┐
│ ┌ STATUS ─────┐ ┌ CARDS ──────────────┐  [ Pause ]      │
│ │ ● Farming cards │ │ 87 in 31 games  │                 │
│ └─────────────┘ └─────────────────────┘                 │
│ ┌─────────────────────────────────────────────────────┐ │
│ │ [cover] Hollow Something   (dropping)   3 ▣   ▶ ⊘    │ │
│ │ [cover] Another Game ▬▬▬──   (idling)   4 ▣   ▶ ⊘    │ │
│ │ [cover] Space Farm 3       (queued)     2 ▣   ▶ ⊘    │ │
│ └─────────────────────────────────────────────────────┘ │
└─────────────────────────────────────────────────────────┘
```

- Idling games show a progress bar of hours toward the threshold.
- Covers come from Steam's public CDN (the appid's `header.jpg`), cached on disk.
- Other screens: **Login (QR)**, **Blocked games**, **Settings** (hours threshold,
  recheck interval, theme).
- **Themes:** colors live in Avalonia theme resources from the start. Theme "A" (Steam
  look: `#1b2838`, `#66c0f4`) will be just a palette swap. Theme "C" (cover grid)
  changes the list layout, so the list must be a component with a swappable template.
  **In v1 only theme B exists.**
- Interface language: **Portuguese** (*my decision*), with the texts in a resource file to
  allow translations later.

## Distribution and repository

- Git repository, on GitHub as **private** (`dropkeeper`), ready to become public.
- `dotnet publish` **self-contained, single-file** for `win-x64` and `linux-x64`.
  Portable executable, no installer (*my decision*).
- **GitHub Actions:** build and tests on every push/PR (Windows and Linux). When a `v*` tag
  is created, it produces both executables and publishes a Release with SHA-256 checksums.
- README (what it is, how to use it, login security, a note about the tray on GNOME and about
  Steam's terms), LICENSE (MIT) and credit to the original Idle Master as inspiration.
- No update check inside the program. The user downloads new versions from the Releases
  page.
- User data: `%APPDATA%\Dropkeeper\` (Windows) and
  `~/.config/dropkeeper/` (Linux).

## Validation plan (Phase 0, pass or fail)

Throwaway console prototype that confirms, with the user's real account:
1. QR login works and the refresh token logs back in later;
2. cookies built from the access token can read `/badges`;
3. `ClientGamesPlayed` with several appids shows up as "playing" on the profile and accumulates hours;
4. drops happen in solo mode, and whether or not they happen in multiple mode;
5. the "playing in another session" callback fires when the user opens a game on the PC;
6. the new-item notification arrives when a card drops.

The owner runs it, because they need to approve the QR on their phone and leave hours of idle.
Meanwhile, the builder gets ahead on what does not depend on Phase 0 (`BadgeReader`,
`FarmPlanner`, `TokenStore`).

**If items 3 or 4 fail** (the session without the client does not count hours or does not
receive drops even in solo mode), work stops and goes back to the owner to decide. Plan B is
approach B (Steamworks processes). That is why "playing" sits behind an interface
(`IIdleDriver`), with the SteamKit2 implementation as the default.

## Tests

- `FarmPlanner`: unit tests covering the solo, multiple, override, blocklist, 32 limit and
  pause cases.
- `BadgeReader`: parsing with real (anonymized) HTML fixtures, including several pages and
  "no drops remaining".
- `TokenStore`: round-trip test per platform.
- `SteamSession` and `Farmer`: `Farmer` depends on a session interface, so it is tested
  with a fake session (simulated events: drop, playing elsewhere, disconnect).

## For the builder to decide

- Exact folder structure, namespaces and dependency injection.
- Library to generate the QR (e.g. QRCoder) and for the Secret Service on Linux.
- How to revoke the refresh token on logout, if SteamKit2 exposes it
  (`IAuthenticationService`). If it cannot, delete locally and show where to revoke in
  "Authorized devices" on Steam.
- Which SteamKit2 callback is the most reliable for "new item" and for "playing in another
  session" (Phase 0 result).
- Tray icon support on Linux: Avalonia uses StatusNotifierItem. On GNOME this requires
  the AppIndicator extension. Document it in the README and, with no tray available, minimize
  instead of hiding.
- Fine visual details (spacing, icons, animations), within direction B.
