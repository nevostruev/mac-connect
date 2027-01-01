# Mac Connect workflow

Run the relevant tests and complete the privacy checks below before committing each feature, fix or documentation change. Push each reviewed commit to the matching branch on `origin`. Verify that the remote commit matches local `HEAD`. Report any failed test, push or verification step.

See [CONTRIBUTING.md](CONTRIBUTING.md) for the Windows build environment, C++ tool detection and optional tests. Run the default suite with `dotnet run --project tests -c Release`.

## Privacy checks before committing, pushing or sharing

Treat the repository and everything you publish as public, even while the repository is private.

- Use fictional accounts, hostnames and documentation addresses such as `192.0.2.1` in tests, examples and screenshots. Use relative paths or environment variables. Keep personal emails, local usernames, home directories, real device names, network addresses, serial numbers and host fingerprints out of published material.
- Never log, commit or upload passwords, tokens, private keys, credential exports, clipboard contents or real remote desktop data. Keep local diagnostics, packet captures, crash dumps and audit reports out of Git. Redact sensitive values before showing command output, errors or CI logs. Report the affected file and category without echoing the value.
- Generate screenshots with synthetic data. Inspect the entire image and its metadata before sharing. Check previews, title bars, notifications and backgrounds. Blurring a real desktop is insufficient.
- Use synthetic data and loopback tests by default. Obtain explicit permission before accessing a real Mac or using saved credentials for live testing. Keep that access within the approved scope.
- Check the effective author and committer with `git var GIT_AUTHOR_IDENT` and `git var GIT_COMMITTER_IDENT` locally. Use the account's verified GitHub noreply address and public display name. Check commit messages and trailers too. Never print private addresses into logs or change global Git settings.
- Stage only intended paths. Review `git diff --cached --stat` and `git diff --cached` locally, including new files. Inspect binary assets separately. Check all outgoing commits before pushing. Before making the repository public, scan all reachable history, including deleted files and commit metadata, with redacted output.
- If you find sensitive data, stop the affected commit, push or release. Remove it from pending changes and recheck. If already committed or shared, alert the maintainer privately, recommend revoking exposed secrets and obtain approval before rewriting history or force-pushing.

## Windows release builds

After committing and pushing, republish from the synchronized branch. Use a full Git checkout and the .NET 10 SDK. From the repository root in PowerShell, map local source paths to a neutral prefix so embedded debug symbols do not disclose the developer's profile directory.

```powershell
dotnet publish -c Release "-p:PathMap=$PWD=/_"
```

Inspect the final EXE's embedded portable PDB document names for local paths. Verify that source paths use the mapped prefix. If stale paths remain, perform a clean rebuild with the mapping and verify again before sharing. A plain-text scan of the EXE alone misses compressed symbols.

Keep the Windows x64 single-file settings (`PublishSingleFile=true`, `SelfContained=false`). Use the installed .NET 10 Desktop Runtime. Only create a self-contained build when explicitly requested.

The version is `1.0.0.N`. The project computes N with `git rev-list --count HEAD`, including the released commit. Never hardcode the count. Verify both the EXE file version and product version against the count.

Verify that the publish folder contains only `MacConnect.exe`. Launch or share the release build from `bin/Release/net10.0-windows/win-x64/publish/MacConnect.exe`.
