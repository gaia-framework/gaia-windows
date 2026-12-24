# Windows host boundary experiment

This console harness has no dependency on GAIA Desktop or an installed helper. Use a fresh build folder and a disposable, empty Git repository.

```powershell
dotnet build tools/CodeHostProbe
$bin = 'tools/CodeHostProbe/bin/Debug/net10.0-windows'
git init -b develop "$bin/calendar"
& "$bin/CodeHostProbe.exe"
```

The probe accepts no client paths. Before clients attach, it reads the fixture's Git HEAD under its build folder. The three command bytes are version, method and grant. Two short-lived, launched processes can request status. Only the Code child can discover the fixed Calendar fixture. An unrelated process running the same executable gets no access. The helper checks the operating system's peer process ID against its live child handles on every call. Clients verify the parent process ID. Pipes use same-user access and a random per-test address. The last status check occurs after the Assistant child exits.

This is a trusted launch experiment. It does not verify independent app installation signatures or protect against tampering by software within a user's account. No approved-folder UI, shell, user repository scan, enrollment, migration, installer, updater or persistent IPC listener is enabled.
