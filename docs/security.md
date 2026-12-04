# How KeeForge-Win protects your vault

- **Opening:** the vault's key-derivation cost is limited before any work runs, and every block is authenticated before it is read.
- **Saving:** the app checks that the file hasn't changed since you opened it, backs up the old file, reads the new data back, then replaces the file. If another app writes in the moment between the check and the replacement, that change can still be lost.
- **On disk:** only recent vault locations and encrypted backups are stored, in `%LOCALAPPDATA%\KeeForge-Win`. Passwords and keys are never stored.
- **Network:** the app makes no network requests. Opening a website link passes an `http` or `https` address to your browser.
- **Clipboard:** copied values ask Windows to keep them out of clipboard history and cloud sync. They are cleared after 30 seconds, or when the vault locks.

## Limits

- Field values are plain text in memory while a vault is open, and can't be reliably wiped after locking. Malware running as you, or a memory dump, can read them.
- Screenshots and screen recording are not blocked.
- The `.exe` is not code-signed and does not update itself.
