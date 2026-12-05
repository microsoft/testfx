#!/usr/bin/env python3

import importlib.util
import io
import json
import os
from pathlib import Path
import tempfile
import unittest
import unittest.mock
from urllib.error import URLError


SCRIPT_PATH = Path(__file__).with_name("update_bundled_playwright.py")
SPEC = importlib.util.spec_from_file_location("update_bundled_playwright", SCRIPT_PATH)
assert SPEC is not None
assert SPEC.loader is not None
UPDATER = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(UPDATER)

NUGET_URL = (
    "https://api.nuget.org/v3-flatcontainer/"
    "microsoft.playwright.mstest.v4/index.json"
)
CI_URL = (
    "https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/"
    "nuget/v3/flat2/microsoft.playwright.mstest.v4/index.json"
)
CI_DEPENDENCY_URLS = (
    "https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/"
    "nuget/v3/flat2/microsoft.playwright.testadapter/index.json",
    "https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/"
    "nuget/v3/flat2/microsoft.playwright/index.json",
)


class UpdateBundledPlaywrightTests(unittest.TestCase):
    def setUp(self) -> None:
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.props = Path(directory.name) / "Directory.Packages.props"
        self.output = Path(directory.name) / "output"
        self.props.write_text(
            '<Project><MicrosoftPlaywrightVersion>1.65.1</MicrosoftPlaywrightVersion>'
            '<PackageVersion Include="Microsoft.Playwright.MSTest.v4" Version="1.65.1" />'
            "</Project>",
            encoding="utf-8",
        )
        self.nuget_versions = ["1.65.1", "1.65.2", "1.66.0-preview.1"]
        self.ci_versions = {url: ["1.65.1"] for url in (CI_URL, *CI_DEPENDENCY_URLS)}
        self.ci_error_url = None
        self.requested_urls = []
        self.enterContext(unittest.mock.patch.object(UPDATER, "PROPS_PATH", self.props))
        self.enterContext(unittest.mock.patch.dict(os.environ, {"GITHUB_OUTPUT": str(self.output)}))
        self.enterContext(unittest.mock.patch.object(UPDATER.urllib.request, "urlopen", self.urlopen))

    def urlopen(self, url: str, timeout: int) -> io.BytesIO:
        self.requested_urls.append(url)
        if url == NUGET_URL:
            versions = self.nuget_versions
        elif url in self.ci_versions:
            if url == self.ci_error_url:
                raise URLError("simulated feed failure")
            versions = self.ci_versions[url]
        else:
            self.fail(f"Unexpected package source: {url}")
        return io.BytesIO(json.dumps({"versions": versions}).encode("utf-8"))

    def versions(self) -> tuple[str, str]:
        return UPDATER.read_current_versions(self.props.read_text(encoding="utf-8"))

    def test_waits_until_the_latest_version_is_on_the_ci_feed(self) -> None:
        self.assertEqual(0, UPDATER.cmd_update())
        self.assertEqual(("1.65.1", "1.65.1"), self.versions())
        self.assertIn("changed=false", self.output.read_text(encoding="utf-8"))
        self.assertEqual([NUGET_URL, CI_URL, *CI_DEPENDENCY_URLS], self.requested_urls)

    def test_updates_both_values_when_the_ci_feed_catches_up(self) -> None:
        self.ci_versions = {
            url: ["1.65.1", "1.65.2", "1.66.0-preview.1"]
            for url in (CI_URL, *CI_DEPENDENCY_URLS)
        }
        self.assertEqual(0, UPDATER.cmd_update())
        self.assertEqual(("1.65.2", "1.65.2"), self.versions())
        self.assertIn("changed=true", self.output.read_text(encoding="utf-8"))
        self.assertEqual([NUGET_URL, CI_URL, *CI_DEPENDENCY_URLS], self.requested_urls)

    def test_waits_until_each_direct_playwright_dependency_is_on_the_ci_feed(self) -> None:
        original = self.props.read_text(encoding="utf-8")
        for missing_url in CI_DEPENDENCY_URLS:
            with self.subTest(missing_url=missing_url):
                self.props.write_text(original, encoding="utf-8")
                self.ci_versions = {
                    url: ["1.65.1", "1.65.2"]
                    for url in (CI_URL, *CI_DEPENDENCY_URLS)
                }
                self.ci_versions[missing_url] = ["1.65.1"]
                self.assertEqual(0, UPDATER.cmd_update())
                self.assertEqual(("1.65.1", "1.65.1"), self.versions())

    def test_chooses_the_latest_stable_version_available_on_both_feeds(self) -> None:
        self.props.write_text(
            self.props.read_text(encoding="utf-8").replace("1.65.1", "1.65.0"),
            encoding="utf-8",
        )
        self.assertEqual(0, UPDATER.cmd_update())
        self.assertEqual(("1.65.1", "1.65.1"), self.versions())
        self.assertIn("new_version=1.65.1", self.output.read_text(encoding="utf-8"))

    def test_ci_feed_failure_does_not_modify_the_pinned_version(self) -> None:
        self.ci_error_url = CI_URL
        with self.assertRaisesRegex(URLError, "simulated feed failure"):
            UPDATER.cmd_update()
        self.assertEqual(("1.65.1", "1.65.1"), self.versions())
        self.assertFalse(self.output.exists())

    def test_dependency_feed_failure_does_not_modify_the_pinned_version(self) -> None:
        self.ci_versions[CI_URL] = ["1.65.1", "1.65.2"]
        self.ci_error_url = CI_DEPENDENCY_URLS[0]
        with self.assertRaisesRegex(URLError, "simulated feed failure"):
            UPDATER.cmd_update()
        self.assertEqual(("1.65.1", "1.65.1"), self.versions())
        self.assertFalse(self.output.exists())

    def test_no_shared_stable_version_fails_without_modifying_the_pin(self) -> None:
        self.ci_versions = {
            url: ["1.66.0-preview.1", "1.64.0"]
            for url in (CI_URL, *CI_DEPENDENCY_URLS)
        }
        with self.assertRaisesRegex(RuntimeError, "stable"):
            UPDATER.cmd_update()
        self.assertEqual(("1.65.1", "1.65.1"), self.versions())
        self.assertFalse(self.output.exists())


if __name__ == "__main__":
    unittest.main()
