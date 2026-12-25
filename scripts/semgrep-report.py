#!/usr/bin/env python3
"""Prints the findings of a Semgrep JSON report and fails on any problem.

usage: semgrep-report.py <report.json> [--planted]

Exit status 1 when the report has a finding, when Semgrep could not read a file
or finish a rule, or when it skipped every C# file of a folder it must read:
Semgrep itself only warns about the last two. With --planted, the report is of
.semgrep/planted, where each file must have a finding, but not one named
allowed-*.
"""

import json
import pathlib
import sys


def main():
    if len(sys.argv) not in (2, 3) or sys.argv[2:] not in ([], ["--planted"]):
        raise SystemExit(__doc__.strip().splitlines()[2])
    report = json.loads(pathlib.Path(sys.argv[1]).read_text(encoding="utf-8"))
    problems = [
        f"{error.get('path', 'semgrep')}: {error.get('message', error.get('type'))}"
        for error in report["errors"]
    ]
    found = {finding["path"] for finding in report["results"]}
    if len(sys.argv) == 3:
        for path in sorted(pathlib.Path(".semgrep/planted").iterdir()):
            if (path.name in found) == path.name.startswith("allowed-"):
                problems.append(f"{path}: the opposite result was expected")
    else:
        for finding in report["results"]:
            rule = finding["check_id"].rsplit(".", 1)[-1]
            line = finding["start"]["line"]
            problems.append(f"{finding['path']}:{line}: {rule}: {finding['extra']['message']}")
        scanned = report["paths"]["scanned"]
        for folder in sorted(pathlib.Path().glob("qkeyhold-*/*/")):
            files = any(folder.glob("*.cs"))
            if files and not any(path.startswith(f"{folder}/") for path in scanned):
                problems.append(f"{folder}: no file was scanned")
    for problem in problems:
        print(problem, file=sys.stderr)
    return 1 if problems else 0


sys.exit(main())
