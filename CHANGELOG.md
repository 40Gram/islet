# Changelog

## 1.0.5
- Find your cursor: shake the mouse quickly left-right 8–10 times and the real cursor smoothly grows for about two seconds, then shrinks back. Circles, vertical or diagonal movement are ignored. Does not trigger in games; works over fullscreen video in browsers and players. Can be switched off in Settings.
- Fullscreen video (e.g. YouTube in Firefox): the island hides and appears only when you hover over it; clicks on the other monitor no longer wake it.

## 1.0.4
- Keyboards too: battery of wireless keyboards next to the mouse, gamepad and headphones (keyboard icon).
- Works with almost any model: besides Logitech, Sony, Xbox and MCHOSE, Islet now reads the standard HID “Battery Strength” field that many wireless keyboards, mice and their dongles report, and recognises Bluetooth keyboards, mice and gamepads by their Bluetooth device class, not only by name.

## 1.0.3
- Battery of your wireless mouse, gamepad and headphones in the middle of the Home header: Logitech (Lightspeed, Unifying, Bolt, Bluetooth), DualSense / DualShock 4, Xbox controllers, MCHOSE V9 / V9 PRO headsets (over the dongle and while charging by cable) and any Bluetooth device Windows knows the charge of.
- The same battery as small icons on the collapsed island (right side); both can be switched off in Settings → General.
- A lightning bolt while charging that appears and disappears within seconds; pop-up cards when you plug in to charge, when it reaches 100% and when the battery runs low.
- Unplugged devices vanish from the list in 1–3 seconds.
- Music card: a wide video thumbnail no longer squeezes the title to one letter, and the elapsed / remaining time no longer overlap.

## 1.0.2
- Smooth dragging between monitors: the panel follows the cursor across the screen border, and after you let go it glides fully onto the screen where most of it is. No more jumps.

## 1.0.1
- The panel collapses reliably again: a stuck mouse capture, overlapping dialogs or a dropped mouse hook could keep it open.
- Esc collapses the open panel at once; new setting “Collapse after, ms” (0 = instantly).
- The pin button is highlighted while pinned, so it is clear why the panel stays open.
- Drag the panel onto another monitor to move it there.
- Fixed: clicking outside the open panel now always collapses it right away (short touchpad taps were sometimes missed).
- Removed the bee profile, the bee character, the honey theme and the bee question. Old settings switch to Modern / Artist / Night automatically.

## 1.0.0 — first public release
- New name: Islet (formerly a private “Dynamic Island” build).
- One-file Islet.exe, no .NET install needed; desktop shortcut on first run.
- English interface (Settings → General → Language) next to Russian; reminders understand English (“call mom tomorrow at 9pm”).
- Clean defaults for new users: no personal programs, hotkeys or protocols, weather city is set by you.
- Version, “Check for updates”, “Report a bug” and “Support the author” in Settings → Help.
