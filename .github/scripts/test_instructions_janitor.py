#!/usr/bin/env python3

import importlib.util
import pathlib
import tempfile
import unittest


SCRIPT_PATH = pathlib.Path(__file__).with_name("instructions_janitor.py")
SPEC = importlib.util.spec_from_file_location("instructions_janitor", SCRIPT_PATH)
assert SPEC is not None
assert SPEC.loader is not None
JANITOR = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(JANITOR)


class InstructionsJanitorTests(unittest.TestCase):
    def test_curated_agents_are_excluded_from_audit_sources(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            agents = root / ".github" / "agents"
            agents.mkdir(parents=True)
            curated_agents = (
                "build-perf.agent.md",
                "msbuild.agent.md",
                "msbuild-code-review.agent.md",
                "msbuild-reviewer.agent.md",
                "code-testing-builder.agent.md",
                "code-testing-fixer.agent.md",
                "code-testing-implementer.agent.md",
                "code-testing-linter.agent.md",
                "code-testing-planner.agent.md",
                "code-testing-researcher.agent.md",
                "code-testing-tester.agent.md",
                "test-quality-auditor.agent.md",
                "testability-migration.agent.md",
            )
            for name in curated_agents:
                (agents / name).write_text("curated", encoding="utf-8")
            (agents / "expert-reviewer.agent.md").write_text("repository-owned", encoding="utf-8")

            paths = [JANITOR._relative_path(root, path) for path in JANITOR.discover_sources(root)]
            audit = JANITOR.collect_audit(root, 1, batch_size=1)

            self.assertEqual([".github/agents/expert-reviewer.agent.md"], paths)
            self.assertIn(
                ".github/agents/msbuild*.agent.md (curated agent)",
                audit["scope"]["excludes"],
            )

    def test_pr_file_allowlist_only_includes_repository_owned_guidance(self) -> None:
        workflow = SCRIPT_PATH.parent.parent / "workflows" / "instructions-janitor.md"
        content = workflow.read_text(encoding="utf-8")
        allowlist_start = content.index("    allowed-files:\n")
        allowlist_end = content.index("    protected-files:", allowlist_start)
        allowed_files = [
            line.strip()[2:]
            for line in content[allowlist_start:allowlist_end].splitlines()[1:]
            if line.strip().startswith("- ")
        ]

        self.assertEqual(
            [
                "CONTRIBUTING.md",
                ".github/agents/expert-reviewer.agent.md",
                ".github/skills/**",
            ],
            allowed_files,
        )

    def test_byte_limited_batches_cover_every_source_before_repeating(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            instructions = root / ".github" / "instructions"
            instructions.mkdir(parents=True)
            for index in range(5):
                (instructions / f"source-{index}.instructions.md").write_text(
                    "x" * 30_000, encoding="utf-8"
                )

            audits = [
                JANITOR.collect_audit(
                    root,
                    run_number,
                    batch_size=5,
                    max_batch_bytes=75_000,
                    max_document_bytes=75_000,
                )
                for run_number in range(1, 4)
            ]

            selected_paths = [
                item["path"]
                for audit in audits
                for item in audit["selected"]
            ]
            self.assertEqual(5, len(selected_paths))
            self.assertEqual(5, len(set(selected_paths)))
            self.assertLessEqual(max(audit["selected_bytes"] for audit in audits), 75_000)
            self.assertEqual(3, len(audits[0]["data_notes"]))
            self.assertTrue(all("deferred:" in note for note in audits[0]["data_notes"]))

    def test_round_robin_selects_distinct_bounded_instruction_batches(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            (root / "AGENTS.md").write_text("root rules", encoding="utf-8")
            (root / "CONTRIBUTING.md").write_text("contribution rules", encoding="utf-8")
            (root / ".github" / "agents").mkdir(parents=True)
            (root / ".github" / "agents" / "builder.agent.md").write_text("agent rules", encoding="utf-8")
            (root / ".github" / "skills" / "example").mkdir(parents=True)
            (root / ".github" / "skills" / "example" / "SKILL.md").write_text("skill rules", encoding="utf-8")
            (root / ".github" / "workflows").mkdir(parents=True)
            (root / ".github" / "workflows" / "example.md").write_text("workflow rules", encoding="utf-8")

            first = JANITOR.collect_audit(
                root, 1, batch_size=2, max_batch_bytes=100, max_document_bytes=100
            )
            second = JANITOR.collect_audit(
                root, 2, batch_size=2, max_batch_bytes=100, max_document_bytes=100
            )

            first_paths = [item["path"] for item in first["selected"]]
            second_paths = [item["path"] for item in second["selected"]]
            self.assertEqual(2, len(first_paths))
            self.assertEqual(2, len(second_paths))
            self.assertEqual(4, len(set(first_paths + second_paths)))
            self.assertLessEqual(first["selected_bytes"], 100)
            self.assertLessEqual(second["selected_bytes"], 100)

    def test_managed_curation_block_is_omitted_from_audit_content(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            root_file = root / "AGENTS.md"
            root_file.write_text(
                "Local rules\n"
                f"{JANITOR.MANAGED_BEGIN}\nmanaged text\n{JANITOR.MANAGED_END}\n"
                "More local rules\n",
                encoding="utf-8",
            )

            selected = JANITOR.collect_audit(root, 1, batch_size=1)["selected"][0]

            self.assertIn("Local rules", selected["content"])
            self.assertIn("More local rules", selected["content"])
            self.assertNotIn("managed text", selected["content"])
            self.assertEqual(64, len(selected["sha256"]))

    def test_curated_and_generated_content_is_excluded(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            curated_instruction = root / ".github" / "instructions" / "copilot-curate.instructions.md"
            curated_instruction.parent.mkdir(parents=True)
            curated_instruction.write_text("managed", encoding="utf-8")
            curated_skill = root / ".agents" / "skills" / "vendor" / "SKILL.md"
            curated_skill.parent.mkdir(parents=True)
            curated_skill.write_text("curated", encoding="utf-8")
            (root / ".github" / "workflows").mkdir(parents=True)
            (root / ".github" / "workflows" / "example.lock.yml").write_text("generated", encoding="utf-8")
            (root / ".github" / "workflows" / "example.md").write_text("local prompt", encoding="utf-8")

            paths = [JANITOR._relative_path(root, path) for path in JANITOR.discover_sources(root)]

            self.assertEqual([".github/workflows/example.md"], paths)

    def test_unbalanced_managed_markers_fail_closed(self) -> None:
        with self.assertRaisesRegex(ValueError, "malformed"):
            JANITOR.remove_managed_section(
                f"rules\n{JANITOR.MANAGED_BEGIN}\nmanaged\n",
                "AGENTS.md",
            )

    def test_invalid_utf8_fails_instead_of_skipping_a_source(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            (root / "AGENTS.md").write_bytes(b"\xff")

            with self.assertRaisesRegex(ValueError, "valid UTF-8"):
                JANITOR.collect_audit(root, 1)


if __name__ == "__main__":
    unittest.main()
