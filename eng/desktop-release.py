"""Release planning in a disposable Actions checkout. Never writes remote refs."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET

NUMBER = r"(?:0|[1-9][0-9]*)"
VERSION = rf"{NUMBER}\.{NUMBER}\.{NUMBER}"
RELEASE_BRANCH = r"(release|hotfix)/" + VERSION
SDK_PROJECT = "src/Gaia.Sdk/Gaia.Sdk.csproj"
WINUI_MANIFEST = "src/GaiaDesktop.WinUI/Package.appxmanifest"
WINUI_VERSION = r"[0-9]+(?:\.[0-9]+){3}"
PACKAGE_INPUTS = ("src/Gaia.Sdk", "src/Directory.Build.props", "LICENSE.md")


def git(*args):
    return subprocess.check_output(["git", *args], text=True).strip()


def commit(ref):
    return git("rev-parse", "--verify", f"{ref}^{{commit}}")


def changed(a, b):
    return bool(git("diff", "--name-only", a, b, "--", *PACKAGE_INPUTS))


def versions(revision=None):
    def root(path):
        if revision is None:
            return ET.parse(path).getroot()
        if not git("ls-tree", "--name-only", revision, "--", path):
            return ET.Element("missing")
        return ET.fromstring(subprocess.check_output(["git", "show", f"{revision}:{path}"]))

    sdk = root(SDK_PROJECT).findtext("./PropertyGroup/VersionPrefix")
    identity = root(WINUI_MANIFEST).find("{*}Identity")
    winui = identity.get("Version") if identity is not None else None
    if revision is None and (not re.fullmatch(VERSION, sdk or "") or not re.fullmatch(WINUI_VERSION, winui or "")):
        raise ValueError("Expected an SDK VersionPrefix and a four-part Windows package version.")
    return sdk, winui


def component_changes(sdk, winui):
    # Start before the merge so a retry cannot compare the release with itself.
    # Only stable Desktop tags on the stable branch's first-parent history count.
    history = git("log", "--first-parent", "--decorate=short", "--decorate-refs=refs/tags/v*",
                  "--format=%H %D", "HEAD^1")
    for line in history.splitlines():
        revision, _, refs = line.partition(" ")
        if any(re.fullmatch("tag: v" + VERSION, ref) for ref in refs.split(", ")):
            old_sdk, old_winui = versions(revision)
            break
    else:
        return {"sdk_change": "First Desktop release", "winui_change": "First Desktop release"}

    def describe(current, previous, pattern):
        if not re.fullmatch(pattern, previous or ""):
            return "No previous version recorded"
        return "Unchanged" if current == previous else f"Updated from `{previous}`"

    return {"sdk_change": describe(sdk, old_sdk, VERSION),
            "winui_change": describe(winui, old_winui, WINUI_VERSION)}


def plan_sdk(version, stable, run_number):
    target = f"sdk-v{version}"
    tags = git("tag", "--merged", "HEAD", "--list", "sdk-v*").splitlines()
    if git("tag", "-l", target) and target not in tags:
        raise ValueError(f"{target} already exists outside this branch. Reconcile the release history.")
    stable_tags = [tag for tag in tags if re.fullmatch("sdk-v" + VERSION, tag)]
    if stable_tags:
        latest = max(stable_tags, key=lambda tag: tuple(map(int, tag[5:].split("."))))
        if tuple(map(int, version.split("."))) < tuple(map(int, latest[5:].split("."))):
            raise ValueError(f"SDK target {target} is older than {latest}.")
        if latest == target:
            if changed(target, "HEAD"):
                raise ValueError(f"SDK package inputs changed since {target}. Bump VersionPrefix.")
            # Repeat the handoff on a retry at the exact stable release commit.
            return target if stable and commit(target) == commit("HEAD") else ""

    if stable:
        return target
    return plan_sdk_candidate(target, tags, run_number)


def plan_sdk_candidate(target, tags, run_number):
    if not re.fullmatch(r"[1-9][0-9]*", run_number):
        raise ValueError("Expected a positive workflow run number for the RC.")
    candidate = f"{target}-rc.{run_number}"
    # A UI-only change after the last RC doesn't need another SDK candidate.
    candidates = [tag for tag in tags if re.fullmatch(re.escape(target) + r"-rc\.[0-9]+", tag)]
    if candidates:
        latest = max(candidates, key=lambda tag: int(tag.rsplit(".", 1)[1]))
        if not changed(latest, "HEAD"):
            return candidate if latest == candidate and commit(latest) == commit("HEAD") else ""
    return candidate


def check_sdk_tag(tag):
    sdk, _ = versions()
    match = re.fullmatch(r"sdk-v(" + VERSION + r")(-rc\." + NUMBER + r")?", tag)
    if not match or match[1] != sdk or commit("refs/tags/" + tag) != commit("HEAD"):
        raise ValueError("Expected an SDK stable or RC tag matching this commit and VersionPrefix.")
    if match[2]:
        if git("tag", "--merged", "HEAD", "--list", f"sdk-v{sdk}"):
            raise ValueError(f"SDK {sdk} is already stable in this commit's history.")
        branches = git("for-each-ref", "--contains=HEAD", "--format=%(refname:strip=3)",
                       "refs/remotes/origin/release/", "refs/remotes/origin/hotfix/").splitlines()
        if any(re.fullmatch(RELEASE_BRANCH, branch) for branch in branches):
            return tag[5:]
    if in_stable_history(include_merged=bool(match[2])):
        return tag[5:]
    raise ValueError("SDK tag is outside the allowed release history.")


def in_stable_history(*, include_merged):
    # Allow retries after the reviewed release branch has merged and been deleted.
    remote_refs = git("for-each-ref", "--format=%(refname)", "refs/remotes/origin").splitlines()
    for name in ("main", "master"):
        ref = "refs/remotes/origin/" + name
        if ref in remote_refs:
            history = git("rev-list", *([] if include_merged else ["--first-parent"]), ref).splitlines()
            return commit("HEAD") in history
    return False


def platform_version(branch, sha):
    # Actions checks out the event SHA detached. Give GitVersion the real branch
    # name in this disposable checkout, independent of GitHub's synthetic PR ref.
    git("switch", "-C", branch, sha)
    env = {key: value for key, value in os.environ.items() if not key.startswith("GITHUB_")}
    tool = os.environ.get("GITVERSION_EXE", "dotnet-gitversion")
    command = [tool, "/config", "GitVersion.yml", "/nonormalize", "/nocache", "/output", "json"]
    info = json.loads(subprocess.check_output(command, env=env, text=True))
    version = info["SemVer"]
    if info["BranchName"] != branch or info["Sha"] != sha:
        raise ValueError("GitVersion calculated a different revision or branch.")
    return version


def check_tag_ownership(tags, sha):
    # Check all names before either release flow can claim a tag.
    for tag in tags:
        if tag and git("tag", "-l", tag) and commit("refs/tags/" + tag) != sha:
            raise ValueError(f"Tag {tag} already belongs to another commit.")


def plan(args):
    branch = args.branch
    stable = branch in ("main", "master")
    if branch != "develop" and not stable and not re.fullmatch(RELEASE_BRANCH, branch):
        raise ValueError("Invalid GitFlow branch.")
    sha = commit("HEAD")
    if stable:
        parents = git("show", "-s", "--format=%P", sha).split()
        if len(parents) != 2 or parents[1] != args.head or not re.fullmatch(RELEASE_BRANCH, args.source):
            raise ValueError("Expected a merge commit with the reviewed release or hotfix head as second parent.")
    version = platform_version(branch, sha)
    if branch == "develop":
        if not re.fullmatch(VERSION + r"-alpha\.[0-9]+", version):
            raise ValueError(f"Unexpected develop version {version}.")
        return {"platform_version": version, "sdk_tag": ""}
    target = (args.source if stable else branch).split("/")[1]
    expected = re.escape(target) if stable else re.escape(target) + r"-beta\.[0-9]+"
    if not re.fullmatch(expected, version):
        raise ValueError(f"GitVersion calculated {version}, expected {target} on {branch}.")
    sdk, winui = versions()
    sdk_tag = plan_sdk(sdk, stable, args.run_number)
    check_tag_ownership([sdk_tag, "v" + version if stable else ""], sha)
    result = {"platform_version": version, "winui_version": winui, "sdk_version": sdk, "sdk_tag": sdk_tag}
    if stable:
        result.update(component_changes(sdk, winui))
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--branch")
    parser.add_argument("--source", default="")
    parser.add_argument("--head")
    parser.add_argument("--run-number", default="")
    parser.add_argument("--sdk-tag")
    args = parser.parse_args()
    result = {"version": check_sdk_tag(args.sdk_tag)} if args.sdk_tag else plan(args)
    for key, value in result.items():
        print(f"{key}={value}")
    if output := os.getenv("GITHUB_OUTPUT"):
        with open(output, "a", encoding="utf-8") as stream:
            for key, value in result.items():
                print(f"{key}={value}", file=stream)
