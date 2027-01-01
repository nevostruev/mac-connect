# Mac Connect workflow

Run the relevant tests and commit each completed feature, fix or documentation change. Push each commit to the matching branch on `origin`. Verify that the remote commit matches local `HEAD`. Report any failed test, push or verification step.

See [CONTRIBUTING.md](CONTRIBUTING.md) for the Windows build environment, C++ tool detection and optional tests. Run the default suite with `dotnet run --project Tests -c Release`.

## Windows release builds

After committing and pushing, republish from the synchronized branch. Use a full Git checkout and the .NET 10 SDK. Run `dotnet publish -c Release` from the repository root.

Keep the Windows x64 single-file settings (`PublishSingleFile=true`, `SelfContained=false`). Use the installed .NET 10 Desktop Runtime. Only create a self-contained build when explicitly requested.

The version is `1.0.0.N`. The project computes N with `git rev-list --count HEAD`, including the released commit. Never hardcode the count. Verify both the EXE file version and product version against the count.

Verify that the publish folder contains only `MacConnect.exe`. Launch or share the release build from `bin/Release/net10.0-windows/win-x64/publish/MacConnect.exe`.
