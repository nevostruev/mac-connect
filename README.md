# Mac Connect

Windows desktop prototype for macOS Screen Sharing. Requires the .NET 10 Desktop Runtime. Build with the .NET 10 SDK using `dotnet publish -c Release`. Run the loopback protocol test with `dotnet run --project Tests`.

Enable Screen Sharing for your Mac account. Enter the Mac hostname, port (usually 5900), short username and password. Left Ctrl sends Command, right Ctrl sends Control and Alt sends Option. Keyboard mapping assumes a US layout.

Use a verified SSH tunnel for sensitive sessions. ARD type 30 does not verify server identity or encrypt subsequent display and input data. Do not expose port 5900 to the internet. The app does not save passwords.

Only raw framebuffer updates are supported. Reconnect after resolution changes. The loopback test uses synthetic credentials and does not establish compatibility with a real Mac.

Click **Find** to browse local IPv4 networks for Bonjour screen sharing advertisements for about three seconds. Other VNC devices can appear. Selecting a result fills the host and port and clears the password. Confirm the destination before connecting. The app follows the Windows light or dark app mode.

Run the optional live discovery check with `dotnet run --project Tests -- --discover`.
