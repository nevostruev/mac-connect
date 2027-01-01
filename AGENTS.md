# Mac Connect workflow

After completing each feature or fix, run the relevant tests and commit the changes.

Always push every commit, including documentation and workflow changes, to the matching branch on `origin` (`https://github.com/nevostruev/mac-connect.git`). The user authorizes routine pushes of this project's committed changes to that repository without further confirmation. Verify that the remote branch matches local `HEAD`. If a test or push fails, report what remains unresolved.

## Windows release builds

Use four-part versions (`1.0.0.N`). The final component is the total number of commits reachable from the released GitHub commit, including that commit. Use a full Git checkout and let the project compute it with `git rev-list --count HEAD`. Never hardcode the count. After committing and pushing, republish from the synchronized branch and verify the EXE's file and product versions against the count.

From the repository root, use the .NET 10 SDK to run `dotnet publish -c Release`. Keep the project's Windows x64 single-file settings (`PublishSingleFile=true`, `SelfContained=false`). Use the installed .NET 10 Desktop Runtime. Skip self-contained builds unless the user explicitly requests one.

Verify that the publish folder contains only `MacConnect.exe`. Use `bin/Release/net10.0-windows/win-x64/publish/MacConnect.exe` when launching or sharing the release build.
