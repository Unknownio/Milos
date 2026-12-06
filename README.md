# Milos

A small Windows 10/11 desktop tool (.NET 10, WPF) for stopping Windows services you don't need, and keeping them off after a reboot.

## What it does

- **Microsoft tab** — a curated list of non-essential Microsoft services (telemetry, error reporting, Xbox, retail demo, fax, Remote Registry, and so on). Two presets: *Safe* and *Aggressive*.
- **User Programs tab** — every third-party service on the machine (launcher helpers, OEM utilities, updaters). Nothing here is selected by default; you tick the ones you want stopped.
- **Core OS tab** — read-only. RPC, networking, audio, Defender, Store/AppX, Windows Update and similar are locked and can't be touched.
- **Pin Untouch** — lock any service so presets, the tray menu and the boot guard always skip it.
- **Block starting on boot** — stopped services are set to *Disabled* so Windows won't start them.
- **Boot guard in tray** — registers a logon scheduled task (`\Milos\BootGuard`, highest privileges, no UAC prompt) that starts Milos in the tray and re-stops everything in your boot list.
- **Tray menu** — left-click opens the window, right-click opens quick actions.
- **Restore** — the original startup type of every service is saved before the first change, so *Restore All Defaults* puts things back exactly as they were.

## Where your data is stored

Settings and backups are kept outside the repo, per machine:

```
C:\ProgramData\Milos\config.json            # boot list, pinned services, toggles
C:\ProgramData\Milos\baseline_backup.json   # original startup types
```

## Build

Requires the .NET 10 SDK.

```powershell
dotnet publish Milos.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o dist
```

Run `dist\Milos.exe`. It asks for Administrator rights; if you decline it opens in read-only preview mode.

## Command line

| Argument | Effect |
| --- | --- |
| `--tray --enforce` | Start hidden in the tray and apply the boot list (used by the boot guard task) |
| `--preview` | Open without requesting elevation |
| `--selftest` | Scan services and check the safety rules, then exit |

## Disclaimer

Disabling services can break features that depend on them. Everything is reversible from inside the app, but use it at your own risk.
