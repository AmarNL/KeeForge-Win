<div align="center">

<img src="docs/icon.png" width="96" alt="">

# KeeForge-X

**A KeePass password manager for Windows and Linux that looks and works like KeeForge.**

[**Download**](https://github.com/AmarNL/KeeForge-X/releases) · [Features](#features) · [Security](#security) · [Build](#build)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/vault-dark.png">
  <img src="docs/vault-light.png" width="800" alt="An open database, with groups, entries and the selected entry">
</picture>

</div>

## Install

There is nothing to install. [Download](https://github.com/AmarNL/KeeForge-X/releases) the file for your system and extract it.

| System | File | Open |
| --- | --- | --- |
| Windows 10 and 11 (64-bit) | `win-x64.zip` | `KeeForge-X.exe` |
| Linux (64-bit Intel or AMD, with a desktop) | `linux-x64.tar.gz` | `./KeeForge-X` |

> [!NOTE]
> This is an early version, and it hasn't been tested on a Linux PC yet. Try it on a copy of your database first. The app isn't code-signed, so Windows may show a SmartScreen warning.

## Features

- **Your existing databases.** Opens, edits and creates KDBX 4 files with a password, a key file or both. KDBX 3.1 files open read-only.
- **Everything in an entry.** Verification codes, several websites, notes, tags, expiry dates, attachments, your own fields and earlier versions you can restore.
- **Password and passphrase generator** with a strength meter, and Large Type for reading a password out.
- **Safe saving.** Every change is saved at once, with a backup. If another app changed the file, you can merge both sets of changes.
- **Light and dark mode.**

| Databases | Unlock | Edit |
| --- | --- | --- |
| <img src="docs/databases.png" width="260" alt="The list of databases"> | <img src="docs/unlock.png" width="260" alt="The unlock page"> | <img src="docs/editor.png" width="260" alt="Editing an entry"> |

It doesn't have AutoFill, passkey sign-in, a browser extension, cloud sync, an SSH agent, hardware keys or Windows Hello. Passkeys and other data it can't use are kept when it saves.

**Shortcuts** are KeeForge's, with <kbd>Ctrl</kbd> for <kbd>⌘</kbd>: <kbd>Ctrl</kbd>+<kbd>F</kbd> find · <kbd>Ctrl</kbd>+<kbd>N</kbd> new entry · <kbd>Ctrl</kbd>+<kbd>E</kbd> edit · <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>B</kbd> copy username · <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>C</kbd> copy password · <kbd>Ctrl</kbd>+<kbd>L</kbd> lock. The ≡ menu lists the rest.

## Security

- **No network.** The app never goes online. Website links open in your browser.
- **Auto-lock.** Databases lock after 5 minutes without input, and when the computer wakes from sleep. On Windows they also lock with the screen. You can change this in Settings.
- **Clipboard.** Copied values clear after 30 seconds by default. Windows and KDE are asked to keep them out of clipboard history; other Linux clipboard managers may still keep them.
- **Screen.** The app blurs while you use another one. On Windows its windows are also hidden from screenshots and recordings unless you turn that off.
- **On disk.** Passwords and keys are never stored. The database list (with the location of key files), the settings and the last 10 encrypted backups of each database are kept in `%LOCALAPPDATA%\KeeForge-X`, or `~/.local/share/KeeForge-X` on Linux. A backup still opens with the master key it was made with.

**Limits:** while a database is open, its contents are in memory as plain text, so malware running as you could read them. Screenshots aren't blocked on Linux. If another app writes to the database in the instant it is being saved, that change can be lost.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download), on any system. For Linux, use `linux-x64` in place of `win-x64`.

```bash
dotnet test
dotnet publish src/App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o build/win-x64
```

| Folder | What's in it |
| --- | --- |
| `src/App` | Windows and dialogs |
| `src/Core` | Reading, writing and encrypting databases |
| `tests` | Automated tests and the sample databases they open |
| `docs` | Pictures for this page |

## Credits and license

KeeForge-X is based on [KeeForge](https://github.com/KeeForge/KeeForge), a KeePass app for iPhone, iPad and Mac by [crazytan, miquno, ftorga and others](https://github.com/KeeForge/KeeForge/graphs/contributors). It was rewritten in C# for Windows and Linux in December 2026, and the sample databases in `tests/Fixtures` come from KeeForge. It isn't made or endorsed by the KeeForge authors.

Licensed under [GPL-3.0](LICENSE), like KeeForge. The libraries it includes are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
