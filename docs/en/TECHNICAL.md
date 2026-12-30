# How multiple mice control separate windows

Imagine two canvases side by side. A holds the left mouse button to draw while B scrolls on the other canvas. When A lets go, B should stay in place and keep scrolling the same control. For each event, SICK Pointer needs to answer three questions.

1. Which device or connection sent the input?
2. Which pointer owns it, and which control received that pointer’s last button press?
3. Does the target window still exist, and can you see the spot under the tip of the pointer?

## 1. Find the pointer for each device or connection

In **Devices**, [CaptureSurface](../../src/Desktop/CaptureSurface.cs) receives `WM_INPUT` in the foreground. [RawDevices](../../src/Input/RawDevices.cs) decodes the device handle, type, position, and button flags. Pairing stores the device type and a hash of the device path. When the workspace starts, the app looks up the device in the current list to get its handle for this session.

[Bindings](../../src/Input/Bindings.cs) puts each mouse and its optional keyboard in adjacent slots. [DeviceRouter](../../src/Input/DeviceRouter.cs) looks up the slot by device handle, checks the input type, and selects the corresponding pointer and keyboard state. If you remove C, D keeps its letter. An offline device or a duplicate assignment prevents the workspace from starting.

In **Extra mice**, the console creates one session per mouse. Keyboard control and the SDK share the same movement and click logic. Each mouse accepts only one control source at a time. Selecting a different mouse or switching away from the console ends keyboard control.

## 2. Track each drag separately

[PointerLane](../../src/Desktop/PointerLane.cs) stores the pointer’s position in the client area, held buttons, hover and drag targets, double-click history, and keyboard destination. [Session](../../src/Service/Session.cs) combines the target process ID and window handle into a named mutex so two mice cannot claim the same window.

| Event | Canvas A | Canvas B |
| --- | --- | --- |
| A presses the left button on the canvas. | Records the child control under the pointer. | Unchanged. |
| B scrolls down. | Keeps the left button held. | Sends the wheel event to the control under B. |
| A crosses another control in the same window. | Continues sending the drag to the original control. | Unchanged. |
| Another window covers A during the drag. | Cancels the drag to prevent the release from triggering a click. | The independent session keeps running. |

Physical devices share one foreground workspace. If a paired device disconnects, the workspace loses focus, or the display configuration changes, the entire workspace exits to restore normal input. Extra mice have separate sessions. Closing one target window stops only its assigned mouse.

## 3. Keep clicks accurate during fast motion

A high-polling-rate mouse can report many movements between frames. [MotionStream](../../src/Input/MotionStream.cs) tracks the last dispatch time and pending movement for each device.

- The first movement after an idle period goes through immediately. The app combines subsequent reports over roughly 2 ms, adding relative movements and keeping the most recent absolute coordinates.
- A timer sends the final pending movement even if the mouse stops and no further reports arrive.
- Before processing a button, wheel, or keyboard event, the app sends all pending movement. If the mouse moves right by 3 pixels, then 5 more, then presses a button, the press lands 8 pixels to the right of the starting point.

The 2 ms interval governs how the software combines reports. End-to-end latency also depends on the display refresh rate, Windows scheduling, and how quickly the receiving application handles messages.

## 4. Draw the cursor and deliver input to the right control

[WindowTarget](../../src/Desktop/WindowTarget.cs) records the window handle, process, thread, and window class name, then checks them again during use. If the target comes to the foreground or shares its UI thread with the foreground window, the pointer pauses so the user can interact directly.

Each mouse moves in the target’s client coordinates. [Win](../../src/Interop/Win.cs) translates the point into screen coordinates, checks the window stacking order for obstructions, and finds the child control at that point. Ordinary mouse messages use the receiving control’s client coordinates. Wheel messages use screen coordinates. A successful `PostMessage` call confirms that Windows queued the message. The receiving application can still ignore it.

[CursorSprite](../../src/Desktop/CursorSprite.cs) displays the pointer in a transparent, click-through layered window. [CursorPainter](../../src/Cursors/CursorPainter.cs) selects the image for the current DPI, cursor role, and animation frame. It aligns the cursor hotspot with the actual click location while leaving the Windows system cursor in place.

## 5. Control several pointers from a local program

[LocalPointer](../../src/Service/LocalPointer.cs) creates a randomly named Windows pipe for each extra mouse. Each pipe accepts a single connection from the same Windows account. The UI thread processes requests in order. A connection can operate only on the window selected in the console. The SDK has no commands to select windows, capture the screen, read keystrokes, or send text.

Disconnecting releases held buttons. After about 1.8 seconds of holding a button without a valid action, the server cancels the press and invalidates the client. Status queries alone do not extend that deadline. Stopping and restarting a mouse creates a new pipe name. If a click times out, check the target before trying again. Avoid automatic retries.

See the [Node.js SDK guide](SDK.md) for the protocol and a multi-window practice example.

## 6. Reproduce the tests

Run `.\scripts\Verify.ps1 -Motion -Sdk` from the project root. The tests create their own windows and generate synthetic input.

| Behavior | Tests |
| --- | --- |
| 48 device channels, button state, multi-monitor layouts, and concurrent pipes | [MultiPointerChecks](../../tests/MultiPointerChecks.cs) |
| Adding mice repeatedly, stopping one, and keeping other connections alive after closing a target | [MultiPanel](../../tests/MultiPanel.cs) |
| Canceling and reopening practice windows and drawing with three SDK clients in parallel | [MultiplePads](../../tests/MultiplePads.cs) |
| High-frequency motion, the final pending movement, and drag cancellation when another window covers the pointer | [Motion](../../tests/Motion.cs) and [RoutedMotion](../../tests/RoutedMotion.cs) |

To exercise the foreground input workspace, build both the smaller and portable versions, close any running SICK Pointer console, and save your other work. Run `.\scripts\Verify.ps1 -Interactive -Smoke -PortableSmoke` and leave the mouse and keyboard untouched until it finishes. These tests briefly take foreground control, check interactions across windows, and launch both release builds.

[Back to the project overview](README.md)
