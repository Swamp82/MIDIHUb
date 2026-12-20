# Music Hub

A modular Windows app for your music gear. Switch modules on in **Options → Settings & modules…**:

| Module | What it does |
|---|---|
| **MIDI routing** (on by default) | Connect several USB-MIDI keyboards (or any MIDI gear through USB-MIDI adapter cables) and route, merge and split MIDI between them on a drag-and-drop **patch board**. |
| **Behringer FLOW 8** | Control a FLOW 8 mixer over USB from the PC (see below). |
| **MIDI clock** | One tempo for every device: tap tempo, start/stop for all, or follow another device's clock and pass it on (see below). |
| **CC mapping** | Turn a knob, fader or pedal into another controller on any device, rescaled or inverted (see below). |
| **Live scenes** | Save whole setups (wires, FLOW 8 snapshot, RC-5 memory) and switch with one click, a footswitch or a program change (see below). |
| **BOSS RC-5 Loop Station** | Big buttons for the looper, memory select, start/stop and a MIDI clock with tap tempo (see below). |

Each module has a button in the sidebar. The **⧉** button next to it opens the module in its own window, so with two
screens you can, for example, keep the patch board on one and the FLOW 8 mixer on the other. Windows reopen where you
left them. More modules can be added later (see `HubModules.cs`).

Example: three keyboards on USB plus two synths on USB-MIDI adapters. Keyboard 1 and 2 play the
Nord on different channels, and keyboard 3 is split, with its lower half going to the Nord and its
upper half, an octave up, going to the Minilogue.

## Features

