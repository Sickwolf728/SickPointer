# SICK Pointer

[简体中文](../../README.md) · English · [日本語](../ja/README.md) · [한국어](../ko/README.md) · [Español](../es/README.md)

**Use multiple mice in separate windows on one Windows PC.** Keep drawing on the left while another pointer clicks or scrolls on the right. Each pointer has its own position, button state, and appearance.

[Download the portable app for Windows x64](https://github.com/Sickwolf728/SickPointer/releases/download/v0.6.0/SickPointer-win-x64-portable.zip) · [All releases and checksums](https://github.com/Sickwolf728/SickPointer/releases) · [Quick start](QUICKSTART.txt) · [How it works](TECHNICAL.md) · [Node.js SDK](SDK.md)

![The console's practice animation shows a green pointer A and an orange pointer B moving apart](SickPointer.gif)

## Choose a setup

| What you have | Where to start | What you can do |
| --- | --- | --- |
| One mouse | **Two pointers** | Draw on the left while an automated pointer draws, clicks, and scrolls on the right. |
| A mouse and a keyboard | **Extra mice** | Use your mouse as usual and steer another pointer in a separate window with the keyboard. |
| Several mice and keyboards | **Devices** | Assign each mouse a different window and an optional keyboard. Several people can drag objects or type at once. |
| A local script | **Extra mice → Copy pipe name** | Connect one client per window and run several clients in parallel. |

There’s no preset limit on the number of mice. Each mouse needs a window of its own. The practical limit depends on how many devices Windows can distinguish, how many windows you can keep visible, and the resources available on your PC.

In **Cursor library**, choose an image, size, and ID badge for each pointer. You can also build custom cursor sets from CUR and ANI files, folders, or ZIP archives.

## Try two extra mice

1. Extract the [portable build](https://github.com/Sickwolf728/SickPointer/releases/download/v0.6.0/SickPointer-win-x64-portable.zip) and run `SickPointer.exe`. If you already have the .NET 8 Desktop Runtime, you can use the [smaller build](https://github.com/Sickwolf728/SickPointer/releases/download/v0.6.0/SickPointer-win-x64-release.zip).
2. The console follows your Windows display language and falls back to English. Open the **globe menu** at the top to choose **English** or return to **System**. The console saves your choice locally and switches immediately when idle. If a mouse is active or a pairing or scan is in progress, the change takes effect the next time you open the app.
3. In **Extra mice**, leave **New practice window** selected and click **＋ Start mouse** twice. Arrange the two canvases side by side and bring the console back to the foreground.
4. Select the first mouse and click **Keyboard control**. Move with the arrow keys and hold Space as you move to draw. Press Esc, then try the second mouse.
5. Click **Stop** in the first row. The second mouse keeps its number, position, and pipe name.

![Five extra mice assigned to separate test windows. Mouse 3 is selected and the sample pipe name is hidden](Independent.png)

**Press Ctrl + Alt + F9 to stop all mice started by the console and restore normal input.** The **Devices** workspace temporarily captures foreground input. You can also leave it with Esc or F12. In keyboard control, Space acts as the left button, X as the right button, and PgUp and PgDn as the scroll wheel.

## How it works

The Windows desktop has one system cursor. SICK Pointer tracks each window’s pointer independently. It decides where to draw the pointer separately from which control receives the input. When A lets go of the left button, B can keep dragging.

```mermaid
flowchart TD
    A["Physical mice and keyboards · Raw Input"] --> B["Identify the device and route its input"]
    C["Keyboard control or local SDK"] --> D["Find the pointer for this connection"]
    B --> E["One PointerLane per mouse"]
    D --> E
    E --> F["Check window identity, focus, and visibility"]
    F --> G["Find the child control and post Win32 messages"]
    F --> H["Draw a transparent overlay using DPI and the cursor hotspot"]
```

- **Input routing.** SICK Pointer combines rapid movement reports from each device. It sends pending motion before a button or wheel event so a click lands at the latest position.
- **Independent drags.** Each mouse tracks its own buttons, drag target, double-click history, and keyboard destination. When a window closes, the pointer gets covered, or a connection drops, the app checks which operations to cancel.
- **Local control.** Each extra mouse gets a Windows named pipe with a random name. You choose the window in the console. The client can control only the pointer assigned to that connection. No network service is required.

[Explore the design and source code](TECHNICAL.md) · [Draw in several practice windows with one command](SDK.md)

## Compatibility and privacy

- Tested on Windows 11 x64. The app runs with standard user privileges and requires no additional input drivers.
- Targets need to accept standard Win32 window messages. Games that take exclusive control of input, elevated applications, and controls that read the system cursor position directly may ignore those messages. Try the practice windows first.
- Physical keyboards support English letters, digits, punctuation, and basic editing keys. Chinese input methods and system shortcuts are currently unsupported.
- Pairings, cursor sets, the local file index, and your language preference stay in `%LOCALAPPDATA%\SickPointer`. Only processes running under the same Windows account can connect to the pipes. Keep active pipe names private. Hide both pipe names and window titles before sharing screenshots.

## Build from source

Install the .NET 8 SDK and PowerShell 7 on Windows x64. The JavaScript example and SDK tests also need Node.js 18 or later. Run these commands from the project root.

```powershell
.\scripts\Build.ps1                 # Smaller build, requires the .NET Desktop Runtime
.\scripts\Build.ps1 -SelfContained  # Portable build with the runtime included
.\scripts\Verify.ps1 -Motion -Sdk   # Routing, UI, named pipe, motion, and SDK tests
```

The builds go into `release` and `portable`. The ZIP archives appear in the project root. The multi-mouse tests drive 48 real Windows test windows with simulated input and check that 48 local pipes operate independently. Test your own hardware to determine how many physical devices it can handle at the performance you need.
