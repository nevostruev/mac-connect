# Mac Connect

[![Windows build](https://github.com/nevostruev/mac-connect/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/nevostruev/mac-connect/actions/workflows/windows.yml)

Control your Mac from Windows using the Screen Sharing service built into macOS. Find nearby Macs, reconnect with a double-click, and resize the Mac desktop by dragging the edge of the viewer.

[![Windows x64 releases](docs/releases.svg)](https://github.com/nevostruev/mac-connect/releases)

[Build from source](CONTRIBUTING.md#build-on-windows) · [User guide](docs/guide.md) · [Security](SECURITY.md)

![Mac Connect showing three example Macs in Nearby and High Performance selected](docs/mac-connect.png)

## Get started

1. **On your Mac**, open **System Settings → General → Sharing**. Enable **Screen Sharing** and give your account access using the info button. If Remote Management is enabled, review [Apple’s setup instructions](https://support.apple.com/guide/mac-help/turn-screen-sharing-on-or-off-mh11848/mac) before switching services.
2. **On Windows x64**, install the [Windows Desktop Runtime for .NET 10](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). Run `MacConnect.exe` from a release or [build it yourself](CONTRIBUTING.md#build-on-windows) if no release is available.
3. Choose your Mac in **Nearby** or type its hostname or IP address. Verify the address before entering credentials. The default port is `5900`.
4. Enter your Mac account’s short username and password, then click **Connect**. To reconnect by double-clicking a card, select **Remember password on this PC** before connecting.

> [!IMPORTANT]
> Use a trusted network. On first use, verify the High Performance fingerprint before trusting the Mac. Saved accounts block changed keys. High Performance may blank the Mac display and rearrange its windows. Standard cannot verify the Mac and sends screen and input traffic unencrypted. [Review the security and privacy notes](SECURITY.md) before connecting.

## Which mode should I use?

**High Performance (HEVC)** is selected automatically when the NVIDIA CUDA and NVDEC driver libraries are present. If the GPU or Mac cannot start a session, select **Standard (ARD)** manually. Mac Connect never retries your credentials in another mode.

| | High Performance (HEVC) | Standard (ARD) |
|---|---|---|
| Windows graphics | NVIDIA GPU with 8-bit HEVC 4:4:4 decoding and Direct3D | No NVIDIA requirement |
| Mac | Compatible Apple silicon Mac with High Performance sharing | Mac with Screen Sharing and ARD authentication |
| Display | One virtual display follows the window, with 100–200% UI scale | Proportional scaling and Fit window to Mac |
| Clipboard | Optional two-way plain text | Unavailable |
| Default network ports | TCP 5900 and UDP 5900–5901 | TCP 5900 |
| Host verification | [Trust on first use](SECURITY.md#high-performance-trust-on-first-use). Confirm the Mac’s fingerprint on first connection. Saved accounts block key changes before sending your password. | No host verification |
| Video and input | Encrypted | Unencrypted |

HEVC support is experimental. The tested configuration pairs an RTX 5090 with an Apple silicon Mac mini running macOS 27.0.1. No CUDA Toolkit or separate codec pack is required. Audio is unsupported.

## Everyday controls

- **F11** toggles fullscreen. Move the pointer to the top edge to reveal the toolbar.
- **Left Ctrl** sends Command, **right Ctrl** sends Control, and **Alt** sends Option. The mapping assumes a US keyboard.
- **… → Display scale** changes the size of Mac text and controls in HEVC mode. **… → Scroll speed** adjusts the mouse wheel in either mode.
- **Ctrl+Shift+F12** shows session statistics.

See the [user guide](docs/guide.md) for saved accounts, clipboard behavior, troubleshooting and performance details.

## Project

[Contributing and tests](CONTRIBUTING.md) · [Report a security concern](SECURITY.md) · [MIT license](LICENSE)

Protocol references include the [iShareScreen Apple RFB notes](https://github.com/Chapoly1305/iShareScreen/blob/main/docs/apple_vnc_rfc.md), [RFC 7798](https://www.rfc-editor.org/rfc/rfc7798) and the [NVDEC programming guide](https://docs.nvidia.com/video-technologies/video-codec-sdk/13.0/nvdec-video-decoder-api-prog-guide/index.html).
