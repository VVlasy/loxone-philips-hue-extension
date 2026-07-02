# LoxoneHueBridge

A C# .NET application that **emulates a Loxone Tree Extension** so that Philips
Hue lights appear in the Loxone Miniserver as native Tree RGBW lamps. The
Miniserver controls the (virtual) lamps; the bridge translates those commands
into Philips Hue API calls. Control flows **Loxone → Hue**.

The end goal is a Raspberry Pi appliance with a USB‑CAN adapter tapped onto a
Loxone Tree branch, making Hue bulbs usable in Loxone Config exactly like Loxone
hardware — rooms, scenes, schedules, and logic, with no cloud round‑trip.

> **Read [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) first.** It is the
> authoritative description of the design. This README is the operational quick
> start.

## How it works

```
Loxone Miniserver
      │  NAT command on the Tree bus (RGBW)
      ▼
USB-CAN adapter ──► WaveshareSerialCan ──► TreeExtension → RgbwDimmerTreeDevice
                                                      │  ValueChanged(r,g,b,w)
                                                      ▼
                                     LoxoneLinkService ──► HueService ──► Hue Bridge ──► bulb
```

- The Miniserver sees an emulated **Tree Extension** with RGBW **Tree devices**
  behind it — it never learns they are Hue lights.
- Each emulated device is bound at creation to one Hue light `Guid`; when the
  Miniserver sets its color, the bound light is updated via HueApi.
- The NAT protocol, device state machine, and **AES authorization** are provided
  by the sibling [`loxone-link-dotnet`](#dependency-loxone-link-dotnet) library.

## Features

**Working:**
- Emulated Tree Extension + RGBW Tree devices (via `loxone-link-dotnet`)
- Philips Hue integration (discovery, pairing, light/group/scene control) via HueApi
- Automatic provisioning: one emulated Loxone device per Hue light
- Configurable, hot‑reloadable mappings (`mappings.json`)
- Web dashboard: status, pairing, mappings, settings, live logs (SignalR)
- Structured logging (Serilog: console + rolling file)
- USB‑CAN backend (`WaveshareSerialCan`) + mock mode for development

**Not done yet** (see [`docs/ARCHITECTURE.md §9`](docs/ARCHITECTURE.md#9-known-gaps)):
- Config surface for the Miniserver AES key material (required for FW 10.3+)
- White (W) channel forwarding to Hue
- Per‑device Tree branch selection (currently hardcoded to `Right`)
- `loxone-link-dotnet` as a proper git submodule
- Docker image / systemd packaging / tests

## Dependency: `loxone-link-dotnet`

This solution depends on the sibling library `loxone-link-dotnet`, referenced by
relative path. **It must be checked out next to this repo** or the build fails:

```
<parent>/
├── loxone-link-dotnet/            # required sibling checkout
└── loxone-philips-hue-extension/  # this repo
```

```xml
<!-- LoxoneHueBridge.Core.csproj -->
<ProjectReference Include="..\..\loxone-link-dotnet\loxone-link-dotnet\loxone-link-dotnet.csproj" />
```

Until it is wired as a git submodule, clone it manually:

```bash
git clone <loxone-link-dotnet-url>   # as a sibling of this repository
```

## Getting started

### Prerequisites

- .NET 9 SDK (the library targets .NET 8; both restore together)
- A USB‑CAN adapter (Waveshare USB‑CAN) for real hardware — or use mock mode
- A Philips Hue Bridge on the same network
- For a real Miniserver on firmware 10.3+: the correct Loxone AES key material
  (extracted from hardware you own)

### Build & run

```bash
git clone <loxone-link-dotnet-url>              # sibling dependency (see above)
git clone <this-repo-url>
cd loxone-philips-hue-extension
dotnet build LoxoneHueBridge.sln
cd LoxoneHueBridge.Web
dotnet run
```

Open the dashboard at the URL printed on the console (e.g. `http://localhost:5000`).

### Configuration

`appsettings.json` (operational values live under `LoxoneHueBridge`):

```json
{
  "LoxoneHueBridge": {
    "CanInterface": "/dev/ttyUSB0",
    "CanBitrate": 125000,
    "MockMode": false,
    "HueBridge": {
      "AutoDiscover": true,
      "ManualIpAddress": null,
      "AppKey": null,
      "ApplicationName": "LoxoneHueBridge",
      "DeviceName": "LoxoneHueBridge"
    },
    "Mappings": {
      "ConfigFile": "mappings.json",
      "AutoSave": true
    }
  }
}
```

- **`CanInterface` is a serial port**, not a `can0` network device — the backend
  is `WaveshareSerialCan` (USB‑CAN over serial), e.g. `COM5` on Windows or
  `/dev/ttyUSB0` on the Pi.
- **`MockMode: true`** runs without hardware for UI/Hue development.
- **Never commit real Hue credentials.** Keep `AppKey` / bridge IP out of source
  control (user secrets or environment). If a key was committed, rotate it on the
  bridge.

### Mappings

Mappings bind an emulated extension/device serial to a Hue target and are stored
in `mappings.json`. They are normally created automatically by
`AutoMappingService` when the Hue bridge connects (one emulated Loxone device per
bulb). You can also edit them via the web UI.

## Web API

### Status
- `GET /api/status` — overall system status
- `GET /api/status/can` — CAN / link status
- `GET /api/status/hue` — Hue Bridge status

### Hue
- `POST /api/hue/discover` — discover Hue Bridge
- `POST /api/hue/pair` — pair with Hue Bridge
- `GET /api/hue/lights` / `groups` / `scenes`

## Raspberry Pi deployment

1. Install the .NET 9 ASP.NET Core runtime.
2. Plug in the USB‑CAN adapter and note its serial device (e.g. `/dev/ttyUSB0`);
   set `CanInterface` accordingly. (No SocketCAN / `ip link` setup is needed —
   this backend is serial, not kernel CAN.)
3. Physically tap the adapter onto a Loxone **Tree** branch; the emulated
   extension must sit at the end of the branch (see the protocol doc).
4. Provide the Miniserver AES key material (required on FW 10.3+).
5. Publish and run under systemd:

```bash
dotnet publish LoxoneHueBridge.Web -c Release -r linux-arm64 --self-contained
```

```ini
[Unit]
Description=LoxoneHueBridge
After=network.target

[Service]
Type=notify
ExecStart=/opt/loxone-hue-bridge/LoxoneHueBridge.Web
Restart=always
RestartSec=30
User=pi
Environment=ASPNETCORE_ENVIRONMENT=Production
WorkingDirectory=/opt/loxone-hue-bridge

[Install]
WantedBy=multi-user.target
```

## Documentation

- [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) — authoritative design (start here)
- [`docs/LoxoneLinkNATProtocol.md`](docs/LoxoneLinkNATProtocol.md) — NAT protocol spec
- `docs/LoxoneLink.py` — reference protocol implementation
- `docs/Hue CLIP API.html`, `docs/Q42.HueApi-README.md` — Hue API reference

## License

MIT — see [LICENSE](LICENSE).

## Acknowledgments

- [`loxone-link-dotnet`](../loxone-link-dotnet) — NAT protocol + Tree device emulation
- [HueApi](https://github.com/michielpost/HueApi) — Philips Hue API library
- [sarnau / Inside‑The‑Loxone‑Miniserver](https://github.com/sarnau/Inside-The-Loxone-Miniserver) — protocol and key‑extraction research
- [Serilog](https://serilog.net/) — structured logging
