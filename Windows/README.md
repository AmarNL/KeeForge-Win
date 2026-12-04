# KeeForge-Win

A KeePass password manager for Windows 10 and 11 (64-bit). It is an unofficial Windows version of
[KeeForge](https://github.com/KeeForge/KeeForge), rewritten in C# because KeeForge itself only runs on Apple devices.
It is not made or endorsed by the KeeForge authors.

## What works

- Open, edit, save and create KDBX 4 vaults with a password, key file or both. KDBX 3.1 vaults open read-only.
- Groups, search, notes, custom fields, attachments, one-time codes, password generator, Recycle Bin, entry history.
- Every change saves at once. The previous version goes to `%LOCALAPPDATA%\KeeForge-Win\Backups` (last 10 kept), and a
  vault changed by another app is never overwritten.
- Locks after 5 minutes without input. Copied values leave the clipboard after 30 seconds.

Not included from KeeForge: AutoFill, passkey sign-in, browser extension, WebDAV/FTP sync, hardware keys, merging, Windows Hello.
Passkeys and other data it does not show are kept when it saves.

Shortcuts: Ctrl+F search, Ctrl+N new entry, Ctrl+B copy username, Ctrl+C copy password, Ctrl+L lock.

## Build

Needs the .NET 10 SDK, on any system:

```bash
dotnet test Windows/tests/KeeForgeWin.Tests
dotnet publish Windows/src/KeeForgeWin.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o Windows/dist/win-x64
```

## License

GPL-3.0, like KeeForge (see `LICENSE`). Also uses .NET, Avalonia, SkiaSharp, HarfBuzzSharp and BouncyCastle (MIT) and ANGLE (BSD-3-Clause).
