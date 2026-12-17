import argparse
import os
from pathlib import Path
import subprocess
import time
import xml.etree.ElementTree as ET


PROJECTS = (
    "MSTest.Acceptance.IntegrationTests",
    "Microsoft.Testing.Platform.Acceptance.IntegrationTests",
)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("partition", type=int)
    parser.add_argument("partitions", type=int)
    args = parser.parse_args()
    if not 1 <= args.partition <= args.partitions <= 8:
        parser.error("Expected a 1-based partition in a group of up to eight.")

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
    failed = False
    for project in PROJECTS:
        configs = list((repo / "artifacts" / "bin" / project / "Release").rglob(f"{project}.runtimeconfig.json"))
        if len(configs) != 1:
            print(f"Expected one runtime config for {project}; found {len(configs)}.", flush=True)
            failed = True
            continue

        trx = upload / f"{project}-{args.partition}.trx"
        command = [
            str(dotnet), "exec", str(configs[0].with_name(f"{project}.dll")),
            "--minimum-expected-tests", "1",
            "--report-trx", "--report-trx-filename", trx.name, "--results-directory", str(upload),
        ]
        if args.partitions > 1:
            command += ["--partition", f"{args.partition}/{args.partitions}"]
        start = time.monotonic()
        result = subprocess.run(command, cwd=repo, env=env)
        print(f"{project}: exit {result.returncode} in {time.monotonic() - start:.1f}s.", flush=True)

        try:
            counters = ET.parse(trx).find("./{*}ResultSummary/{*}Counters")
            if counters is None or int(counters.get("executed", "0")) < 1:
                raise ValueError("expected at least one executed result")
        except (OSError, ET.ParseError, ValueError) as error:
            print(f"{trx.name}: {error}", flush=True)
            failed = True
        failed |= result.returncode != 0

    return int(failed)


if __name__ == "__main__":
    raise SystemExit(main())
