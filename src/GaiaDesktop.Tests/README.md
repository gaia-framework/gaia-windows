# Test layout

Tests are grouped by feature: `Authentication`, `Assistants`, `Chat`,
`ConnectedDevices`, `Images`, `Infrastructure`, `Media`, `Runs` and `Settings`.
Voice tests are split into `Voice/Audio`, `Voice/Presentation`, `Voice/Recordings`,
`Voice/Session` and `Voice/Tasks`.

Keep the existing `GaiaDesktop.Tests` namespace and test names. The SDK project
includes the folders recursively; no explicit test-file registration is needed.
`Usings.cs` and `GlobalSuppressions.cs` remain at the project root.

Tests that inspect XAML locate it relative to their own source folder. Update
those paths when moving a test. This is separate from copied runtime fixtures,
which continue to resolve through `AppContext.BaseDirectory`.

Use one statement per line, one blank line between members, and blank lines
between setup, actions and assertions where they clarify the test's phases.
