# AGENTS.md

KeeForge-Win is a C# (.NET 10, Avalonia) KeePass app for Windows and Linux. `README.md` describes the folders and the build.

- Choose the simplest implementation that fully meets the requirement. Use existing dependencies before adding new ones.
- A save must never lose data. Edit the vault's XML in place so unknown elements survive, and keep the conflict check, backup and read-back in `Vault.Save`.
- Keep key derivation and file work off the UI thread.
- Add a focused test for any change to vault reading or writing, and run `dotnet test`.
- Comment only what the code cannot say, in one short line.
- Update `docs/security.md` when storage, encryption, network use or the clipboard changes.
- Add user-facing changes to `CHANGELOG.md`.
- Sign off every commit (`git commit -s`).
