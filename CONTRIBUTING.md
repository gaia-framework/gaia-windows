# Contributing to GAIA Windows

Start fixes and features from `develop`. Open your pull request against `gaia-framework/gaia-windows:develop`. Maintainers use `main` for stable releases.

## Make a change

1. Fork the repository on GitHub and clone your fork. From the clone, add the upstream remote once and create a topic branch from the latest upstream `develop`.

   ```shell
   git remote add upstream https://github.com/gaia-framework/gaia-windows.git
   git fetch upstream
   git switch -c fix/short-description upstream/develop
   ```

2. Make the change and run the relevant checks. The [build and test instructions](README.md#build-and-test) cover Windows prerequisites, the WinUI solution, desktop and SDK tests, and viewer bundles. For a change affecting desktop users or SDK consumers, add an entry under `Unreleased` in [CHANGELOG.md](CHANGELOG.md).

3. Commit your changes and push your topic branch to your fork.

   ```shell
   git push -u origin HEAD
   ```

4. Open a pull request. In GitHub's base branch selector, choose **develop**. Describe the change, how you tested it, and any effect on existing callers. For visible WinUI changes, a screenshot helps reviewers check the result.

## Pull request checks

Windows CI builds the proposed merge in Release x64 and Debug x86, runs the desktop and SDK tests, installs the SDK into a standalone app, and verifies the checked-in JavaScript bundles. Contributors can run these checks without a GAIA server, signing certificate or publishing credentials. The optional Local Agent is omitted from PR builds.

GitHub may ask a maintainer to approve a first-time contributor's workflow run. Once checks run, push any fixes to the same topic branch to update the PR.

Maintainers handle release branches, tags and publishing. See [Desktop releases](docs/versioning.md) for the release and hotfix process.
