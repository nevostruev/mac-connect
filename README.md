# Mac Connect

Windows desktop prototype for macOS Screen Sharing. The small build requires the .NET 10 Desktop Runtime. Build with the .NET 10 SDK using `dotnet publish -c Release`. Run the loopback protocol test with `dotnet run --project Tests`.

Enable Screen Sharing for your Mac account. Enter the Mac hostname, port (usually 5900), short username and password. Left Ctrl sends Command, right Ctrl sends Control and Alt sends Option. Keyboard mapping assumes a US layout.

Use a verified SSH tunnel for sensitive sessions. ARD type 30 does not verify server identity or encrypt subsequent display and input data. Do not expose port 5900 to the internet. Passwords are saved only when requested.

During a session, use F11 for fullscreen and move the pointer to the top edge to reveal the controls. The keyboard menu lists shortcuts. On connection the window fits the remote desktop at native pixel size when space permits. Larger screens scale down to fit the current monitor. Drag any edge or corner to scale proportionally. Choose **… → Fit window to Mac** to restore the best fit without changing the remote resolution. This also exits fullscreen or maximized mode. Maximized and fullscreen windows preserve the entire desktop, with margins when aspect ratios differ. The display menu controls local scaling quality. Remote resolution requests require a server advertising a single screen through ExtendedDesktopSize. The server can decline a request.

Ctrl+Shift+F12 toggles performance statistics. Updates/s counts completed server updates with pixel changes. FPS counts draws of completed updates. When several updates arrive between draws, the app displays the latest complete state. RTT is the TCP round trip when Windows reports it. Decode time excludes socket reads. Queue time measures the wait from the latest completed update to the start of a bitmap write. Draw time measures bitmap writes. Neither includes monitor presentation. The server chooses among CopyRect, ZRLE, Hextile and raw. The overlay shows the last rectangle encoding.

Run the optional 100-update raw 720p loopback benchmark with `dotnet run -c Release --project Tests -- --bench`. It excludes WPF rendering. The loopback test uses synthetic credentials and does not establish compatibility with a real Mac.

Click **Refresh** in Nearby to browse local IPv4 networks for Bonjour screen sharing advertisements for about three seconds. Other VNC devices can appear. Selecting a result fills the host and port and clears the password. Confirm the destination before connecting. The app follows the Windows light or dark app mode.

Run the optional live discovery check with `dotnet run --project Tests -- --discover`.

## Nearby and Saved

Nearby starts a local Bonjour search on launch. Refresh repeats it. Select a Mac and check **Remember password on this PC** to save the account after a successful login. Saved supports separate accounts on the same Mac. Double-click a Saved card to connect immediately. Nearby supports the same shortcut when exactly one saved account matches. A single click fills the form. Matching compares the network address, port and advertised hostname. An address change can require another login. Discovery cannot authenticate a device.

Windows Credential Manager holds the connection details and password under a random MacConnect/ GUID. Changing a saved password keeps the ID. Other processes running as your Windows user may be able to read generic credentials.

On disconnect or normal window close, remembered sessions cache a blurred 240 × 135 PNG in %TEMP%\MacConnect. These files are unencrypted and disposable. Forget account removes the credential and attempts to remove the preview. Missing previews are recreated after a later session.

Run the optional Credential Manager integration test with dotnet run --project Tests -- --vault. It creates two temporary accounts and removes them after the test.


## Windows x64 single-file builds

- `dotnet publish -c Release` produces `bin/Release/net10.0-windows/win-x64/publish/MacConnect.exe` for PCs with the .NET 10 Desktop Runtime.
- `dotnet publish -c Release --self-contained true -p:EnableCompressionInSingleFile=true -o bin/standalone` produces `bin/standalone/MacConnect.exe` with the runtime included.

Copy just the EXE. Saved credentials and temporary previews stay on the original PC.
