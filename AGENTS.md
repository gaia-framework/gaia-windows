# Release guidance

For SDK, Windows packaging, or release workflow changes, follow [Desktop releases](docs/versioning.md).

- Describe the effect of SDK changes on existing callers in the PR. Compare the whole pending batch with the last stable SDK tag before choosing the SemVer bump.
- Keep one plain `VersionPrefix` for that batch in [Gaia.Sdk.csproj](src/Gaia.Sdk/Gaia.Sdk.csproj). Reuse a pending target that already covers the change. The release workflow assigns RC suffixes.
- Version the Windows package and the overall Desktop release independently. For release automation changes, run the [local rehearsal](docs/versioning.md#local-rehearsal).


## C# and WinUI

Use the C# version selected by the project's .NET 10 target (C# 14). Preserve nullable annotations and warnings-as-errors. Follow the existing feature and project boundaries. Keep SDK transport and contracts independent of WinUI. Put observable state and commands in shared view models using CommunityToolkit.Mvvm. Use XAML and code-behind for native layout, input, focus and view lifecycle. Resolve services through the existing composition root.

Use one statement per line. Separate members and distinct stages of a method with blank lines. Keep related operations together and reuse existing services and controls.

## Changes and validation

For a change affecting Windows users or SDK consumers, add a short entry under `Unreleased` in `CHANGELOG.md`. At release, name that section for the Desktop version and date. Record verification results in the pull request. Run the relevant desktop or SDK tests and rebuild affected WinUI projects.
