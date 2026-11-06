# CozmoAPRS

Lightweight configurable APRS client for satellite and terrestrial RF operations.

Built with **.NET 10** and **Avalonia UI** (dark theme by default). Targets **Windows** and **Linux** (Debian / Fedora).

## Features (v1)

- Messaging-first main window (Direct Inbox / Messages / Beacons / Outbox tree + detail + history)
- “Only show direct packets” traffic-tree filter (hides digipeated-only RX; persists in settings)
- APRS, TNC (Network KISS + Serial KISS), and APRS-IS configuration panels
- Unified KISS TNC service: TCP and serial transports, keepalive / broken-link detection, auto-reconnect
- AX.25 UI frame encode/decode + APRS message/position info fields over KISS
- APRS-IS / TNC connection stoplights, plus an RX stoplight (grey idle; green ~0.5s on any RF packet heard from the TNC)
- Message history colors: own TX (red), successful RF→iGate write (green), APRS-IS errors (amber), optional APRS-IS debug (sky) — connect/disconnect / `# logresp` / iGate submits when enabled in APRS-IS Config
- Double-click a callsign in message history/detail to open `https://aprs.fi/?c=raw&call=…` in the default browser
- Double-click GPS coordinates (history, detail, beacon text, APRS Config location) to open `https://aprs.fi/#!call=…` for the associated station
- UTC timestamps with trailing `Z`
- RF→iGate policy:
  - Local TX is sent via TNC only (never pushed directly to APRS-IS)
  - Packets **heard over RF** (TNC) may be iGated when **Enable RF to iGate** is on, filtered by submit mode: direct-only, all, or **direct + listed digis** (default mode; digis `RS0ISS,DP0SNX,BJ1SI`)
  - Messaging UI never displays APRS-IS-sourced traffic

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (Avalonia 12 recommended TFM)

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
dotnet test CozmoAPRS.slnx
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

App data lives under the OS app-data folder:

| File | Purpose |
|------|---------|
| `settings.json` | APRS / TNC / APRS-IS config (incl. debug-to-history), paths, callsign, recent callsigns, tree pane width, history pane height, “Only show direct packets” |
| `messages.json` | Direct Inbox / Messages / Beacons / Outbox source data + message history (UTC+Z) |

- Windows: `%AppData%\CozmoAPRS\`
- Linux: `~/.config/CozmoAPRS/` (via `ApplicationData`)

Message traffic is reloaded into the tree on startup so conversations survive restarts. RF→iGate rules are unchanged (local TX never pushed directly to APRS-IS; only TNC-heard RF may be iGated; no IS-sourced message display).

Set your **callsign** in **APRS Config** before transmitting. APRS-IS passcode is required to iGate RF-heard data.

## Testing TNC modes

### Network KISS (TCP)

1. Run a KISS TCP server (e.g. Dire Wolf `AGWPORT`/`KISSPORT`, or a kissutil/TCP bridge) on `127.0.0.1:8100` (default).
2. **TNC Config** → mode **NetworkKiss** → host/port → enable **Automatically Reconnect**.
3. Click the TNC stoplight (or restart with auto-connect) until status shows **TNC Connected to host:port**.
4. Send Message (F6) / Send Beacon (F1) — AX.25 UI over KISS; digipeater **via** = APRS Config Path. Messages are `:ADDRESSEE:text{id` (APRS 1.0.1); beacons are uncompressed/compressed position + comment from GPS Location + Beacon Comment.
5. Traffic heard on the TNC appears in the tree; with APRS-IS connected and **Enable RF to iGate**, heard packets are iGated as TNC-2 text.

### Serial KISS

1. Connect a KISS-capable TNC (or USB serial KISS modem) and note the port (`COM3`, `/dev/ttyUSB0`, etc.).
2. **TNC Config** → mode **SerialKiss** → set **COM port**, **baud** (often 9600), **data bits** (8), **parity** (None), **stop bits** (1), **flow control** (Hardware is common), **RF speed** (1200/9600 — operator/TNC-side), **EOL** (CR default; KISS data path is still binary FEND framing).
3. Save, then connect via the TNC stoplight (or auto-reconnect).
4. Status should read like `TNC Connected to COM3@9600 RF1200`.
5. Exercise send/receive the same as TCP; broken cable / port close should drop to Disconnected and reconnect when **Automatically Reconnect** is checked.

## Design notes

See [`CozmoAPRS design.txt`](CozmoAPRS%20design.txt) for the product design requirements.

## License

GPL-3.0 — see [`LICENSE`](LICENSE).
