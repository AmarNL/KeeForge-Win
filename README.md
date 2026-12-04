# KeeForge-Win

A KeePass password manager for Windows and Linux.

![An open vault in KeeForge-Win](docs/screenshot.png)

**[Download](https://github.com/AmarNL/KeeForge-Win/releases)** the file for your system. There is nothing to install.

- **Windows 10 and 11 (64-bit):** unzip and open `KeeForge-Win.exe`.
- **Linux (64-bit Intel or AMD, with a desktop):** extract the `.tar.gz` and run `./KeeForge-Win`.

> **Early version.** It runs on Windows, but hasn't been tested on a Linux PC yet. Try it on a copy of your vault first. The app isn't code-signed, so Windows may show a SmartScreen warning.

## What it does

- Opens, edits, saves and creates KDBX 4 vaults with a password, a key file or both. KDBX 3.1 vaults open read-only.
- Groups, search, notes, custom fields, attachments, one-time codes, password generator, Recycle Bin and entry history.
- Saves every change at once, and never overwrites a vault that another app changed. The last 10 versions are kept in `%LOCALAPPDATA%\KeeForge-Win\Backups`, or `~/.local/share/KeeForge-Win/Backups` on Linux.
- Locks after 5 minutes without input. Copied values leave the clipboard after 30 seconds.

It doesn't have AutoFill, passkey sign-in, a browser extension, cloud sync, hardware keys or Windows Hello. Passkeys and other data it doesn't show are kept when it saves. See [how it protects your vault](docs/security.md).

| Shortcut | Does |
| --- | --- |
| Ctrl+F | Search |
| Ctrl+N | New entry |
| Ctrl+B | Copy username |
| Ctrl+C | Copy password |
| Ctrl+L | Lock |

## Folders

| Folder | What's in it |
| --- | --- |
| `src/KeeForgeWin.App` | The app's windows and dialogs |
| `src/KeeForgeWin.Core` | Reading, writing and encrypting vaults |
| `tests` | Automated tests, and the sample vaults they open |
| `docs` | Security notes and the screenshot |
| `tools` | Script that draws the app icon |

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download), on any system.

```bash
dotnet test
dotnet publish src/KeeForgeWin.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o build/win-x64
```

For Linux, use `linux-x64` in place of `win-x64`.

## Credits and license

KeeForge-Win is an unofficial Windows and Linux version of [KeeForge](https://github.com/KeeForge/KeeForge), rewritten in C# because KeeForge only runs on Apple devices. The sample vaults in `tests/Fixtures` come from KeeForge too. It isn't made or endorsed by the KeeForge authors.

[GPL-3.0](LICENSE), like KeeForge. The libraries it includes are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
