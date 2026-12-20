# Music Hub: test checklist

Tick each box as you go. When something fails, note what you did, what you expected, and what happened, plus a
screenshot if you can. The files worth sending back are listed at the end.

> **Before you start:** turn your speakers and headphones **down**. Some tests move faders to full, reset the mixer
> or switch on 48 V phantom power. Unplug ribbon microphones from FLOW 8 channels 1–2.

## 1. Install and first start

- [ ] Quit the old **MIDI Hub** (right-click its icon next to the clock → Exit).
- [ ] Unzip `MusicHub-win-x64.zip` and run **`MusicHub.exe`**. The title bar says **Music Hub**.
- [ ] **Help → About** shows the new version (not `1.0.0+39818fc…`).
- [ ] Your routes, nicknames and board layout from MIDI Hub are still there.
- [ ] If you used **Start with Windows** before, it now starts Music Hub after a restart.
- [ ] Delete the old `MidiHub.exe`.

## 2. Modules and windows

- [ ] The sidebar shows **Music Hub**, **MIDI routing**, and **⚙ Settings** at the bottom.
- [ ] **Options → Settings & modules…** (or Ctrl+,) opens Settings; switch on **Behringer FLOW 8**. A FLOW 8 button appears in the sidebar.
- [ ] Switching **MIDI routing** off stops all routing (a keyboard no longer plays the synth); switching it on again restores it.
- [ ] **⧉** next to FLOW 8 opens it in its own window. With two screens it opens on the other screen.
- [ ] Move or resize that window, quit Music Hub and restart: it comes back in the same place, and so does the main window.
- [ ] Closing the FLOW 8 window puts the FLOW 8 page back in the main window.
- [ ] Minimizing the main window to the tray leaves the FLOW 8 window open; double-clicking the tray icon brings everything back.

## 3. MIDI routing

- [ ] All devices are listed: Casio, Popstrings SMK, SMC-Mixer, FLOW 8, MODEL D.
- [ ] Drag a device onto the board; wire **Casio → SMK**: playing the Casio sounds on the SMK.
- [ ] The monitor shows **IN** lines for the Casio and **OUT** lines to the SMK.
- [ ] Right-click an output block → **Send test note**: the device plays.
- [ ] **PANIC** stops hanging notes.
- [ ] Unplug a device and plug it back in: it disappears, comes back, and its routes work again.
- [ ] Right-click the **FLOW 8** output block: there is **no** "Reset volume & controllers" item, and there is **Open FLOW 8 mixer…**.

## 4. FLOW 8 over USB

On the FLOW 8 page, the port box shows **FLOW 8 MIDI OUT** without you choosing it.

Each control should move the mixer straight away:

