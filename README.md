# SofaPad

Control your Windows PC from the couch with a DualSense controller. SofaPad turns it into a mouse, a keyboard and a media remote. It also shows the battery, warns you when it runs low, and tests every button. Free, no ads, and it sends nothing over the internet.

*SofaPad was called "DualSense Controller Info App" before version 5.7.*

![Main window](screenshots/1-main.png)

## Download

Get `SofaPad.exe` from the [Releases](../../releases/latest) page and open it. There is nothing to install.

**Windows may show a "Windows protected your PC" warning.** The file is not digitally signed, because certificates cost money. Only continue (**More info > Run anyway**) if you downloaded it from this page. You can also compare the file's SHA256 with the one in the release notes, or build it yourself from the source.

Made for 64-bit Windows. Developed and tested on Windows 10 with a DualSense over Bluetooth.

## What it does

**Couch remote**
- Move the pointer, click and scroll with the sticks, the triggers and the touchpad
- A keyboard on the screen that is made for a controller, with soft sounds
- Play, pause, skip, volume and full screen for films and music, without clicking the player first
- Go through your open apps, and make the whole screen bigger when you sit far away
- Profiles that decide what every button does. Change them, make your own, and share them as files

**Battery**
- Battery level in the window and next to the clock
- Estimated play time left, based on your own controller's drain rate
- Low battery alert at the level you choose, and again under 10%
- Battery health guide, with warnings for sudden drops, fast drain and charging problems

**Controller test**
- Buttons, sticks, triggers, touchpad, motion, vibration and lights
- Stick drift check

**Looks**
- Six built-in themes. Copy one or start from scratch, and choose your own colours, fades and outlines
- Compact mode, different sizes, and a colourblind mode

![Six themes](screenshots/6-themes.png)

![Controller test](screenshots/2-test.png)

## Use it from the couch

Turn on "Use controller as mouse" in the window or in the tray menu. It is off each time the app starts. Press both sticks in together (**L3 + R3**) to see all the controls on the screen.

![All controls](screenshots/3-controls.png)

There are two profiles to start with. Hold **Create** for half a second to change between them.

| Button | Default | Multimedia |
|---|---|---|
| Left stick, touchpad | Move the pointer | Move the pointer |
| Right stick | Scroll | Scroll |
| R2 / L2 | Scroll up / down | Scroll up / down |
| Cross | Left click | Play or pause |
| Circle | Right click | Mute the sound |
| Square | Backspace | Full screen |
| Triangle | Open the keyboard | Open the keyboard |
| L1 / R1 | Left / right click | Previous / next |
| D-pad | Arrow keys, and back and forward in a browser | Volume, and 10 seconds back or forward |
| L3 | - | Show or hide the media bar |
| R3 | Middle click | Left click |
| Touchpad press | Middle click | Left click |
| Options | Enter | Go through the open apps |
| Create | Make everything bigger | Make everything bigger |
| Mute | Pointer size | Pointer size |
| PS | Open the settings | Open the settings |

In the Multimedia profile, a small bar with the main buttons appears at the top for a few seconds:

![Media bar](screenshots/4-media-bar.png)

The keyboard opens with Triangle. Move with the D-pad or the left stick, and press Cross to type:

![Keyboard](screenshots/5-keyboard.png)

## Good to know

- It cannot click in programs that run as administrator. Windows blocks that.
- If Steam also reacts to the PS button, turn off "Guide button focuses Steam" in Steam's controller settings. If Steam also moves the pointer, turn off its desktop layout.
- Full screen in the Spotify app only works while Spotify is in English.
- The controller reports its charge in 10% steps, so the percentage and play time are estimates. Battery health is a guide, not an exact measurement.
- Close Steam and games before testing vibration and lights. They can control the controller at the same time.
- An older game may not recognise the controller over Bluetooth while monitoring is on. Turn monitoring off, then reconnect the controller.
- USB, the DualSense Edge and Windows 11 should work, but have been tested less. Please report what you find.

## Privacy

The app has no internet features. Its links only open a page in your browser. Settings, the controller's hardware address and its battery history stay on your PC, in the registry under `HKEY_CURRENT_USER\Software\SofaPad`. See the [privacy policy](PRIVACY.md).

**To remove the app:** turn off "Start with Windows", click "Desktop icon" and "Start Menu" if they have a tick, exit it from the tray icon, then delete the file and that registry key.

**Coming from the DualSense Controller Info App?** In the old app, turn off "Start with Windows" and the desktop shortcut, exit it and delete its file. SofaPad starts with its own fresh settings. The old ones are under `HKEY_CURRENT_USER\Software\ControllerInfo` and can be deleted.

## Build it yourself

Double-click `build.bat`. It uses the C# compiler that comes with Windows, and puts `SofaPad.exe` in the `build` folder.

## Problems and ideas

Open an [issue](../../issues). Please say which controller and Windows version you have, and whether you use Bluetooth or USB. "Report a bug" in the app's Help opens the same page.

## Support

If you like the app, you can [leave a tip on Ko-fi](https://ko-fi.com/danny001). Tips are voluntary and do not unlock anything.

## Licence and trademarks

[MIT](LICENSE). See also [third-party notices](THIRD-PARTY-NOTICES.md). The app was made with help from AI.

This is an independent, unofficial app. It is not affiliated with, endorsed by or sponsored by Sony Interactive Entertainment. DualSense and PlayStation are trademarks of Sony Interactive Entertainment Inc. Other names belong to their owners.
