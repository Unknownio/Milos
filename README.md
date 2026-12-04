# SvcTrim

A native, lightweight Windows 10/11 desktop utility (`.NET 10 / WPF`) for stopping and suppressing non-essential Microsoft background services — plus optional manual control over third-party user program services in the same boot package.

## Output Executable

- **Standalone Binary:** `dist\SvcTrim.exe`
- Double-clicking `SvcTrim.exe` prompts for **Administrator** elevation via Windows UAC (or runs in Read-Only Preview Mode if declined).

## Key Features

1. **Three-Tab Service Control**
   - **Microsoft Services:** Curated non-essential Windows 10/11 services (`Safe` and `Aggressive` tiers). Presets only auto-select services in this tab.
   - **User Programs (Manual Selection):** Lists all third-party / user-installed Windows services (e.g., OEM utilities, game launcher helpers, updater daemons) unchecked by default. Manually check any user program services you want to stop — they combine seamlessly into **`Stop Selected (X MS + Y User)`** and are saved into the **exact same Boot Suppression Package & Baseline Backup** as Microsoft services.
   - **Core Protected (Read-Only):** Core Windows OS internals (RPC, Networking, Wi-Fi, Audio, Defender, AppX/Store, Windows Input) are hard-locked so Windows stability is never compromised.

2. **Pin Untouch (Per-Service Exclusion Lock)**
   - Click **Pin Untouch** on any Microsoft or User service (for example, `Spooler` if you use a printer, or Xbox services if you play PC Game Pass) to lock it as **Untouched**.
   - Pinned services cannot be checked accidentally and are automatically skipped by **Safe MS**, **Aggressive MS**, Boot Guard, and Taskbar Tray quick actions.

3. **Keep Off at Boot (Unified MS + Manual User Package)**
   - Toggling **Keep off on boot** sets stopped Microsoft and manually-stopped User services to `Disabled` and registers an elevated Windows Logon Scheduled Task (`\SvcTrim\BootGuard`) with `HighestAvailable` privileges (no UAC popup at login, works on AC and battery power).
   - Launches silently into the taskbar notification area (`--tray --enforce`) and keeps your entire saved package off across reboots.

4. **Taskbar Tray Menu & Baseline Backup**
   - **Left-click** the tray icon to open SvcTrim; **right-click** to open the compact dark Windows 11 flyout menu.
   - Every modified Microsoft or User service has its original Windows startup configuration snapshotted to `C:\ProgramData\SvcTrim\baseline_backup.json` before first change, so **Restore All Defaults** reverts everything cleanly.

## Building from Source

```powershell
dotnet publish SvcTrim.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o dist
```