- [ ] Fader on Ch 1, Ch 5/6, USB/BT
- [ ] Mute and Solo
- [ ] Gain, Low cut, Compressor (not on USB/BT, which shows "—")
- [ ] 48 V on Ch 1–2 only (careful, see the top of this page)
- [ ] EQ High / Hi mid / Lo mid / Low; Pan (Ch 1–4), Balance (Ch 5/6, 7/8, USB/BT)
- [ ] Sends: Mon 1, Mon 2, FX 1, FX 2
- [ ] **Main & monitors:** Main, Monitor 1 and Monitor 2 levels; Limiter; 9-band EQ; Main balance; FX 1/2 return levels
- [ ] **Effects & snapshots:** FX 1/2 preset; Parameter 1 and 2; **Mute all FX**; **Tap tempo** (BPM shown; use a delay preset 1–12 on FX 2)
- [ ] Load snapshot 1 (and another one you have saved)
- [ ] **Reset mixer…** asks first, then resets (only if you're OK losing unsaved settings)
- [ ] Quit and restart Music Hub: the panel shows the values you last sent.
- [ ] **Send all to mixer…** puts them back on the mixer.

## 5. Follow the mixer (USB + Bluetooth)

Close the FLOW app on your phone first. Set **Follow the mixer** to **every 2 seconds**.

- [ ] The status goes to "Connected to … over Bluetooth", then "Following the mixer · updated hh:mm:ss".
- [ ] Right after connecting, the whole panel jumps to the mixer's current settings.
- [ ] Move a **fader on the mixer**: the panel follows within about 2 seconds.

Do the same on the mixer for each kind of control, and note any that **don't follow** or show a **wrong value**:

- [ ] Mute, Solo
- [ ] Gain, Low cut, Compressor, 48 V
- [ ] EQ (4 bands), Pan/Balance
- [ ] Sends (Mon 1/2, FX 1/2)
- [ ] Main / Monitor 1 / Monitor 2 levels, limiter, 9-band EQ
- [ ] FX presets and parameters
- [ ] Load a snapshot **on the mixer**: the panel updates.
- [ ] While you drag a control in the panel, it is **not** pulled back mid-drag.
- [ ] Switch the mixer off and on: the status says the connection was lost, and it reconnects by itself.

## 6. Bluetooth only (no USB cable)

Unplug the USB cable and keep **Follow the mixer** on.

- [ ] The status line says **"No USB: connected by Bluetooth only…"**.
- [ ] The panel still follows the mixer (move a fader on the mixer).
- [ ] Faders **Ch 1, 2, 3, 4, 5/6, 7/8** in the panel move the mixer.
- [ ] After a couple of moves, the fader lands where you put it (the app learns the scale).
- [ ] Every other control shows the mixer's value but **can't be changed** (it's locked).
- [ ] Clicking a snapshot says it needs the USB cable.
- [ ] Plug USB back in: every control works again.

If the panel never updates over Bluetooth only, note the message in the status line and send `flow8-bluetooth.log`.

## 7. BOSS RC-5

On the RC-5 first: SETUP → CONTROL → CC#80 FUNC = TRK PLY/STP, CC#81 = TRK STOP, CC#82 = TRK UND/RED, CC#83 = TRK CLEAR; RX CTL CH = 1; MIDI → SYNC CLOCK = AUTO, CLOCK OUT and PC OUT on.

- [ ] Settings → switch on **BOSS RC-5 Loop Station**. The RC-5 page appears in the sidebar.
- [ ] The RC-5's port is picked by itself (or appears at the top of the list). Status says "Ready."
- [ ] **TRK PLY/STP** pad starts recording, a second press plays, **TRK STOP** stops.
- [ ] **TRK UND/RED** and **TRK CLEAR** pads work.
- [ ] Same results with *Send CC 0 on release* off. Note which one the RC-5 prefers.
- [ ] Memory ◀ ▶ changes the RC-5's memory to the same number. If it's one off, switch *Memory 1 = program* and try again.
- [ ] Click the memory number, type 25 → the RC-5 goes to memory 25.
- [ ] **START** and **STOP** start and stop the RC-5.
- [ ] Set 90 BPM, tick *Send MIDI clock*: the RC-5 shows 90 BPM (rhythm/loop at that tempo). Tap tempo 4 times: the BPM follows.
- [ ] Pick *From RC-5*: "From the RC-5" shows its tempo, playing/stopped, and the memory follows when you change it on the RC-5.
- [ ] Right-click a pad → learn → press a key on the SMK or a footswitch: that key now presses the pad.
- [ ] Untick *Send MIDI clock* and switch the module off in Settings: the RC-5 stops following, and its port is released.

## 8. Live scenes

- [ ] Settings → switch on **Live scenes**. The Scenes page appears.
- [ ] On the board, wire Casio → SMK-37. On Scenes, **＋ Save current setup as a scene**, call it "A".
- [ ] On the board, remove that wire and wire Casio → FM-1. Save as "B".
- [ ] Click "A": the board shows Casio → SMK-37 and the Casio plays the SMK. Click "B": it plays the FM-1.
- [ ] Hold a chord on the Casio and switch from A to B: the SMK notes stop (no stuck notes).
- [ ] Make a scene "C" with **both** wires. Hold a note, switch between B and C: the FM-1 note keeps sounding (that wire is in both).
- [ ] Keys **1**, **2**, **3** and **← →** call up scenes when the Scenes page is focused.
- [ ] Change a wire after calling "A": "wires changed since it was saved" appears; **Update scene** makes it go away.
- [ ] Right-click "A" → FLOW 8 snapshot 1, "B" → snapshot 2: switching scenes loads them on the mixer.
- [ ] Right-click "A" → RC-5 memory 1, "B" → memory 2: switching scenes changes the RC-5 memory.
- [ ] Right-click "B" → learn → press a key on the SMK: that key calls up "B".
- [ ] **Footswitch…** → *Next scene: learn* → press a pedal or pad: it steps through the scenes, wrapping round.
- [ ] Close and reopen Music Hub: the scenes, their triggers and which one is live are remembered.

## 9. MIDI clock

- [ ] Settings → switch on **MIDI clock**. Tick the RC-5 (SYNC CLOCK = AUTO on the RC-5) and any synth that follows clock.
- [ ] Set 100 BPM: the RC-5 shows 100. The beat lights blink in time.
- [ ] **TAP** four times at a steady speed: the BPM follows.
- [ ] **START all** / **STOP all** start and stop the RC-5 (and the other ticked devices).
- [ ] The RC-5 page's clock tickbox now says the clock module sends the clock.
- [ ] **Clock from:** pick the RC-5 (CLOCK OUT on): the BPM shows the RC-5's tempo and the other ticked devices follow it.
- [ ] **Footswitch…** → Tap tempo → press a pedal or pad: tapping it sets the tempo.
- [ ] Right-click a scene → Tempo → 140: calling up that scene sets 140 BPM.

## 10. CC mapping

- [ ] Settings → switch on **CC mapping**. **＋ Add mapping…** → **Learn** → turn a knob on the SMK-37: From fills in.
- [ ] **FLOW 8 control…** → *Ch 1 fader* → OK. Turning the knob moves the FLOW 8's channel 1 fader. "Now" shows the values.
- [ ] Edit it: *Send the range* 0–100 and **Invert**: the knob now works backwards and never goes above 100.
- [ ] Untick the mapping: the knob stops moving the fader. Tick it again: it works.
- [ ] Map a knob to a synth's filter (e.g. CC 74 → FM-1 CC 74): the sound changes.
- [ ] Unplug the target device: the mapping turns grey and the status line says so.

## What to send back

- [ ] Screenshots of anything wrong
- [ ] `%APPDATA%\Music Hub\config.json`: the line `flow8SyncSkip` lists FLOW 8 controls that didn't read back correctly
- [ ] `%APPDATA%\Music Hub\flow8-bluetooth.log`, if it exists
- [ ] Version from **Help → About**
- [ ] Optional: an Android **Bluetooth HCI snoop log** recorded while moving each kind of control in the FLOW app (unlocks more Bluetooth-only controls)
