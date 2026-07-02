# Architecture

> **The one thing to know:** this project **emulates a Loxone Tree Extension**.
> Philips Hue lights are presented to the Loxone Miniserver as native Tree RGBW
> lamps. The Miniserver is the master; it controls the (virtual) lamps, and the
> bridge translates those commands into Hue API calls. Control flows
> **Loxone → Hue**, not the other way around.

## 1. Goal

The end product is a small always‑on appliance (a Raspberry Pi with a USB‑CAN
adapter tapped onto a Loxone Tree branch) that makes Philips Hue lights appear
in Loxone Config as ordinary Tree devices. Once mapped, a Hue bulb behaves like
any other Loxone RGBW Tree lamp: it can be placed in rooms, driven by lighting
controllers, scenes, schedules, and logic blocks, with no cloud round‑trip and
no HTTP integration on the Miniserver side.

The Miniserver never learns that these are Hue lights. It sees a Tree Extension
with a set of RGBW devices behind it, exactly as if Loxone hardware were wired
to the branch.

## 2. Direction of control (why this matters)

There are two conceivable ways to bridge Loxone and Hue, and they are opposites:

| | Master | Slave | Who this project builds |
| --- | --- | --- | --- |
| **Listen / sniff** | Loxone | drives real Loxone lamps; bridge observes the bus and mirrors state onto Hue | ❌ not this |
| **Emulate** | Loxone | drives *virtual* Tree lamps that are actually Hue | ✅ **this** |

This project is an **emulator**. That decision drives everything below: we join
the Tree bus as a device (not a passive tap), we must complete the Miniserver's
NAT assignment and cryptographic authorization handshakes, and the meaningful
data flow is Miniserver output commands → Hue.

