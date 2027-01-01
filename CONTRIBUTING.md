# Contributing to Mac Connect

For a bug report, include the app version, Windows and macOS versions, connection mode, and steps to reproduce. For video problems, add the GPU model, driver version, display scale and relevant numbers from **Ctrl+Shift+F12**. Use sample hostnames and remove personal details from screenshots. Follow [SECURITY.md](SECURITY.md) for vulnerabilities.

## Build on Windows

Use Windows x64 with Git, the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), Visual Studio or Build Tools with MSVC x64, and the Windows SDK. The native Direct3D presenter builds even if you only use Standard mode.

Clone with full history. The project calculates its version from the commit count, so a source ZIP or shallow checkout will fail.

```powershell
git clone https://github.com/nevostruev/mac-connect.git
Set-Location mac-connect
```

Use an x64 developer shell or Visual Studio 2022 Community at its default path. For other Visual Studio installations, run this in PowerShell before building to locate the C++ tools.

```powershell
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$env:GpuTools = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
```

From the repository root, build, run the test executable and publish.

```powershell
dotnet build -c Release
dotnet run --project tests -c Release
dotnet publish -c Release "-p:PathMap=$PWD=/_"
```

The output is `bin/Release/net10.0-windows/win-x64/publish/MacConnect.exe`. The native presenter is bundled in this file. The target PC needs the .NET 10 Desktop Runtime. The four-part version is `1.0.0.N`, where N is the result of `git rev-list --count HEAD`.

## Automated builds

[Windows build](https://github.com/nevostruev/mac-connect/actions/workflows/windows.yml) runs on branch pushes, pull requests and manual starts. It builds the app and native presenter, runs the default tests, and verifies the single-file release, commit-count version and embedded source paths. Download the Windows x64 artifact from a successful run within seven days. It contains `MacConnect.exe`, `LICENSE` and `SHA256SUMS`. Use a trusted main-branch build for local testing.

To check a local publish, run `./build/Verify-Publish.ps1` from the repository root in PowerShell 7.

### Publishing a release

Pushing a tag of the form `v1.0.0.N` publishes a GitHub Release after the checks pass. The tag must exactly match the version computed from that commit. Only tag a reviewed, synchronized commit intended for distribution.

```powershell
$tag = "v1.0.0.$(git rev-list --count HEAD)"
git tag $tag
git push origin "refs/tags/$tag"
```

The release job reuses the verified Windows artifact, checks its SHA-256 digest and attaches the unsigned EXE, checksum and license. Ordinary pushes and manual builds do not create releases.

## Tests

The default suite includes loopback protocol tests and hidden WPF window checks. It does not require a live Mac. Run optional checks only in an appropriate environment.

| Command | What it does |
|---|---|
| `dotnet run --project tests -c Release -- --bench` | Measures 100 synthetic raw 720p updates without WPF presentation |
| `dotnet run --project tests -c Release -- --discover` | Sends Bonjour discovery requests on your network |
| `dotnet run --project tests -c Release -- --vault` | Creates and removes two temporary Credential Manager accounts |
| [GPU checks](tests/Gpu/README.md) | Exercises the native presenter with synthetic frames on NVIDIA hardware |

## Pull requests

Keep changes focused. Describe the behavior before and after the change, list the checks you ran and flag any hardware or connection modes you could not test. Add a regression test for fixes when practical. Use fictional data in UI examples. Exclude binaries from local builds, credentials, captures and real desktop previews.
