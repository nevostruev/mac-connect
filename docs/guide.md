# Mac Connect user guide

[Setup and compatibility](../README.md) · [Security and privacy](../SECURITY.md)

## Nearby and Saved

**Nearby** searches the local IPv4 network for Bonjour screen sharing advertisements at startup. Click **Refresh** to search again. A scan takes about three seconds. Other VNC devices can appear, so check the address before connecting. If the Mac is missing, enter its hostname or IP address manually.

**Saved** lists accounts remembered after a successful connection. A single click fills the form. Double-click a saved account to connect in the currently selected mode. Nearby supports the same shortcut when exactly one saved account matches the address, port and advertised hostname. If several accounts match, choose one in Saved. An address change may require another login.

Type a new password to replace a remembered password after a successful connection. To remove one, select it in Saved and click **Forget account**. See [local storage](../SECURITY.md#what-stays-on-windows) for credentials, previews and preferences.

Launching Mac Connect again brings the existing window forward without ending the active session. The interface follows the Windows light or dark theme.

## Connection warnings

**High Performance** asks you to confirm the Mac’s fingerprint before your first login. Check it against a trusted record. Saving the password also saves the fingerprint after a successful connection. A changed fingerprint blocks login. See [trust on first use](../SECURITY.md#high-performance-trust-on-first-use).

**Standard (ARD)** warns before connecting, including from a saved card or when the NVIDIA libraries are missing. Choose **Cancel** to stop. To skip this prompt for all Standard connections on this Windows account, check **Don’t show this warning again** and click **Connect**. To restore it, remove the `SkipArdWarning` value under `HKEY_CURRENT_USER\Software\MacConnect`. This preference never suppresses HEVC trust checks.

## Display and input

Press **F11** for fullscreen. Move the pointer to the top edge to reveal the toolbar. The Keyboard menu shows mappings. In High Performance mode Windows moves the pointer locally and the Mac supplies cursor shapes, including text and resize cursors.

Mac Connect remembers the last normal window size separately for each host, port, username and mode. Maximizing or entering fullscreen preserves that size. Reconnecting fits the window inside the current work area. The login window keeps its own size.

Use **… → Sharpen** to choose **Off**, **Normal** (default) or **Strong**. Strong adds more contrast to soft edges. The GPU filter works at any scale on supported hardware. Both connection modes share the setting.

### High Performance

Drag any edge of the window. After 250 ms at the new size, Mac Connect requests a matching virtual Mac display. A badge shows the request and then the logical size confirmed by macOS. The picture briefly blurs during the change.

Choose **… → Display scale** to make text and controls larger. The app remembers 100%, 125%, 150%, 175% or 200%. Above 100%, the viewer requests a 2× Retina image when it fits within 3840 × 2160 pixels. Otherwise it scales a 1× image locally. Very small windows scale down from at least 960 × 540 logical points. macOS can adjust the requested dimensions.

### Standard

The window opens at native pixel size when space permits. Larger desktops scale down. Drag an edge or corner to resize proportionally. Maximized and fullscreen views can show margins.

Toggle **Fit window to Mac** in the toolbar or the **…** menu to fit the remote desktop. Toggle again to restore the previous size, maximized view or fullscreen. Resizing manually clears the checkmark.

Manual remote resolution changes require a server advertising one screen through ExtendedDesktopSize. The server may decline a request.

### Mouse buttons and scrolling

With the pointer over the remote desktop, the Back and Forward side buttons send Command + [ and Command + ] to the active Mac app. Both connection modes support apps that use these shortcuts.

Under **… → Scroll speed**, choose Slow (5×), Normal (15×), Medium (30×), Fast (50×) or Turbo (100×). Both connection modes remember the same selection. Medium is the default and replaces any saved speed that is no longer available.

## Shared Clipboard

In High Performance, click the clipboard button beside Fullscreen or select **… → Shared Clipboard**. The button highlights when sharing is active. This setting starts off and persists across Macs and app restarts.

Connecting leaves both existing clipboards alone. Copy plain text after connecting and press **left Ctrl+V** to paste on the Mac. Sharing works in both directions, even when the viewer is in the background. Turn it off before copying sensitive text.

Images, files and formatting are unsupported. The viewer accepts up to 4 MiB of unpacked pasteboard data and sends up to 65,482 compressed bytes per copy. If a new Windows copy cannot be shared, left Ctrl+V shows a notice and skips the paste to avoid inserting stale Mac text.

## Troubleshooting

| Symptom | What to check |
|---|---|
| High Performance is disabled | Check the NVIDIA driver. The app looks for CUDA and NVDEC driver libraries at startup. |
| HEVC is selectable but fails | Verify that the GPU can decode 8-bit HEVC 4:4:4 and present through Direct3D. Try Standard manually. |
| No video or a busy UDP port | High Performance requires TCP on the chosen port and UDP on that port and the next one. Check for another process using either local UDP port. |
| A saved Mac asks for a password | Verify its address and select the correct account under Saved. |

Toggle **Performance** with **Ctrl+Shift+F12** or either toolbar menu. FPS counts pictures presented by the app, not monitor refreshes. In High Performance, NVDEC decodes the stream and Direct3D converts colors and presents through WPF. The combined timing excludes monitor scanout.

In Standard, the server selects ZRLE, Hextile, CopyRect or raw encoding. The overlay shows the last rectangle encoding. Updates/s counts server updates with pixel changes. Multiple updates can become one draw. Decode time excludes socket reads. Queue time measures the wait from a completed update until bitmap writing begins. RTT is shown when Windows reports it.
