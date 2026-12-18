# Phase 0: probe results (GO/NO-GO)

## How to run Phase 0

Run from the repository root, in WSL or on Windows. In every new shell:

```bash
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
```

Commands:

```bash
dotnet run --project src/Dropkeeper.Probe -- login
dotnet run --project src/Dropkeeper.Probe -- badges
dotnet run --project src/Dropkeeper.Probe -- idle multi 60
dotnet run --project src/Dropkeeper.Probe -- idle solo <appid> 120
```

Notes:

- `login` shows the QR code in the terminal; scan it with the Steam app on your phone. The password is never asked for.
- In WSL the Secret Service (`secret-tool`) may not exist. Then the probe warns
  "token storage is NOT persistent" and asks for the QR on every run; that is acceptable for the test
  (item 1, resuming without a QR, can only be checked where storage is persistent, such as on Windows).
- `badges` writes the raw HTML to `probe-out/` (ignored by git). Those files contain the SteamID and profile name:
  do not commit them without anonymizing (replace SteamID, name, avatars). The probe already masks `sessionid` and `webapi_token`/JWTs with `***`; check anyway before committing.
- Ctrl+C clears the declared games and ends the session before exiting.
- Every console line has a timestamp. Tokens and cookies are never printed.

## Checklist

### 1. QR login works, and `badges` runs on a second launch without a QR (token resume)

- Result (OK / FAILED): OK (2026-12-17, WSL with gnome-keyring + secret-tool): QR login, token saved, and the next `badges` resumed without a QR.
- Notes: SteamKit2 3.5.0 crashed when disconnecting over WebSocket (SteamRE/SteamKit#1656). Using TCP only
  does not help: on this network port 27017 does not answer on most servers (WSL and Windows). Upgraded
  to SteamKit2 4.0.0-Beta.3, which fixes the bug; login and exit are clean.

### 2. `badges` lists the same games and card counts as the browser

- Result (OK / FAILED): OK (2026-12-17). 65 rows read (1 page), 36 games with cards, 156 cards; spot-checked in the browser.
- Differences found: none. Event rows (Winter Sale, Summer Collection, Steam Awards) show 0 cards and are ignored by the planner.

### 3. `idle multi 60`: the profile shows "In-game" and the hours of the idling games grow by about 1 h

Note (2026-12-17): the Dropkeeper session does not set a persona state, so the profile keeps showing the
status of the user's Steam client ("Online"), even with games declared. The card in item 4 dropped that way,
so "In-game" is not a criterion: what counts is the hours going up.

- Result (OK / FAILED): OK (2026-12-17, through the app on Windows in multi mode, instead of the probe; confirmed by the user).
- Hours before / after: multi from 21:42 with 31 games (36 with cards minus 5 blocked), "hours until cards drop" at 10 so every game stayed in multi.
- Notes: cards dropped while farming together: 154 cards at 21:58, 151 at 22:12. The app was restarted at about 22:10
  to install a new build; the hours kept counting on Steam's side.

### 4. `idle solo <ready game> 120`: at least one card drops

- Result (OK / FAILED): OK (2026-12-17, through the app on Windows in solo mode, instead of the probe).
- Game (appid): Sea of Thieves (1172620), 3.2 h played at the start.
- Cards before / after: 6 / 5 (one card dropped between 21:21 and 21:27).
- Did `NewItemsReceived` fire? (yes / no): no (no re-read of the game in the log during that window). Moving on: the re-read every 15 min covers it.

### 5. During `idle solo`, opening a real game on the PC shows Steam's warning; on confirming, the probe logs `PlayingBlocked=true`; on closing the game, `false`

- Result (OK / FAILED):
- Notes:

## Gate

If item 3 or 4 fails, stop the plan and report (alternative: approach B with Steamworks processes).
If 4 passes but `NewItemsReceived` never fires, move on (the 15 min polling covers it) and note it here.

- Decision (GO / NO-GO):
