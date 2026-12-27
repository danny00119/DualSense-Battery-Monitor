# DualSense Controller Info App

Unofficial battery monitor and tester for DualSense and DualSense Edge controllers on Windows. Works over Bluetooth and USB. Free, no ads, sends nothing over the internet.

![Main window](screenshots/1-battery.png)

## Download

Get `ControllerInfo.exe` from the [Releases](../../releases/latest) page and open it. There is nothing to install.

**Windows may show a "Windows protected your PC" warning.** The file is not digitally signed, because certificates cost money. Only continue (**More info > Run anyway**) if you downloaded it from this page. You can also compare the file's SHA256 with the one in the release notes, or build it yourself from the source.

Made for 64-bit Windows. Developed and tested on Windows 10.

## What it does

- Battery level in the window and next to the clock
- Estimated play time left, based on your own controller's drain rate
- Low battery alert at the level you choose, and again under 10%
- Battery health guide, with warnings for sudden drops, fast drain and charging problems
- Test window for buttons, sticks, triggers, touchpad, motion, vibration and lights
- Stick drift check
- Can start with Windows, stay in the system tray and add a desktop shortcut

![Test window](screenshots/3-test.png)

## Good to know

- The controller reports its charge in 10% steps, so the percentage and play time are estimates. Battery health is a guide, not an exact measurement.
- Close Steam and games before testing vibration and lights. They can control the controller at the same time.
- An older game may not recognise the controller over Bluetooth while monitoring is on. Turn monitoring off, then reconnect the controller.

## Privacy

The app has no internet features. The Ko-fi link only opens a page in your browser. Settings, the controller's hardware address and its battery history stay on your PC, in the registry under `HKEY_CURRENT_USER\Software\ControllerInfo`.

**To remove the app:** turn off "Start with Windows" and "Desktop shortcut", exit it from the tray icon, then delete the file and that registry key.

## Build it yourself

Double-click `build.bat`. It uses the C# compiler that comes with Windows, and puts `ControllerInfo.exe` in the `build` folder.

## Problems and ideas

Open an [issue](../../issues). Please say which controller and Windows version you have, and whether you use Bluetooth or USB.

## Support

If you like the app, you can [leave a tip on Ko-fi](https://ko-fi.com/danny001). Tips are voluntary and do not unlock anything.

## Licence and trademarks

[MIT](LICENSE). See also [third-party notices](THIRD-PARTY-NOTICES.md).

This is an independent, unofficial app. It is not affiliated with, endorsed by or sponsored by Sony Interactive Entertainment. DualSense and PlayStation are trademarks of Sony Interactive Entertainment Inc.
