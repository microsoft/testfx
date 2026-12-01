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
