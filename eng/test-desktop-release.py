"""Exercise tag planning against real GitVersion and a disposable Git history."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
PROJECT = Path("src/Gaia.Sdk/Gaia.Sdk.csproj")


class ReleaseFlow(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.repo = Path(self.temp.name)
        self.git("init", "-b", "master")
        self.git("config", "user.name", "Rehearsal")
        self.git("config", "user.email", "rehearsal@example.invalid")
        self.git("config", "commit.gpgsign", "false")
        self.git("config", "tag.gpgsign", "false")
        for file in ("GitVersion.yml", PROJECT, "src/GaiaDesktop.WinUI/Package.appxmanifest"):
            dest = self.repo / file
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / file, dest)
        self.bump("1.0.0")
        self.save("Baseline")
        self.git("tag", "v0.13.0")

    def bump(self, version):
        (self.repo / PROJECT).write_text(f"<Project><PropertyGroup><VersionPrefix>{version}</VersionPrefix></PropertyGroup></Project>")

    def git(self, *args):
        return subprocess.check_output(["git", *args], cwd=self.repo, text=True, stderr=subprocess.STDOUT).strip()

    def save(self, message):
        self.git("add", ".")
        self.git("commit", "--allow-empty", "-m", message)
        return self.git("rev-parse", "HEAD")

    def run_plan(self, *args, error=None):
        env = os.environ.copy()
        env.pop("GITHUB_OUTPUT", None)
        cmd = [sys.executable, str(ROOT / "eng/desktop-release.py"), *args]
        result = subprocess.run(cmd, cwd=self.repo, env=env, capture_output=True, text=True)
        if error:
            self.assertNotEqual(result.returncode, 0)
            self.assertIn(error, result.stderr)
            return {}
        self.assertEqual(result.returncode, 0, result.stderr)
        return dict(line.split("=", 1) for line in result.stdout.splitlines())

    def candidate(self, branch, run, **kwargs):
        return self.run_plan("--branch", branch, "--run-number", str(run), **kwargs)

    def merge_release(self, stable, branch):
        head = self.git("rev-parse", "HEAD")
        self.git("switch", stable)
        self.git("merge", "--no-ff", branch, "-m", f"Merge pull request #42 from gaia/{branch}")
        self.git("update-ref", "refs/remotes/origin/" + stable, "HEAD")
        return ["--branch", stable, "--source", branch, "--head", head]

    def test_fresh_hotfix_and_develop_at_a_stable_tag(self):
        self.git("tag", "sdk-v1.0.0")
        self.git("switch", "-c", "develop")
        develop = self.candidate("develop", 20)
        self.assertEqual(develop["sdk_tag"], "")
        self.git("switch", "-c", "hotfix/0.13.1")
        self.assertEqual(self.candidate("hotfix/0.13.1", 21)["sdk_tag"], "")
        self.bump("1.0.1")
        self.save("Fix SDK parsing")
        result = self.candidate("hotfix/0.13.1", 22)
        self.assertEqual(result["sdk_tag"], "sdk-v1.0.1-rc.22")
        merge = self.merge_release("master", "hotfix/0.13.1")
        result = self.run_plan(*merge)
        self.assertEqual(result["sdk_tag"], "sdk-v1.0.1")
        self.assertEqual(result["sdk_change"], "Updated from `1.0.0`")
        self.assertEqual(result["winui_change"], "Unchanged")

    def test_first_release_and_missing_component_in_earlier_release(self):
        self.git("tag", "-d", "v0.13.0")
        self.git("switch", "-c", "release/1.0.0")
        self.save("Prepare first release")
        merge = self.merge_release("master", "release/1.0.0")
        result = self.run_plan(*merge)
        self.assertEqual(result["winui_change"], "First Desktop release")
        self.assertEqual(result["sdk_change"], "First Desktop release")

        # Rehearse an older baseline that shipped before independent SDK versioning.
        self.git("switch", "-c", "legacy", "HEAD^1")
        (self.repo / PROJECT).write_text("<Project/>")
        self.save("Older Desktop version")
        self.git("tag", "v0.9.0")
        self.git("branch", "-f", "master", "HEAD")
        self.git("switch", "-c", "release/1.1.0")
        self.bump("1.0.0")
        self.save("Version the SDK")
        merge = self.merge_release("master", "release/1.1.0")
        self.assertEqual(self.run_plan(*merge)["sdk_change"], "No previous version recorded")

    def test_reject_conflicting_tags_and_unreviewed_stable(self):
        self.git("switch", "-c", "other-work")
        self.save("Different SDK")
        self.git("tag", "sdk-v1.0.0")
        self.git("switch", "-c", "release/0.14.0", "master")
        self.save("Release proposal")
        self.candidate("release/0.14.0", 23, error="outside this branch")
        self.run_plan("--branch", "master", "--source", "feature/0.14.0",
                      "--head", self.git("rev-parse", "HEAD"), error="second parent")
        self.run_plan("--sdk-tag", "sdk-v1.0.0-rc.01", error="Expected an SDK")
        self.candidate("release/0.14", 24, error="Invalid GitFlow branch")

    def test_gitflow(self):
        self.git("switch", "-c", "develop")
        self.save("SDK work")
        self.assertRegex(self.candidate("develop", 10)["platform_version"], r"-alpha\.\d+$")
        branch = "release/1.0.0"
        self.git("switch", "-c", branch)
        self.git("update-ref", "refs/remotes/origin/" + branch, "HEAD")
        rc = self.candidate(branch, 11)
        self.assertRegex(rc["platform_version"], r"^1\.0\.0-beta\.\d+$")
        self.assertEqual(rc["sdk_tag"], "sdk-v1.0.0-rc.11")
        self.git("tag", rc["sdk_tag"])
        self.assertEqual(self.run_plan("--sdk-tag", rc["sdk_tag"])["version"], "1.0.0-rc.11")
        self.assertEqual(self.candidate(branch, 11)["sdk_tag"], rc["sdk_tag"])
        self.save("UI adjustment")
        self.assertEqual(self.candidate(branch, 12)["sdk_tag"], "")
        (self.repo / PROJECT.parent / "Client.cs").write_text("// Candidate fix")
        self.save("SDK adjustment")
        self.assertEqual(self.candidate(branch, 13)["sdk_tag"], "sdk-v1.0.0-rc.13")
        merge = self.merge_release("master", branch)
        stable = self.run_plan(*merge)
        self.assertEqual(stable["platform_version"], "1.0.0")
        self.assertEqual(stable["sdk_tag"], "sdk-v1.0.0")
        self.assertRegex(stable["winui_version"], r"^\d+(?:\.\d+){3}$")
        self.git("tag", stable["sdk_tag"])
        self.git("tag", "v1.0.0")
        self.assertEqual(self.run_plan(*merge), stable)
        self.assertEqual(self.run_plan("--sdk-tag", stable["sdk_tag"])["version"], "1.0.0")
        self.git("tag", "sdk-v1.0.0-rc.99")
        self.run_plan("--sdk-tag", "sdk-v1.0.0-rc.99", error="already stable")
        self.git("switch", "--detach", rc["sdk_tag"])
        self.git("update-ref", "-d", "refs/remotes/origin/" + branch)
        self.assertEqual(self.run_plan("--sdk-tag", rc["sdk_tag"])["version"], "1.0.0-rc.11")
        self.git("switch", "master")
        self.run_plan(*merge[:-1], self.git("rev-parse", "HEAD"), error="second parent")

        self.git("branch", "-m", "master", "main")
        branch = "hotfix/1.0.1"
        self.git("switch", "-c", branch)
        manifest = self.repo / "src/GaiaDesktop.WinUI/Package.appxmanifest"
        manifest.write_text(manifest.read_text().replace(f'Version="{stable["winui_version"]}"', 'Version="4.2.1.0"'))
        self.save("Release a new Windows build")
        self.assertEqual(self.candidate(branch, 14)["sdk_tag"], "")
        self.git("update-ref", "refs/remotes/origin/" + branch, "HEAD")
        self.git("tag", "sdk-v1.0.0-rc.14")
        self.run_plan("--sdk-tag", "sdk-v1.0.0-rc.14", error="already stable")
        merge = self.merge_release("main", branch)
        result = self.run_plan(*merge)
        self.assertEqual((result["platform_version"], result["sdk_tag"]), ("1.0.1", ""))
        self.assertEqual(result["winui_change"], f"Updated from `{stable['winui_version']}`")
        self.assertEqual(result["sdk_change"], "Unchanged")
        self.git("tag", "v1.0.1")
        self.git("switch", "-c", "release/1.1.0")
        (self.repo / PROJECT.parent / "Client.cs").write_text("// New API")
        self.save("Add an SDK feature")
        self.candidate("release/1.1.0", 15, error="Bump VersionPrefix")
        self.bump("1.1.0")
        self.save("Choose the SDK target")
        self.assertEqual(self.candidate("release/1.1.0", 16)["sdk_tag"], "sdk-v1.1.0-rc.16")
        self.git("tag", "sdk-v1.1.0")
        self.run_plan("--sdk-tag", "sdk-v1.1.0", error="outside the allowed")
        self.git("tag", "sdk-v2.0.0")
        self.run_plan("--sdk-tag", "sdk-v2.0.0", error="VersionPrefix")


if __name__ == "__main__":
    unittest.main()
