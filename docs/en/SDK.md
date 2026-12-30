# Local multi-mouse API · v1

In **Extra mice**, choose a window running with standard user privileges and click **＋ Start mouse**. Select its row and click **Copy pipe name**. You can keep adding windows and connect or stop each mouse independently.

All connections stay on the local PC. The console assigns each mouse a target window. The client can send mouse actions only to that target. It cannot switch targets, capture the screen, read keystrokes, or send text. The SDK uses only built-in modules and requires Node.js 18 or later on Windows.

## Try it in a practice window

1. Leave **New practice window** selected, click **＋ Start mouse**, and copy the pipe name.
2. Keep the practice window visible with the console or another app in the foreground. Move the terminal clear of the canvas.
3. From the directory containing the `sdk` folder, run the following command. Replace the entire argument with the pipe name you copied.

```powershell
node .\sdk\practice.cjs SickPointer-replace-with-the-full-pipe-name
```

You can pass several pipe names separated by spaces. For each connection, the sample checks the server’s `practice` flag and only acts on practice windows created by the console. After a successful run, the counters in each window title should increase by one line, one click, and two wheel ticks.

## Use the SDK in your app

```js
const { Pointer } = require('./sdk/pointer.cjs');

async function draw(name) {
  const pointer = await Pointer.connect(name);
  try {
    const s = await pointer.status();
    if (!s.practice) throw new Error('This example requires a practice window');
    await pointer.move(Math.floor(s.width * .3), Math.floor(s.height * .4));
    await pointer.down();
    await pointer.moveBy(20, 10);
    await pointer.up();
  } finally {
    pointer.close();
  }
}
```

Each mouse accepts one client at a time. To operate several mice in parallel, create a separate `Pointer` instance for each. Within one instance, `await` each operation before sending the next. Keep the entire press, drag, and release sequence on the same connection.

The SDK times out each request after 2.5 seconds. If a request fails, stop the sequence and check what happened in the target window. Never retry a click automatically.

The SDK reads the saved console language once when the module loads. With **System** selected, it uses the Node.js locale and falls back to English. This affects messages only. The operation names and JSON fields are the same in every language.

## Protocol

The Windows named pipe has the form `\\.\pipe\SickPointer-<32 lowercase hexadecimal digits>`. Pass only the name starting with `SickPointer-` to `Pointer.connect`. Leave out the pipe path. Encode each JSON object as UTF-8 without a BOM and terminate it with LF. The server accepts up to 2,048 bytes per request, including the LF. The Node.js client limits outgoing requests to 1,024 bytes.

Connections are restricted to the current Windows user. Other programs running under the same account can also attempt to connect. Use the API in a trusted environment and keep it open only while needed.

| Request | Effect |
| --- | --- |
| `{"op":"status"}` | Returns the client area dimensions, pointer position, button mask, and practice flag. |
| `{"op":"move","x":120,"y":80}` | Moves to physical pixel coordinates in the client area. Rejects out-of-bounds points. |
| `{"op":"moveBy","dx":10,"dy":-3}` | Moves by a relative offset, stopping at the window edge. |
| `{"op":"down","button":"left"}` | Holds a button. Valid values are `left`, `right`, and `middle`. The default is `left`. |
| `{"op":"up","button":"left"}` | Releases the specified button. |
| `{"op":"click","button":"left"}` | Presses and releases once at the current position. |
| `{"op":"scroll","ticks":-1}` | Scrolls vertically by 1 to 10 ticks. Negative values scroll down and positive values scroll up. |
| `{"op":"release"}` | Cancels the current action and releases all buttons held by this connection. |

A successful response looks like this.

```json
{"ok":true,"v":1,"practice":true,"width":428,"height":496,"x":120,"y":80,"buttons":0,"error":""}
```

The origin `(0, 0)` is the top-left corner of the client area, excluding the window border and title bar. In `buttons`, the left button is bit value 1, the right is 2, and the middle is 16. For motion or clicks, `ok` confirms that Windows queued the message. The target application may still ignore it. On failure, read `error`. Other fields may be absent.

## Focus, timeouts, and disconnects

- When you bring the target window to the foreground, its extra mouse yields control. Clicks are blocked at covered points. If another window covers the pointer during a drag or the target changes shape, the drag is canceled and the session may stop.
- Disconnecting releases held buttons. An idle connection closes after 30 seconds.
- If a button stays down for about 1.8 seconds without a valid action, the server cancels the press and invalidates the client. Status requests alone do not extend this period. Close the old client and reconnect. Stopping the mouse in the console revokes its pipe name.
- A mouse can accept either keyboard control or an SDK client at any given time. **Stop** affects only the selected row. **Ctrl + Alt + F9** stops all mice started by the console. The console rejects attempts to assign a second mouse to an occupied window.
