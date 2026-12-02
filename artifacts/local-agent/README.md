# Optional Windows Local Agent

WinUI looks here for `gaia-local-agent.exe` when building a package with the Connected Devices helper. The executable is built in GAIA Framework. A fresh Windows checkout builds the app and SDK without it.

From the Windows repository root, copy a compatible Windows helper into this directory and rebuild the app:

```powershell
./scripts/sync-local-agent.ps1 -Source 'C:\path\to\gaia-local-agent.exe'
dotnet build src/GaiaDesktop.WinUI/GaiaDesktop.WinUI.csproj -c Release -p:Platform=x64
```

The build packages the helper as `Agents/gaia-local-agent.exe`. To use a different staging location, set the MSBuild property `LocalAgentExePath` to the full executable path. Keep generated binaries out of Git. For the optional CI pin, see [Connected Devices and Local Agent](../../README.md#connected-devices-and-local-agent).
