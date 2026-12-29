# Desktop releases

A GitHub Release identifies a reviewed snapshot of the desktop repository. The release notes show the Windows and SDK versions in that snapshot alongside GitHub's generated change list. The three numbers can advance independently.

Both components appear in every release table. **Change since previous Desktop release** compares each version with the closest earlier stable `vX.Y.Z` tag on the stable branch's first-parent history. A row says **Updated from** the previous version or **Unchanged**. The first Desktop release is labeled explicitly. A component whose previous manifest or version was absent shows **No previous version recorded**.

| Deliverable | Source of its version | Example |
| --- | --- | --- |
| Overall GAIA Desktop release | GitVersion, release branch and stable Git tag | `release/1.0.0` → `v1.0.0` |
| Windows app | `Identity Version` in [Package.appxmanifest](../src/GaiaDesktop.WinUI/Package.appxmanifest) | `3.1.0.0` |
| Gaia.Sdk for .NET | `VersionPrefix` in [Gaia.Sdk.csproj](../src/Gaia.Sdk/Gaia.Sdk.csproj) | `2.1.0` → `sdk-v2.1.0` |

Changing the overall version does not change either component. Increase the manifest version when distributing a new Windows build so it can upgrade the installed package. The GitHub Release records the manifest value. Store submission, signing and MSIX distribution use their own process.

## From development to release

The default branch is the stable release line. The release workflows support both `main` and `master`. Keep `develop` up to date with the default branch, including after hotfixes.

| Event | Overall Desktop | SDK |
| --- | --- | --- |
| Push to `feature/**` or open a pull request | Test the branch head on push and the proposed merge on a pull request. Both builds skip the optional Local Agent download. | No release or registry publication. |
| Push to `develop` | Branch CI and GitVersion alpha calculation. | No release or registry publication. |
| Push to `release/X.Y.Z` or `hotfix/X.Y.Z` | Verify GitVersion's beta against the branch number. | If a new SDK version is pending, tag and test an RC. Additional package changes produce another RC. |
| Merge that branch by PR into the stable branch | Claim `vX.Y.Z` on the exact merge and create one GitHub Release with both component versions. | Claim and test `sdk-v<VERSION>` if a stable package is due. |
| Ordinary push or unrelated PR merge into the stable branch | No overall release. | No automatic SDK release. |

1. On `develop`, review changes and their consumer impact. Choose the overall release number for the public-facing changes. Update the Windows manifest for a new installable build. For SDK changes, choose the highest necessary SemVer bump since the last stable package and edit `VersionPrefix` once before cutting the branch. Keep a plain three-part version in the project even while testing RCs.
2. Branch `release/X.Y.Z` from the tested `develop` commit. For an urgent fix, branch `hotfix/X.Y.Z` from the current stable commit. Push the branch. Protect these branches, the stable branch and both release tag patterns so release automation runs only on reviewed code. The release workflows belong on the default branch before the first SDK dispatch.
3. Check the **Desktop versions and release** plan and the **Release Gaia.Sdk** run. The RC number is the Desktop workflow's run number, so gaps are normal and a retry retains its number. An app-only commit after an RC reuses the last SDK candidate if the packaged inputs are unchanged. Put new SDK fixes on the candidate branch and wait for the new RC to pass. Sequence branches that target the same SDK version.
4. Test the RC as an external consumer. With NuGet publishing enabled, for example, run `dotnet add package Gaia.Sdk --version 2.1.0-rc.42`. Before launch, download the tested `.nupkg` from the run and use it as a local feed. Normal NuGet stable upgrades don't select prerelease packages.
5. Merge the release PR with **Create a merge commit**, preserving GitHub's release/hotfix branch name in the merge message. The workflow checks the reviewed head is the second parent and that GitVersion agrees with the planned stable version. The SDK suffix comes from the workflow, so no RC-to-stable source edit is needed. Check the SDK job independently for the NuGet result. After publication, the workflow opens a sync PR into `develop`. Approve its checks if prompted and use a merge commit to preserve the release tag in history.

Alpha and beta are build labels. Only stable overall versions get GitHub Releases. RCs get independent SDK tags. The workflows use the repository token to claim tags without moving existing tags. They explicitly dispatch the SDK workflow on the tag because a tag push performed by the GitHub Actions token does not trigger a second push workflow.

## Choosing the SDK bump

From SDK `2.0.0`, fix a parsing bug in `2.0.1`, add a compatible typed client method in `2.1.0`, or remove a public method in `3.0.0`. Any number of contributing PRs can share one target. No Changesets or Yarn step is required. Changes to the packaged SDK, its README, the shared build properties or its license are checked against its stable tag. If the package changed while its released version stayed the same, release planning fails and tells you to bump it.

The planner reads `VersionPrefix` from the exact release or hotfix commit. If several edits on `develop` took it from `2.1.0` to `2.1.6` before the branch was cut, the first candidate targets `2.1.6-rc.<run number>`. Intermediate values do not get backfilled. Later changes on `develop` reach an existing release branch only when incorporated into that branch. Ordinarily, six fixes batched against stable `2.1.0` need a single patch target, `2.1.1`.

For example, overall release `v1.0.0` might contain Windows `3.1.0.0` and SDK `2.1.0`. A Windows-only hotfix can then release `v1.0.1` with Windows `3.1.1.0` and SDK `2.1.0`. For a standalone SDK release, a maintainer can also push a matching stable `sdk-vX.Y.Z` tag on the stable branch's first-parent history without creating an overall release.

## Publication and retries

The [SDK release instructions](../src/Gaia.Sdk/README.md#enable-nuget-publishing-at-launch) describe the GitHub environment and NuGet trusted publishing setup. RCs and stable packages both require `NUGET_PUBLISH_ENABLED=true`. The official gaia-framework/gaia-windows repository can publish public NuGet packages while its source is private. Keep it disabled during private rehearsals. Forks skip the release jobs. Enabling the variable does not replay earlier tags.

If a release run stops after claiming its tags, rerun the failed job on the same commit. If the SDK run already exists, inspect and rerun its failed jobs. To pack or publish an existing, reviewed SDK tag explicitly, run `gh workflow run sdk-release.yml --ref sdk-v2.1.0` with that tag's actual version. A retry validates the tag and its branch history. Keep a candidate branch until its RC tests finish. Once the release is merged, its reachable candidate commits can be retried after branch deletion. If NuGet already holds a version, check the publication before retrying. Changed bytes require a new version.

An RC must target a version still pending at its tagged commit. For example, once `sdk-v2.1.0` is on a branch, a later Windows-only commit cannot publish `2.1.0-rc.42` by adding a tag manually. A retry of an earlier RC on its original release-branch commit remains eligible after the stable merge.

## Local rehearsal

Install [GitVersion.Tool](https://www.nuget.org/packages/GitVersion.Tool/6.8.0) 6.8.0 and put `dotnet-gitversion` on the path (or set `GITVERSION_EXE` to its full path). From the repo root run:

```powershell
python eng/test-desktop-release.py
dotnet test src/Gaia.Sdk.Tests -c Release
dotnet pack src/Gaia.Sdk -c Release -p:Version=2.1.0-rc.42 -o artifacts/sdk
./eng/test-sdk-package.ps1 -PackagePath artifacts/sdk/Gaia.Sdk.2.1.0-rc.42.nupkg
```

The GitFlow test creates its own temporary Git repository. The package smoke test installs the local archive into a new console app and runs it. Neither requires GitHub write access or NuGet publishing credentials.
