<div align="center">

<img src="docs/icon.png" width="96" alt="">

# KeeForge-X

**A simple KeePass password manager for Windows and Linux.**

[**Download**](https://github.com/AmarNL/KeeForge-X/releases) · [Features](#features) · [Security](#security) · [Build](#build)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/vault-dark.png">
  <img src="docs/vault-light.png" width="800" alt="An open vault, with groups, entries and a one-time code">
</picture>

</div>

## Install

There is nothing to install. [Download](https://github.com/AmarNL/KeeForge-X/releases) the file for your system and extract it.

| System | File | Open |
| --- | --- | --- |
| Windows 10 and 11 (64-bit) | `win-x64.zip` | `KeeForge-X.exe` |
| Linux (64-bit Intel or AMD, with a desktop) | `linux-x64.tar.gz` | `./KeeForge-X` |

> [!NOTE]
> This is an early version, and it hasn't been tested on a Linux PC yet. Try it on a copy of your vault first. The app isn't code-signed, so Windows may show a SmartScreen warning.

## Features

- **Your existing vaults.** Opens, edits and creates KDBX 4 vaults with a password, a key file or both. KDBX 3.1 vaults open read-only.
- **Everything in an entry.** One-time codes, notes, attachments, your own fields and earlier versions.
- **Password generator**, search, groups and a Recycle Bin.
- **Safe saving.** Every change is saved at once, with a backup, and never over a vault that another app has changed.
- **Light and dark mode.**

| Unlock | Edit |
| --- | --- |
| <img src="docs/unlock.png" width="390" alt="The unlock screen"> | <img src="docs/editor.png" width="390" alt="Editing an entry"> |

It doesn't have AutoFill, passkey sign-in, a browser extension, cloud sync, hardware keys or Windows Hello. Passkeys and other data it doesn't show are kept when it saves.

**Shortcuts:** <kbd>Ctrl</kbd>+<kbd>F</kbd> search · <kbd>Ctrl</kbd>+<kbd>N</kbd> new entry · <kbd>Ctrl</kbd>+<kbd>B</kbd> copy username · <kbd>Ctrl</kbd>+<kbd>C</kbd> copy password · <kbd>Ctrl</kbd>+<kbd>L</kbd> lock

## Security

- **No network.** The app never goes online. Website links open in your browser.
- **Auto-lock.** The vault locks after 5 minutes without input.
- **Clipboard.** Copied values clear after 30 seconds. Windows and KDE are asked to keep them out of clipboard history; other Linux clipboard managers may still keep them.
- **On disk.** Passwords and keys are never stored. Recent vault locations and the last 10 encrypted backups of each vault are kept in `%LOCALAPPDATA%\KeeForge-X`, or `~/.local/share/KeeForge-X` on Linux.

**Limits:** while a vault is open, its contents are in memory as plain text, so malware running as you could read them. Screenshots aren't blocked. If another app writes to the vault in the instant it is being saved, that change can be lost.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download), on any system. For Linux, use `linux-x64` in place of `win-x64`.

```bash
dotnet test
dotnet publish src/App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o build/win-x64
```

| Folder | What's in it |
| --- | --- |
| `src/App` | Windows and dialogs |
| `src/Core` | Reading, writing and encrypting vaults |
| `tests` | Automated tests and the sample vaults they open |
| `docs` | Pictures for this page |

## Credits and license

KeeForge-X is based on [KeeForge](https://github.com/KeeForge/KeeForge), a KeePass app for iPhone, iPad and Mac by [crazytan, miquno, ftorga and others](https://github.com/KeeForge/KeeForge/graphs/contributors). It was rewritten in C# for Windows and Linux in December 2026, and the sample vaults in `tests/Fixtures` come from KeeForge. It isn't made or endorsed by the KeeForge authors.

Licensed under [GPL-3.0](LICENSE), like KeeForge. The libraries it includes are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
