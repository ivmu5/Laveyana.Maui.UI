"""Regression tests preventing literal ${ github.* } in workflows."""
import unittest

from check_workflows import validate_expressions


class GithubExpressionsTests(unittest.TestCase):
    def test_wrong_single_brace_expression_is_rejected(self):
        samples = [
            "ref: ${ github.event.workflow_run.head_sha }",
            "env:\n  GH_TOKEN: ${github.token}",
            "group: release-${ inputs.release_tag || github.event.release.tag_name }",
        ]
        for sample in samples:
            with self.subTest(sample=sample):
                with self.assertRaises(ValueError):
                    validate_expressions(sample)

    def test_github_double_braces_are_valid(self):
        validate_expressions("ref: ${{ github.event.workflow_run.head_sha }}")

    def test_release_creation_requires_checkout(self):
        from pathlib import Path
        from tempfile import TemporaryDirectory
        from check_workflows import check

        sample = """name: Release
on:
  workflow_dispatch:
jobs:
  release:
    steps:
      - name: Create
        run: gh release create v0.26.11.1
"""
        with TemporaryDirectory() as temp:
            path = Path(temp) / "release.yml"
            path.write_text(sample, encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "without preceding actions/checkout"):
                check(path)
            path.write_text(
                sample.replace("      - name: Create", "      - uses: actions/checkout@v4\n      - name: Create"),
                encoding="utf-8",
            )
            check(path)

    def test_publisher_is_only_release_entry_point(self):
        from pathlib import Path
        import yaml
        from check_workflows import StrictLoader

        root = Path(__file__).resolve().parents[1] / ".github" / "workflows"
        self.assertFalse((root / "automatic-release.yml").exists())
        for path in root.glob("*.yml"):
            source = path.read_text(encoding="utf-8")
            workflow = yaml.load(source, Loader=StrictLoader)
            if path.name != "publish-nuget.yml":
                self.assertNotIn("gh release create ", source)
                self.assertNotIn("dotnet nuget push ", source)
                self.assertNotIn("id-token: write", source)
                continue
            triggers = workflow["on"]
            self.assertEqual(triggers["workflow_run"], {
                "workflows": ["Verify"], "types": ["completed"], "branches": ["master"]
            })
            self.assertEqual(triggers["release"], {"types": ["published"]})
            self.assertEqual(set(triggers), {"workflow_run", "release", "workflow_dispatch"})
            self.assertEqual(triggers["workflow_dispatch"]["inputs"]["release_tag"]["required"], "true")
            jobs = workflow["jobs"]
            select = jobs["select"]
            for condition in ("conclusion == 'success'",
                              "(github.event.workflow_run.event == 'push' ||",
                              "github.event.workflow_run.event == 'workflow_dispatch') &&",
                              "head_branch == 'master'", "head_repository.full_name == github.repository",
                              "github.ref == 'refs/heads/master'"):
                self.assertIn(condition, select["if"])
            self.assertNotIn("event == 'pull_request'", select["if"])
            verify = yaml.load((root / "verify.yml").read_text(encoding="utf-8"), Loader=StrictLoader)
            self.assertIn("workflow_dispatch", verify["on"])
            self.assertIn("master", verify["on"]["push"]["branches"])
            script = select["steps"][1]["run"]
            for guard in ("git ls-remote --exit-code", "Release $tag already exists",
                          "Verify is not for the latest master commit", "git merge-base --is-ancestor",
                          "Release tag does not resolve to the verified commit"):
                self.assertIn(guard, script)
            self.assertEqual(select["permissions"], {"contents": "write"})
            self.assertEqual(workflow["concurrency"]["cancel-in-progress"], "false")
            for name in ("prepare", "prepare-android", "publish"):
                job = jobs[name]
                self.assertIn("select", job["needs"])
                self.assertEqual(job["if"], "needs.select.outputs.publish == 'true'")
                self.assertEqual(job["steps"][0]["with"]["ref"], "${{ needs.select.outputs.sha }}")
            self.assertEqual(jobs["publish"]["environment"], "nuget-release")
            self.assertEqual(jobs["publish"]["permissions"]["id-token"], "write")
            self.assertIn("Inspect all three packages before acquiring publishing credentials", source)

    def test_shell_expansions_remain_valid(self):
        validate_expressions('run: |\n  version="${VERSION_TAG#v}"\n  echo "${flags[@]}"')


if __name__ == "__main__":
    unittest.main()
