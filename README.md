# Mac Connect

Windows desktop prototype for macOS Screen Sharing. The small build requires the .NET 10 Desktop Runtime. Build with the .NET 10 SDK using `dotnet publish -c Release`. Run the protocol, rendering and hidden WPF window tests with `dotnet run --project Tests`.

Enable Screen Sharing for your Mac account. Enter the Mac hostname, port (usually 5900), short username and password. Left Ctrl sends Command, right Ctrl sends Control and Alt sends Option. Keyboard mapping assumes a US layout.

Launching Mac Connect again brings the existing window forward in the same Windows user session. It restores a minimized window and leaves the current Mac connection running.

## Window size

Mac Connect remembers the normal window size when you disconnect or close the viewer, separately for each host, port, username and connection mode. Fullscreen and maximized windows keep their previous normal size. Reconnecting fits the window inside the current work area. Standard mode adjusts the height to match the remote aspect ratio. The login window keeps its own size.

## Resize feedback

In High Performance mode, a small badge at the top center of the desktop shows the requested Mac resolution while resizing. The desktop blurs while the Mac changes resolution and clears as soon as the new picture is displayed. When the picture updates, the badge shows the actual logical resolution chosen by macOS and fades away. It does not intercept clicks.

## Shared Clipboard

In High Performance (HEVC), click the clipboard button beside Fullscreen or choose **… → Shared Clipboard**. The button is highlighted when sharing is on. Both controls reflect the same setting, which is remembered across all Macs and app restarts. It defaults to off until you first enable it. While enabled, newly copied plain text is shared in both directions, even while the viewer is in the background. This includes sensitive text you copy. Connecting leaves both existing clipboards alone. Copy after connecting, then use left Ctrl+V to paste on the Mac.

The viewer sends Unicode text only. It accepts up to 4 MiB of unpacked pasteboard data and sends up to 65,482 compressed bytes per copy. Images, files and formatting are not synced. If a new Windows copy cannot be shared, left Ctrl+V shows a notice and skips the paste to avoid inserting stale Mac text. Standard (ARD) sessions are unchanged.

## Connection mode

**High Performance (HEVC)** is experimental. It is selected on launch when Windows has the NVIDIA CUDA and NVDEC driver DLLs. The GPU must support 8-bit HEVC 4:4:4 decoding. This was tested with an RTX 5090 and an Apple silicon Mac mini running macOS 27.0.1. No codec pack or CUDA Toolkit is required. Double-clicking a card uses the current selection.

High Performance automatically resizes one virtual Mac display to match the window. This can blank the Mac display and rearrange windows. Resize freely or use F11. After 250 ms at a new size, Mac Connect requests a matching desktop over the existing connection. **… → Display scale** replaces the Fit controls and remembers 100%, 125%, 150%, 175% or 200% in `HKEY_CURRENT_USER\Software\MacConnect\DisplayScale`. Higher percentages make the Mac UI larger. The viewer requests a Retina backing above 100% when it fits within 3840 × 2160, otherwise it scales a 1× image locally. Small windows scale down from at least 960 × 540 logical points. macOS can adjust the requested size.

In High Performance mode the viewer uses the cursor shapes sent by macOS, including resize arrows and text cursors. Windows moves the pointer locally. Shapes are cached for the current session and apply only over the remote desktop. A window edge shows a resize cursor only when the Mac sends one.

Use a trusted LAN. The client uses Apple RFB 3.889 with RSA1, encrypted control records and SRTP video. It does not authenticate the Mac's identity. It needs TCP on the chosen port and UDP on that port and the next one (normally 5900 and 5901) on both endpoints. The Mac display may blank. Audio is unsupported. TCP control messages and UDP video run on separate workers. The video worker assembles complete pictures and uses NVDEC to decode them.

### Video renderer

