# Dropkeeper

A tray app for Windows and Linux that farms Steam trading cards for the games you already own.
It tells Steam you are "playing" the right games, without starting any game process and without
the Steam client open, and it uses almost no CPU.

- **QR login** through the Steam Mobile app: Dropkeeper never sees or asks for your password.
- **Three modes**, one click away: Automatic, One at a time and All together.
- **Pauses on its own** when you open a real game, and resumes when you close it.
- Lives in the **tray**; per-game **Run now** and **Block**, and a **Refresh cards** button.
- In **English** by default, also in **Brazilian Portuguese** (Settings > Language).

## Install

### Windows

1. Download `Dropkeeper-<version>-setup-win-x64.exe` from the
   [latest release](https://github.com/eduardopvieira/dropkeeper/releases/latest).
2. Run it. It installs for your user only (no administrator rights), adds a Start menu entry and,
   if you leave the box checked, a desktop shortcut. It can also start Dropkeeper when you sign in.

Dropkeeper tells you when a new version is out (see [Updates](#updates)); running a newer installer by hand
also updates it in place. Your settings and login are kept.

**SmartScreen:** the installer is not code-signed, so Windows shows "Windows protected your PC" the
first time. Click **More info**, then **Run anyway**. Check the SHA-256 first (below) if you want to be
sure the file is the published one.

A portable build, `Dropkeeper-<version>-win-x64.exe`, is attached to each release too: a single file
that runs from anywhere, with no installer.

### Linux (x86_64)

```sh
curl -fsSL https://raw.githubusercontent.com/eduardopvieira/dropkeeper/main/install.sh | sh
```

This downloads the latest release, checks it against `SHA256SUMS.txt`, and installs it for your user
(no sudo): the program in `~/.local/share/dropkeeper`, a `dropkeeper` command in `~/.local/bin`, and an
entry in your app menu. Dropkeeper then updates itself (see [Updates](#updates)), or run the same command
again.

Options go after `sh -s --`:

```sh
curl -fsSL https://raw.githubusercontent.com/eduardopvieira/dropkeeper/main/install.sh | sh -s -- --autostart
```

| Option | What it does |
| --- | --- |
| `--autostart` | Also start Dropkeeper when you log in |
| `--version 0.1.0` | Install that release instead of the latest |
| `--uninstall` | Remove Dropkeeper (your settings stay) |

What Linux needs:

- **`secret-tool`** to keep you logged in (package `libsecret-tools` on Debian/Ubuntu, `libsecret` on
  Fedora and Arch). Without it Dropkeeper still works, but asks for the QR code every time it starts.
- A **tray** that supports StatusNotifierItem/AppIndicator. On **GNOME**, install the
  **AppIndicator and KStatusNotifierItem Support** extension.

### Verify a download

Every release has a `SHA256SUMS.txt`. On Linux, in the download folder:

```sh
sha256sum -c SHA256SUMS.txt --ignore-missing
```

It should print `OK` for each file you downloaded. On Windows (PowerShell), compare the output with the
matching line of `SHA256SUMS.txt`:

```powershell
Get-FileHash .\Dropkeeper-<version>-setup-win-x64.exe -Algorithm SHA256
```

## Using it

On first start, scan the QR code with the Steam Mobile app and approve. From then on Dropkeeper signs in
by itself.

### Modes

Pick a mode in the band above the game list:

| Mode | What it does |
| --- | --- |
| **Automatic** (default) | Games run together until each one passes the "hours until cards drop" (3 h). Then they run one at a time, which is when cards drop fastest. |
| **One at a time** | Always one game, moving to the next when its cards run out or after the "hours on each game" (10 h). |
| **All together** | Up to the "games at once" (32, Steam's limit) at the same time, never stopping on one. |

The numbers in brackets are the defaults; change them in **Settings** (gear button).

### Other controls

- **▶ Run now** on a game runs just that game; click it again (■) to go back to the mode.
- **⊘ Block** hides a game from farming; the **lock** button lists blocked games to unblock them.
- **Refresh cards** reads your badges right away (then waits 30 s before allowing another refresh).
- **Pause / Resume** stops and restarts farming.
- Closing the window (**X**) only hides Dropkeeper in the tray. To quit, choose **Exit** in the tray menu.
- When you open a real game, the Steam client warns that the account is **playing on another
  computer**. Confirm, and Dropkeeper pauses by itself; it resumes about a minute after you close the game.

### Where things are kept

| | Windows | Linux |
| --- | --- | --- |
| Settings (`settings.json`) and logs | `%APPDATA%\Dropkeeper` | `~/.config/dropkeeper` |
| Login token | `%APPDATA%\Dropkeeper`, encrypted with DPAPI | Your keyring (Secret Service) |

Everything stays on your computer.

## Updates

Once a day, Dropkeeper asks GitHub whether a newer release exists. When one does, a bar appears at the top
of the window and the tray shows a notification:

- **Update** (installed with the Windows installer or with `install.sh`): downloads the new version, checks
  it against the release's `SHA256SUMS.txt`, installs it and opens Dropkeeper again.
- **Download** (portable `.exe` or a copy placed by hand): opens the release page.

Turn this off in **Settings** ("Check for new versions"). The check sends nothing about you: it is a plain
request for the latest release.

## Uninstall

- **Windows:** Settings > Apps > Installed apps > Dropkeeper > Uninstall. It asks whether to also delete
  your settings and saved login.
- **Linux:** `curl -fsSL https://raw.githubusercontent.com/eduardopvieira/dropkeeper/main/install.sh | sh -s -- --uninstall`,
  then `rm -rf ~/.config/dropkeeper` if you want your settings gone too.

To revoke the login on Steam's side, use **Log out** in Dropkeeper's account menu before uninstalling, or
remove the device in **Steam Mobile > Authorized devices**.

## How the login works

- Login is by **QR code**: you approve it in the **Steam Mobile** app. The program never sees or asks
  for your password, and you never copy cookies.
- Only the session token (refresh token) is stored, and **always encrypted**: with DPAPI on Windows and
  with the Secret Service (GNOME Keyring or KWallet) on Linux. No token in plain text, on disk or in logs.
- You can revoke access at any time in **Steam Mobile > Authorized devices**, or with **Log out** in the app.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
dotnet test                                    # run the tests
dotnet run --project src/Dropkeeper.App        # run the app
dotnet publish src/Dropkeeper.App -c Release -r linux-x64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/linux-x64
```

Use `-r win-x64` for Windows. The installer is built with [Inno Setup 6](https://jrsoftware.org/isinfo.php)
from `packaging/windows/dropkeeper.iss` (see `.github/scripts/build-installer.ps1`). Releases are built by
GitHub Actions when a `v*` tag is pushed.

## Risk warning

Simulating open games to get cards may go against the **Steam Subscriber Agreement**. Use it at your own
risk; the authors are not responsible for any action Valve takes on your account.

## Privacy

No telemetry. The program talks to Steam and, once a day unless you turn it off, to GitHub to look for a
new version.

## Credits

Inspired by **Idle Master** (and Idle Master Extended). This project is written from scratch and
**shares no code** with them. Its farming defaults follow ArchiSteamFarm's.

## License

[MIT](LICENSE)