- **Patch board.** Every MIDI device is a block. Drag from a block's ● to another block's ● to draw a
  wire, and each wire is a route. Move blocks freely, pan the board, and right-click for more.
  - Inputs (keyboards, controllers, an adapter's MIDI IN) send from their right side.
  - Outputs (synths, sound modules, an adapter's MIDI OUT) receive on their left side.
  - Wires light up green while MIDI flows. Dashed grey means switched off. Dashed red means a
    device is unplugged or busy.
- **Device detection.** Devices are picked up the moment you plug them in. Devices not on the board
  yet wait in the **Available devices** list, ready to be dragged on. New ones are marked *(new)*
  and announced with a notification. Unplugged devices stay on the board, greyed out, and their
  routes come back by themselves when you plug them in again.
- **Routing per wire:** merge (many → one), thru (one → many), input channel filter, output channel
  remap, **keyboard split** (lowest/highest key, with *Learn* by pressing a key), transpose
  (±4 octaves), velocity scaling or fixed velocity, and filters for notes, CC, program change,
  pitch bend, aftertouch, SysEx, clock, transport and active sensing.
  Several wires between the same two blocks give you several split zones.
- **No stuck notes.** The hub remembers which note each held key was sent as. A note-off always
  releases the right note, even if you change transpose, split or channel while holding it, or
  remove the wire.
- **PANIC** button (Ctrl+P): all notes off, all sound off and sustain off on every output.
- **MIDI monitor** showing every incoming message (note names, CC names, SysEx) and how many outputs
  it went to.
- **Matrix view** (second tab): the same routes as an input × output grid, plus a list of every route.
- **Nicknames** for devices. This matters when three identical adapters all show up as
  "USB MIDI Interface", "… (2)" and "… (3)".
- Presets (File → Save/Open preset). Everything is saved automatically to
  `%APPDATA%\Music Hub\config.json`.
- Runs in the notification area, can start with Windows, and only one copy runs at a time.

## Download / run

Grab `MusicHub.exe` from the **Actions** tab (latest *Build* run → *MusicHub-win-x64* artifact) or
from **Releases**. It is a single self-contained file: no installer and no .NET install needed.
Windows 10 or 11, 64-bit.

Windows SmartScreen may warn about an unsigned app the first time: *More info → Run anyway*.

## Behringer FLOW 8 mixer

Connect the FLOW 8 to the PC by USB; it appears as a MIDI port. Switch on the **Behringer FLOW 8** module (**Options → Settings & modules…**), then open it from the sidebar
(or right-click the FLOW 8 block on the board → **Open FLOW 8 mixer…**) to control it from the PC:

- **Channels**: gain, low cut, compressor, 48 V (Ch 1–2), 4-band EQ, pan/balance, sends to Monitor 1/2 and FX 1/2,
  mute, solo and level for Ch 1–4, 5/6, 7/8 and USB/BT.
- **Main & monitors**: level, limiter, 9-band EQ (and balance on Main); FX 1/2 return levels.
- **Effects & snapshots**: FX preset 1–16 and its two parameters, mute all FX, tap tempo, load snapshot 1–15, reset mixer.

The FLOW 8 only *receives* over USB MIDI: it never reports its settings. The panel therefore shows what Music Hub last
sent ("—" = not sent yet) and remembers it between sessions; **Send all to mixer…** pushes those values again.
Built from Behringer's published MIDI implementation (FLOW 8 quick start guide).

You can also wire a keyboard or controller to the FLOW 8 on the board — but its CC 1–19 on channels 1–16 move mixer
controls (for example CC 7 = fader), so use a route filter or channel mapping. The board's "Reset volume & controllers"
command is hidden for the FLOW 8, because it would set every fader to maximum.

**Follow the mixer (Bluetooth, experimental).** Over USB the FLOW 8 never reports its settings, so knobs turned on
the mixer itself don't show in the panel. Choose *Follow the mixer: every 2 seconds* (or slower) at the top of the
FLOW 8 page: Music Hub connects to the mixer over Bluetooth, asks it for a copy of all its settings, and the copy
arrives over the USB cable. The panel then moves to match, about 1–2 seconds behind the mixer (the mixer has no way
to announce a change as it happens). Needs Windows 10 1809 or newer with Bluetooth; close the FLOW app on your
phone, which can hold the Bluetooth link.

**Bluetooth only (no USB cable).** With *Follow the mixer* on and no USB connection, the settings copy is read from
the Bluetooth messages instead, and the panel still follows the mixer. Over Bluetooth only the **input faders 1–6**
can be moved so far (the only command seen in the FLOW app's traffic); everything else is shown but locked until its
command is known, so plug in USB for full control. Music Hub learns the Bluetooth fader scale from what the mixer
reports back. If the mixer's Bluetooth answer can't be read, Music Hub writes `flow8-bluetooth.log` next to
`config.json`; sending that file helps fix it.

This uses an unofficial protocol: the Bluetooth commands and the layout of the settings copy were worked out by the
[flow-8-midi](https://github.com/abelroes/flow-8-midi) project (Music Hub uses those facts, not its code). Some
positions in the copy may be wrong, so Music Hub checks itself: after you move a control on the panel, the next copy
must show that value; a control that doesn't match twice is no longer updated from the mixer
(`flow8SyncSkip` in `config.json`). A FLOW 8 firmware update could change the protocol.

Testing on real hardware: see the checklist in [`docs/TESTING.md`](docs/TESTING.md).

## MIDI clock

Switch on **MIDI clock** in Settings, then tick the devices that should get the clock.

- **Tempo:** − / +, type the BPM, or **TAP**. The beat lights show the bar.
- **START all / STOP all** start and stop every ticked device together.
- **Clock from:** *Music Hub* sends its own clock; pick an input instead to follow that device (e.g. the RC-5) and pass its clock and start/stop on to the ticked devices.
- **Footswitch…** learns a pedal, pad or key for tap tempo, start and stop.
- Each device must be set to follow external MIDI clock (RC-5: SYNC CLOCK = AUTO). While this module is on, the RC-5 page leaves the clock to it.
- A scene can set the tempo too (right-click a scene → *Tempo*).

## CC mapping

Switch on **CC mapping** in Settings and click **＋ Add mapping…**.

- **From:** the device, channel and controller. Click **Learn** and move the knob, fader or pedal.
- **To:** any device, channel and controller. **FLOW 8 control…** fills in a mixer fader, mute, pan or send.
- **Ranges:** use only part of the knob (e.g. 40–80) and/or send only part of the range (e.g. 20–100); **Invert** turns it upside down.
- The list shows each mapping's last value live. Mappings work even with the MIDI routing module off.

## Live scenes

Switch on **Live scenes** in Settings.

1. Connect the wires for your first song on the MIDI routing board, then on the Scenes page click **＋ Save current setup as a scene**.
2. Change the wires for the next song and save it too.
3. Click a scene (or press **1–9**, **← →**) to call it up.

- **No stuck notes:** wires that are the same in both scenes keep playing (a held note or pad carries on); every other wire releases its notes first.
- **FLOW 8 and RC-5:** right-click a scene to add a FLOW 8 snapshot (1–15) and/or an RC-5 memory (1–99) that load with it. These work even if those modules are switched off, as long as the device is connected.
- **Hands-free:** right-click a scene → *learn* and press a key, pad, footswitch, or send a program change from a keyboard. **Footswitch…** learns controls for *next* and *previous* scene.
- If you change the wires after calling a scene up, the page says so; **Update scene** saves the change into it.

## BOSS RC-5 Loop Station

Switch on **BOSS RC-5 Loop Station** in Settings. Connect the RC-5 by USB (or a USB-MIDI cable to its MIDI jacks); the page finds its port by name.

- **Pads (CC 80–87):** each pad sends its controller number with value 127 when pressed (and 0 when released, if *Send CC 0 on release* is on). What a pad does is set **on the RC-5**: SETUP → CONTROL → **CC#80…87 FUNC** (TRK PLY/STP, TRK STOP, TRK UND/RED, TRK CLEAR, TRK REVERSE, RHY STOP, VAR.CHANGE…). Right-click a pad to show the same function name on it.
- **Footswitch or key:** right-click a pad → *Press from a footswitch or key… (learn)*, then press a pedal, footswitch or key on any MIDI input. It works without wiring anything on the board.
- **Channel:** must match the RC-5's **RX CTL CH**.
- **Memory 1–99:** sent as program changes. If the RC-5 lands one memory off, switch *Memory 1 = program* between 0 and 1.
- **START / STOP:** MIDI start and stop.
- **Tempo:** type a BPM or tap it, and tick *Send MIDI clock to the RC-5*. On the RC-5 set **SYNC CLOCK = AUTO** so it follows.
- **From the RC-5:** pick its port under *From RC-5* and turn on its **CLOCK OUT** and **PC OUT** to see its tempo, play state and memory.

The RC-5 settings above come from BOSS's RC-5 reference manual; check yours there if a menu name differs.

## Good to know

- **One program per MIDI port.** Classic Windows MIDI drivers let only one program open a port at a
  time. A device marked *busy* is open in another program, usually a DAW. Close it and press F5.
  Turn off *Devices → Listen to all inputs* so Music Hub only opens the ports it actually routes.
- **Sending into a DAW on the same PC.** Install a virtual MIDI cable such as
  [loopMIDI](https://www.tobias-erichsen.de/software/loopmidi.html). It appears as an output here
  and as an input in your DAW.
- **Identical adapters.** Windows numbers identical devices in the order it finds them. If you
  replug them into different USB ports, "(2)" and "(3)" can swap. Keep each cable on the same port.
- Latency: messages are forwarded straight from the driver callback, with no polling or buffering.

## No sound?

1. Look at the **MIDI monitor**. Each note you play is an `IN` line. If it says **→ sent to 1**, an
   `OUT` line for the receiving device follows it. If it says **→ not routed**, there is no wire, the
   wire is switched off, or its channel or split settings filter the note out.
2. Right-click the receiving block → **Send test note**. If channel 1 gives no sound, try the other
   channels. The instrument may listen on a different MIDI channel. Set that channel as the wire's
   *Send on channel*.
3. Many USB keyboards show up as **several ports**, for example `FM1` and `MIDIOUT2 (FM1)`. Usually
   only one of them plays the built-in sounds, so try the other one.
4. Check the instrument's own MIDI settings: MIDI receive turned on, USB as the MIDI source, and the
   right receive channel.
5. A controller keyboard with no built-in sounds can't make sound from MIDI. Route it to a synth
   instead.
6. If a block says **sending failed**, Windows refused the message. Unplug and replug the device,
   then press F5.

## Building

Requires the .NET 8 SDK.

```bash
dotnet test tests/MidiHub.Core.Tests
```

```bash
dotnet publish src/MidiHub/MidiHub.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## Project layout

| Path | What |
| --- | --- |
| `src/MidiHub.Core` | Platform-independent routing engine: routes, filters, split/transpose, held-note tracking, config. Unit-tested. |
| `src/MidiHub/Midi` | Windows MIDI (WinMM) device access, hot-plug, SysEx, the engine that ties devices to the router. |
| `src/MidiHub/UI` | WinForms UI: patch board, device palette, matrix, route editor, monitor. |
| `tests/MidiHub.Core.Tests` | xUnit tests for the routing engine. |
