# Security and privacy

## Reporting a vulnerability

Use **Security → Report a vulnerability** on the [repository security page](https://github.com/nevostruev/mac-connect/security) if available. If that option is missing, [open an issue](https://github.com/nevostruev/mac-connect/issues/new) asking for a private contact method. Keep the issue free of vulnerability details.

In the private report, include the Mac Connect version or commit, Windows and macOS versions, connection mode, impact and steps to reproduce with a test account. Remove passwords, keys, clipboard contents, private addresses and desktop images. Please avoid posting sensitive details in issues, pull requests or public logs.

## Before connecting

- **Verify the destination.** Bonjour advertisements and saved address matches cannot prove which device answered. Check the destination before using saved credentials, especially after a network change.
- **Keep sharing ports off the public internet.** Use a trusted network. Standard uses ARD type 30 authentication and leaves subsequent screen and input traffic unencrypted. Use a verified SSH tunnel for sensitive Standard sessions.
- **High Performance** uses Apple RFB 3.889 with RSA1, encrypted control records and SRTP video. It requires TCP on the chosen port and UDP on that port and the next one. A TCP-only tunnel cannot carry this mode. The virtual display can blank the local screen and move windows.

## High Performance trust on first use

Before sending credentials, Mac Connect checks the SHA-256 fingerprint of the server’s RSA public key (DER SubjectPublicKeyInfo, displayed as unpadded Base64). The first connection has no trusted baseline. Verify the fingerprint independently before accepting. Trusting an impostor on first use would store the wrong key.

With **Remember password on this PC** checked, a successful HEVC connection stores the fingerprint in the existing Windows credential’s Comment field. Older accounts prompt once to add a fingerprint. The pin belongs to that saved account. Another account, address or newly discovered entry may require a separate confirmation. Without saving, first-use approval applies only to that connection.

A different key blocks the HEVC login before the password is sent, even if you typed a replacement password. There is no automatic retry in Standard. Investigate unexpected changes. Only after independently confirming a legitimate replacement should you forget the saved account and connect again. Standard does not check the HEVC fingerprint.

## What stays on Windows

| Data | Location and behavior |
|---|---|
| Remembered accounts | Windows Credential Manager holds connection details and passwords under `MacConnect/<GUID>`. Other processes running as your Windows user may be able to read these generic credentials. |
| Desktop previews | On disconnect or normal close, remembered sessions can leave a blurred 240 × 135 PNG in `%TEMP%\MacConnect`. These files are **unencrypted** and may reveal private content. You can delete them. A later session may recreate them. |
| Preferences | `HKEY_CURRENT_USER\Software\MacConnect` stores display scale, scroll speed, sharpness, clipboard preference, ARD warning preference and per-session window sizes. |

To remove a saved account, select it under **Saved** and click **Forget account**. This removes the credential and attempts to delete its preview. Check the temporary folder separately if removal matters. Window preferences are stored separately.

## Clipboard sharing

Shared Clipboard is off by default. Enabling it applies to **all High Performance connections** and persists across restarts. Newly copied plain text can travel in either direction while the viewer is in the background. Turn it off before copying passwords or other sensitive text. See the [user guide](docs/guide.md#shared-clipboard) for limits.