During a High Performance connection, choose **… → Video renderer**. Both options use NVDEC. **Standard (Bitmap)** is the default and converts colors on the CPU. **GPU Native (Experimental)** keeps the video on the NVIDIA GPU and uses Direct3D for color conversion and WPF presentation. You can switch while connected. The selection applies to the next frame and is remembered for future connections. Standard (ARD) always uses Bitmap.

If GPU presentation fails, Mac Connect shows a notice and uses Bitmap for the session. Hover over Video renderer for the failure detail. Choose Bitmap explicitly to stop retrying GPU Native on future connections. Press Ctrl+Shift+F12 to see which renderer is presenting frames. The GPU timing covers decoding, conversion and handoff to WPF. It excludes monitor scanout.

To include GPU Native when building from source, install Visual Studio 2022 Community with Desktop development with C++ and the Windows SDK, or run the publish command in an x64 Visual Studio developer shell. The project builds the native helper and bundles it inside the EXE. Without those build tools the .NET-only build still supports Bitmap. No additional build tools are needed on the viewing PC.

**Standard (ARD)** supports Macs without the video protocol, computers without compatible NVIDIA hardware and TCP-only connections. Switch manually if High Performance fails. Mac Connect never automatically retries credentials in another mode. ARD type 30 does not verify server identity or encrypt subsequent display and input data. Use a verified SSH tunnel for sensitive Standard sessions. Do not expose sharing ports to the internet. Passwords are saved only when requested.

Protocol references include the [iShareScreen Apple RFB notes](https://github.com/Chapoly1305/iShareScreen/blob/main/docs/apple_vnc_rfc.md), [RFC 7798](https://www.rfc-editor.org/rfc/rfc7798) and the [NVDEC programming guide](https://docs.nvidia.com/video-technologies/video-codec-sdk/13.0/nvdec-video-decoder-api-prog-guide/index.html).

## Display and diagnostics

During a session, use F11 for fullscreen and move the pointer to the top edge to reveal the controls. The keyboard menu lists shortcuts. In Standard (ARD) mode, the window fits the remote desktop at native pixel size when space permits. Larger screens scale down to fit the current monitor. Drag any edge or corner to scale proportionally. Click **Fit window to Mac** beside Fullscreen or choose **… → Fit window to Mac** to restore the best fit without changing the remote resolution. The toolbar button highlights and the menu item shows a checkmark while fitted. Toggle either control again to return to the prior window size, maximized view or fullscreen. Resizing manually clears the selection. Maximized and fullscreen windows preserve the entire desktop, with margins when aspect ratios differ. Use **… → Scroll speed** to choose 1×, 2×, 3×, 5×, 8×, 10×, 15×, 20× or 30×. The default is 3×. A checkmark indicates the active speed, which is saved as a DWORD at `HKEY_CURRENT_USER\Software\MacConnect\ScrollSpeed` and restored on launch. The viewer always uses high-quality scaling for the remote desktop. Sharpness is available only in Standard (ARD) mode. Use **… → Sharpness** to toggle GPU sharpening for enlarged desktops on supported hardware. It is enabled by default and remembers your choice across restarts. It leaves native-size and reduced views unchanged. The compiled shader is embedded in the executable. The source in `Assets/Sharpen.hlsl` includes the Windows SDK rebuild command. Manual Standard mode resolution requests require a server advertising a single screen through ExtendedDesktopSize. The server can decline a request.

Ctrl+Shift+F12 toggles performance statistics. The Keyboard and Display options menus both show a checkmark beside Performance while the overlay is visible. Updates/s counts completed server updates with pixel changes. FPS counts draws of completed updates. When several updates arrive between draws, the app displays the latest complete state. RTT is the TCP round trip when Windows reports it. Decode time excludes socket reads. Queue time measures the wait from the latest completed update to the start of a bitmap write. Draw time measures bitmap writes. Neither includes monitor presentation. In Standard mode the server chooses among CopyRect, ZRLE, Hextile and raw. The overlay shows the last rectangle encoding.

See the [GPU presentation experiment](Tests/Gpu/README.md) for optional Direct3D benchmarks and pixel checks.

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