Some early "listener" scaffolding still exists in the codebase (see
[§8](#8-vestigial-listener-code)). It is **not** the design and should be read
as dead code pending removal.

## 3. Repositories

The solution spans two sibling repositories that must be checked out next to
each other:

```
<parent>/
├── loxone-link-dotnet/          # protocol + device-emulation library (net8.0)
└── loxone-philips-hue-extension/ # this repo: Hue bridge + web UI (net9.0)
```

`LoxoneHueBridge.Core.csproj` references the library by relative path:

```xml
<ProjectReference Include="..\..\loxone-link-dotnet\loxone-link-dotnet\loxone-link-dotnet.csproj" />
```

Because it is a bare relative reference, `loxone-link-dotnet` must be present at
that location for the solution to build. Track it as a git submodule (or vendor
it) so a fresh clone is buildable — see [§9](#9-known-gaps).

### `loxone-link-dotnet` (the emulation engine)

A reusable .NET library that speaks the Loxone Link **NAT protocol** over CAN and
emulates extensions and Tree devices. What it provides:

- **NAT frames & CRC** — 29‑bit CAN IDs, fragmented payloads, STM32‑compatible
  CRC (`NatProtocol/Core`).
- **Device state machine** — Offer → NAT assignment → Parked/Online, keep‑alive
  (`DeviceStateMachine`).
- **Message handlers** — Alive, Version, Ping, TimeSync, Identify, SearchDevices,
  ExtensionsOffline, WebServices text, plus fragmented SendConfig, firmware
  update, and **crypto challenge** handlers.
- **Cryptographic authorization** — `LoxoneCryptoCanAuthentication` implements
  the AES‑128‑CBC challenge/response and the legacy hash‑based key derivation.
  See [§6](#6-authorization).
- **Tree extension + devices** — `TreeExtension` routes two Tree branches;
  `RgbwDimmerTreeDevice`, `LedSpotRgbwTreeDevice`, `LedSpotWwTreeDevice` are
  emulated lamps that raise `ValueChanged` when the Miniserver sets a color.
- **CAN adapters** — `WaveshareSerialCan` (USB‑CAN over a serial/COM port, full
  variable‑length frame protocol) and `SocketCan` (Linux, scaffold).

### `loxone-philips-hue-extension` (this repo)

The application layer: Hue integration, mapping persistence, background
services, and the web UI.

- `LoxoneHueBridge.Core` — services (below).
- `LoxoneHueBridge.Web` — ASP.NET Core Razor Pages dashboard, REST API, SignalR
  log streaming, pairing/mappings/settings UI.

## 4. Data flow

The load‑bearing path — a Miniserver command reaching a bulb:

```
Loxone Miniserver
      │  (NAT command on the Tree bus, e.g. composite RGBW 0x88)
      ▼
USB-CAN adapter  ──►  WaveshareSerialCan          [loxone-link-dotnet]
      │
      ▼
TreeExtension → RgbwDimmerTreeDevice              [loxone-link-dotnet]
      │  raises ValueChanged(r,g,b,w)
      ▼
LoxoneLinkService  (AddDeviceToExtensionAsync handler)   [this repo]
      │  looks up the Hue id bound to this device
      ▼
HueService.SetLightColorAsync  ──►  HueApi  ──►  Hue Bridge  ──►  bulb
```

The device‑to‑Hue binding is captured when the device is created: each emulated
`RgbwDimmerTreeDevice` is constructed with the `Guid` of the Hue light it
represents, and its `ValueChanged` handler pushes straight to that light. There
is **no runtime NAT‑id → Hue lookup table** on the hot path — the mapping is
baked into the closure at device‑creation time (`LoxoneLinkService.AddDeviceToExtensionAsync`).

## 5. Services (Core)

| Service | Role |
| --- | --- |
| `LoxoneLinkService` | Owns the CAN adapter and the emulated extensions/devices. Creates a `TreeExtension` per extension serial and `RgbwDimmerTreeDevice`s per Hue light; wires each device's `ValueChanged` to `HueService`. |
| `HueService` | Talks to the Hue Bridge via HueApi: discovery, pairing, light/group/scene queries, `SetLightColorAsync`. |
| `MappingService` | Persists the extension/device‑serial → Hue‑target mappings to `mappings.json`; hot‑reloads on change. |
| `AutoMappingService` | On Hue connect, walks the bulb list and ensures each has an emulated Loxone device: reuses existing mappings, allocates a device serial (`0xF0000001+`) and extension (max 50 devices each) for new bulbs, and calls `LoxoneLinkService.AddDeviceToExtensionAsync`. This is the real, working provisioning path. |
| `ConfigurationUpdateService` / `ConfigurationWriter` | Hot‑reload and persistence of `appsettings`‑level config. |
| Background services | `LoxoneLinkBackgroundService` starts the link service and loads mappings; `HueBackgroundService` discovers/connects the bridge and triggers auto‑mapping on first successful connection; `HeartbeatService` logs liveness. |

## 6. Authorization

A Miniserver running firmware **10.3+** challenges every extension/device on the
Tree bus. A device that cannot answer the AES challenge is put **offline** with
*"Authorization failed"* — so this is make‑or‑break for real hardware, not
optional.

This is **implemented in the library**, not in this repo:

- `LoxoneCryptoCanAuthentication.DecryptInitPacket` decrypts the challenge
  (AES‑128‑CBC, key/IV derived from the device serial and the Loxone AES
  key/IV material).
- `SolveChallenge` derives the response key/IV from the device ID + challenge
  random via the RS/JS/DJB/DEK hash chain.
- `CryptChallengeFragmentedMessageHandler` validates the `0xDEADBEEF` header,
  builds an encrypted reply, sends it, and sets `IsAuthorized`.

**Operational requirement:** you must supply the correct AES key material for
your own Miniserver. The library exposes `LoxoneCryptoEncryptedAESKey` /
`LoxoneCryptoEncryptedAESIV` (and legacy key/IV) as inputs; extract them from
hardware you own (e.g. sarnau's `downloadLoxoneAESKeys.py`). This repo does not
yet surface a configuration slot for that material — see [§9](#9-known-gaps).

## 7. CAN backend

The real backend is **`WaveshareSerialCan`** — a USB‑CAN dongle on a serial/COM
port, **not** kernel SocketCAN. `LoxoneLinkService.StartAsync` constructs it as:

```csharp
new WaveshareSerialCan(config.CanInterface, 2_000_000, 125_000, _logger);
```

`config.CanInterface` is therefore a serial port name (`COM5` on Windows,
`/dev/ttyUSB0`‑style on the Pi), **not** a `can0` network interface. The
`SocketCANSharp` package reference and the `SocketCan` adapter are leftovers
from the earlier design and are not on the active path.

Physical setup: the adapter taps a Loxone **Tree** branch, and per the protocol
the emulated extension must sit at the end of the branch. Tree branch selection
is currently hardcoded to `TreeBranches.Right` in
`LoxoneLinkService.AddDeviceToExtensionAsync`.

## 8. Vestigial listener code

These pieces belong to the abandoned "listen and mirror to Hue" design. They
are inert on real hardware and should be removed or clearly quarantined:

- **`NatParser`** and the `NatToHueMapper` logic in `MappingService` — consume a
  `FrameReceived` event to translate inbound frames to Hue calls. On real
  hardware nothing raises `FrameReceived`: `WaveshareSerialCan` frames are
  handled inside the library's device state machine, not surfaced to this event.
- **`LoxoneLinkService.SimulateFramesAsync`** — the only producer of
  `FrameReceived`, and only in `MockMode`. Its frame‑construction loop is also
  half‑stubbed (the per‑device pre‑seed loop computes `deviceSerial` and discards
  it).
- **`AutoMappingService.RegisterDiscoveredDeviceAsync`** and
  `GenerateSampleMappingsAsync` — never called; there is no real inbound device
  discovery in the emulator model (we *create* devices, we don't discover them).
- The `LoxoneLinkBackgroundService` `FrameReceived` subscription and its
  10‑minute `PeriodicTimer` whose body is empty.

## 9. Known gaps

Concrete, still‑open items (tracked here so the design doc and reality stay
honest):

- **Submodule not wired.** `loxone-link-dotnet` is a bare relative
  `ProjectReference`; a fresh clone won't build. Add it as a git submodule and
  document checkout.
- **AES key material has no config surface.** The library needs the Miniserver's
  AES key/IV; this repo has nowhere to configure it yet.
- **Leaked Hue credential.** `appsettings.Development.json` commits a real Hue
  `AppKey` and bridge IP. Rotate the key on the bridge and remove it from source
  control (move to user secrets / environment).
- **White channel unmapped.** The `ValueChanged` handler forwards R/G/B only;
  the W channel is a TODO.
- **Tree branch hardcoded** to `Right`; should be per‑device configurable.
- **Extension identity hardcoded.** `TreeExtension` is built with fixed HW/FW
  versions and app‑generated serials; these should be deliberate/config‑driven.
- **`net9.0` app vs `net8.0` library.** The app targets net9.0 while the library
  targets net8.0 — fine to reference, but worth aligning intentionally.

## 10. Reference material

- `docs/LoxoneLinkNATProtocol.md` — the NAT protocol spec (CAN ID layout, NATs,
  Tree Base Extension, device commands).
- `docs/LoxoneLink.py` — reference protocol implementation.
- `docs/Hue CLIP API.html`, `docs/Q42.HueApi-README.md` — Hue API reference.
