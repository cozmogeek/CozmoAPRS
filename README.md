# CozmoAPRS

Lightweight configurable APRS client for satellite and terrestrial RF operations.

Built with **.NET 8** and **Avalonia UI** (dark theme by default). Targets **Windows** and **Linux** (Debian / Fedora).

## Features (v1 scaffold)

- Messaging-first main window (Direct Inbox / Messages / Beacons / Outbox tree + detail + history)
- APRS, TNC (Network KISS + Serial KISS settings), and APRS-IS configuration panels
- TCP KISS TNC connect / keepalive / auto-reconnect
- APRS-IS connection state with stoplight status indicators
- UTC timestamps with trailing `Z`
- RF→iGate policy:
  - Local TX is sent via TNC only (never pushed directly to APRS-IS)
  - Packets **heard over RF** (TNC) may be iGated when **Enable RF to iGate** is on — including digipeated/satellite echoes of your own traffic
  - Messaging UI never displays APRS-IS-sourced traffic

## Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Linux packages (Avalonia)

Debian / Ubuntu:

```bash
sudo apt update
sudo apt install libx11-dev libice-dev libsm-dev libfontconfig1
```

Fedora:

```bash
sudo dnf install libX11-devel libICE libSM fontconfig
```

## Build

From the repository root:

```bash
dotnet build CozmoAPRS.slnx
```

## Run

```bash
dotnet run --project src/CozmoAPRS/CozmoAPRS.csproj
```

### Windows publish

```bash
dotnet publish src/CozmoAPRS/CozmoAPRS.csproj -c Release -r win-x64 --self-contained false -o artifacts/win-x64
```

### Linux publish

```bash
dotnet publish src/CozmoAPRS/CozmoAPRS.csproj -c Release -r linux-x64 --self-contained false -o artifacts/linux-x64
```

## Configuration

Settings are stored under the OS app-data folder:

- Windows: `%AppData%\CozmoAPRS\settings.json`
- Linux: `~/.config/CozmoAPRS/settings.json` (via `ApplicationData`)

Set your **callsign** in **APRS Config** before transmitting. Configure Network KISS (default `127.0.0.1:8100`) or Serial KISS in **TNC Config**. APRS-IS passcode is required to send (iGate) data.

## Design notes

See [`CozmoAPRS design.txt`](CozmoAPRS%20design.txt) for the product design requirements.

## License

GPL-3.0 — see [`LICENSE`](LICENSE).
