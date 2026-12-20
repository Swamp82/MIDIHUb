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

## What to send back

- [ ] Screenshots of anything wrong
- [ ] `%APPDATA%\Music Hub\config.json`: the line `flow8SyncSkip` lists FLOW 8 controls that didn't read back correctly
- [ ] `%APPDATA%\Music Hub\flow8-bluetooth.log`, if it exists
- [ ] Version from **Help → About**
- [ ] Optional: an Android **Bluetooth HCI snoop log** recorded while moving each kind of control in the FLOW app (unlocks more Bluetooth-only controls)
