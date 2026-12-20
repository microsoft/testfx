import argparse
import os
import re
from pathlib import Path
import shutil
import subprocess
import time
import xml.etree.ElementTree as ET
import zipfile


PROJECTS = {
    "MSTest": "MSTest.Acceptance.IntegrationTests",
    "MTP": "Microsoft.Testing.Platform.Acceptance.IntegrationTests",
}

# Tests that cannot run on Helix; the regular Windows and Linux Release legs run them instead.
# docs/acceptance-tests-not-on-helix.md explains each one.
NOT_SUPPORTED_ON_HELIX_CATEGORY = "NotSupportedOnHelix"

# Besides *.trx, the file names that Arcade's Helix job-monitor post-command copies into the upload root.
SWEPT_RESULT_NAMES = {"testresults.xml", "test-results.xml", "test_results.xml", "junit-results.xml", "junitresults.xml"}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("work_item", help="<assembly>_<partition>_<partitions>, for example MSTest_3_8")
    args = parser.parse_args()
    match = re.fullmatch(r"(MSTest|MTP)_(\d+)_(\d+)", args.work_item)
    if not match or not 1 <= int(match[2]) <= int(match[3]) <= 64:
        parser.error("Expected <MSTest|MTP>_<partition>_<partitions> with a 1-based partition of up to 64.")
    project = PROJECTS[match[1]]
    partition, partitions = int(match[2]), int(match[3])

    start = time.monotonic()
    if os.name != "nt":
        # Tests crash child processes on purpose; Helix uploads every kernel core file (about 9 GB per run).
        # Managed crash/hang dumps use createdump, which this limit does not affect.
        import resource
        resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
    source = Path(os.environ["HELIX_CORRELATION_PAYLOAD"]) / "acceptance"
    repo = Path(os.environ["HELIX_WORKITEM_ROOT"]) / "repo"
    upload = Path(os.environ["HELIX_WORKITEM_UPLOAD_ROOT"])
    repo.mkdir()
    for archive in ("source.tar", "runtime.tar", "git-root.tar"):
        subprocess.run(["tar", "-xf", str(source / archive), "-C", str(repo)], check=True)
    print(f"Acceptance payload unpacked in {time.monotonic() - start:.1f}s.", flush=True)

    dotnet_root = repo / ".dotnet"
    dotnet = dotnet_root / ("dotnet.exe" if os.name == "nt" else "dotnet")
    env = os.environ.copy()
    env.update(
        DOTNET_ROOT=str(dotnet_root),
        DOTNET_ROOT_X64=str(dotnet_root),
        DOTNET_CLI_HOME=str(repo / ".dotnet-home"),
        DOTNET_GENERATE_ASPNET_CERTIFICATE="false",
        DOTNET_CLI_CONTEXT_VERBOSE="1",
        NUGET_PACKAGES=str(repo / ".packages"),
        PATH=str(dotnet_root) + os.pathsep + env["PATH"],
    )
    configs = list((repo / "artifacts" / "bin" / project / "Release").rglob(f"{project}.runtimeconfig.json"))
    if len(configs) != 1:
        print(f"Expected one runtime config for {project}; found {len(configs)}.", flush=True)
        return 1

    # Acceptance tests attach generated child reports (including intentional failures) to their results. Keep them
    # out of the upload root, which the Helix job monitor scans recursively for result files to publish.
    results = Path(os.environ["HELIX_WORKITEM_ROOT"]) / "results"
    trx = results / f"{project}-{partition}.trx"
    command = [
        str(dotnet), "exec", str(configs[0].with_name(f"{project}.dll")),
        "--minimum-expected-tests", "1",
        "--filter", f"TestCategory!={NOT_SUPPORTED_ON_HELIX_CATEGORY}",
        "--report-trx", "--report-trx-filename", trx.name, "--results-directory", str(results),
        # test/Directory.Build.targets passes these to in-agent runs; keep them so a hang produces a dump in results
        # (zipped below) well before the 45-minute Helix work-item timeout in eng/helix/acceptance.proj.
        "--hangdump", "--hangdump-timeout", "15m",
    ]
    if partitions > 1:
        command += ["--partition", f"{partition}/{partitions}"]
    start = time.monotonic()
    result = subprocess.run(command, cwd=repo, env=env)
    print(f"{project} partition {partition}/{partitions}: exit {result.returncode} in {time.monotonic() - start:.1f}s.", flush=True)

    failed = result.returncode != 0
    if trx.is_file():
        shutil.copy2(trx, upload / trx.name)
    if results.is_dir() and any(path != trx for path in results.rglob("*") if path.is_file()):
        shutil.make_archive(str(upload / f"{project}-{partition}-results"), "zip", results)

    # Generated test assets log their builds here; the worker is discarded after the run, so keep only the binlogs.
    test_suite = repo / "artifacts" / "tmp" / "Release" / "testsuite"
    binlogs = sorted(test_suite.rglob("*.binlog")) if test_suite.is_dir() else []
    if binlogs:
        with zipfile.ZipFile(upload / f"{project}-{partition}-binlogs.zip", "w", zipfile.ZIP_DEFLATED) as archive:
            for path in binlogs:
                archive.write(path, path.relative_to(test_suite))

    try:
        counters = ET.parse(trx).find("./{*}ResultSummary/{*}Counters")
        if counters is None or int(counters.get("executed", "0")) < 1:
            raise ValueError("expected at least one executed result")
    except (OSError, ET.ParseError, ValueError) as error:
        print(f"{trx.name}: {error}", flush=True)
        failed = True

    # With the job monitor enabled, Arcade's Helix SDK appends a post-command that copies every result-shaped file
    # within a few levels of the work item directory into the upload root. Generated test assets under repo and the
    # child reports in results would then be published as real results, so remove them; the upload root already
    # holds the outer TRX and the zipped diagnostics.
    for root in (repo, results):
        for path in root.rglob("*"):
            if path.is_file() and (path.suffix.lower() == ".trx" or path.name.lower() in SWEPT_RESULT_NAMES):
                path.unlink()

    return int(failed)


if __name__ == "__main__":
    raise SystemExit(main())
