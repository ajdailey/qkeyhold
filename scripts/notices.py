#!/usr/bin/env python3
"""Writes THIRD-PARTY-NOTICES.txt: what the bundles contain, with the license texts.

usage: notices.py             writes the file
       notices.py --check     fails when the file is out of date
       notices.py --sources   fails when a text of our own is from another commit
                              than the restored package

The texts come from the restored packages and the .NET runtime of a published
bundle, so publish one target first, except for --sources. qkeyhold-dist/src/notices/ holds the texts
that a package leaves out, from its repository at the commit the package names.
Opens no network connection.
"""

import json
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
FILE = ROOT / "THIRD-PARTY-NOTICES.txt"
PROJECT = ROOT / "qkeyhold-launcher/src/QKeyhold.Launcher.csproj"
LOCK = ROOT / "qkeyhold-launcher/src/packages.lock.json"
OWN = ROOT / "qkeyhold-dist/src/notices"
RUNTIME_PACK = "microsoft.netcore.app.runtime."
RUNTIME = ".NET runtime"
LINE = "=" * 80

# In the lock file and in no bundle. NoticesTests has the same list.
NOT_SHIPPED = {
    "Avalonia.BuildServices",  # Part of the build.
    "Microsoft.NET.ILLink.Tasks",  # Part of the build.
    "HarfBuzzSharp.NativeAssets.WebAssembly",  # For browsers.
    "SkiaSharp.NativeAssets.WebAssembly",  # For browsers.
}

# In the program without a package, with the version. NoticesTests has the same list. The files are
# in qkeyhold-dist/src/icons/standard/tabler.
NO_PACKAGE = {"Tabler Icons": "3.65.0"}

# Title, packages, texts in each of the packages, then for texts of OWN the commit they are from.
# A name that ends in "*" stands for all that start so.
PARTS = [
    (
        "Avalonia",
        ["Avalonia", "Avalonia.*"],
        [],
        "544998eebf83ef4682b3201b40118a5554f9a69d",
        ["Avalonia-LICENSE.txt", "Avalonia-NOTICE.txt"],
    ),
    ("ANGLE", ["Avalonia.Angle.Windows.Natives"], ["LICENSE"], None, []),
    (
        "MicroCom",
        ["MicroCom.Runtime"],
        [],
        "cd2fa3c89525fbe7b46bd13f9ec8c77bd829e815",
        ["MicroCom-LICENSE.txt"],
    ),
    (
        "Tmds.DBus",
        ["Tmds.DBus.Protocol"],
        [],
        "5557e043025de2251128ab8048c9d3f0cf50495e",
        ["Tmds.DBus-COPYING.txt"],
    ),
    (
        "SkiaSharp and HarfBuzzSharp",
        ["SkiaSharp", "SkiaSharp.*", "HarfBuzzSharp", "HarfBuzzSharp.*"],
        ["LICENSE.txt"],
        None,
        [],
    ),
    (
        "Skia and HarfBuzz",
        ["SkiaSharp.NativeAssets.*", "HarfBuzzSharp.NativeAssets.*"],
        ["THIRD-PARTY-NOTICES.txt"],
        None,
        [],
    ),
    ("Tabler Icons", ["Tabler Icons"], [], None, ["Tabler-Icons-LICENSE.txt"]),
    (
        ".NET",
        [RUNTIME, "Microsoft.Extensions.*"],
        ["LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"],
        None,
        [],
    ),
]


def fail(message):
    sys.exit(f"notices: {message}")


def build_property(name):
    result = subprocess.run(
        ["dotnet", "msbuild", str(PROJECT), f"-getProperty:{name}"],
        capture_output=True,
        text=True,
        check=False,
    )
    value = result.stdout.strip()
    if result.returncode != 0 or not value:
        fail(f"no {name}; restore the packages first\n{result.stdout}{result.stderr}")
    return value


def shipped_packages():
    """Name and version of each package in a bundle, from the lock file."""
    lock = json.loads(LOCK.read_text("utf-8"))
    found = {
        (name, package["resolved"])
        for target in lock["dependencies"].values()
        for name, package in target.items()
        if package["type"] != "Project" and name not in NOT_SHIPPED
    }
    return dict(sorted(found, key=lambda item: item[0].lower()))


def read(path):
    """A text as its project wrote it, but with the line ends of Linux."""
    if not path.is_file():
        fail(f"{path} is missing")
    return path.read_bytes().decode("utf-8-sig").replace("\r\n", "\n").strip("\n") + "\n"


def matches(name, patterns):
    return any(
        name.startswith(pattern[:-1]) if pattern.endswith("*") else name == pattern
        for pattern in patterns
    )


def folders_of(name, version, store):
    """Where the package is. The runtime is one package for each system."""
    if name in NO_PACKAGE:
        return [OWN]
    if name != RUNTIME:
        return [store / name.lower() / version]
    packs = sorted(store.glob(f"{RUNTIME_PACK}*/{version}"))
    if not packs:
        fail(f"no .NET runtime {version}; run scripts/publish.sh for one target first")
    return packs


def nuspec(folder):
    return next(folder.glob("*.nuspec")).read_text("utf-8-sig")


def between(text, start, end):
    return text.split(start, 1)[1].split(end, 1)[0] if start in text else ""


def checked_nuspec(folder, commit):
    """The description of a package from the commit that our texts are from."""
    source = nuspec(folder)
    if between(source, 'commit="', '"') != commit:
        fail(f"{folder} is from another commit than {commit}: renew the texts in {OWN}")
    return source


def check_sources():
    """Needs the restored packages only, so the gate finds a changed version without a bundle."""
    store = Path(build_property("NuGetPackageRoot"))
    for name, version in shipped_packages().items():
        for _, patterns, _, commit, _ in PARTS:
            if commit and matches(name, patterns) and name != "Avalonia.Angle.Windows.Natives":
                checked_nuspec(store / name.lower() / version, commit)


def texts_of(part, folders):
    """The license texts of a part, each once."""
    _, _, names, commit, own = part
    texts = []
    for name in names:
        found = {read(path) for folder in folders if (path := folder / name).is_file()}
        if len(found) != 1:
            fail(f"{part[0]}: {len(found)} different texts {name}, not 1")
        texts += found
    for folder in folders if commit else []:
        source = checked_nuspec(folder, commit)
        line = between(source, "<copyright>", "</copyright>") + "\n"
        if line not in texts:
            texts.append(line)
    return texts + [read(OWN / name) for name in own]


def content():
    store = Path(build_property("NuGetPackageRoot"))
    packages = shipped_packages()
    packages.update(NO_PACKAGE)
    packages[RUNTIME] = build_property("BundledNETCoreAppPackageVersion")
    lines = [
        "QKeyhold contains the packages below, on each system those it needs. Their",
        "license texts follow, as their projects wrote them.",
        "",
        *(f"- {name} {version}" for name, version in packages.items()),
    ]
    covered = set()
    for part in PARTS:
        title, patterns = part[:2]
        names = [name for name in packages if matches(name, patterns)]
        if title == "Avalonia":
            names.remove("Avalonia.Angle.Windows.Natives")
        folders = [folder for name in names for folder in folders_of(name, packages[name], store)]
        if not folders:
            fail(f"no package for {title}")
        covered.update(names)
        lines += ["", LINE, title, LINE]
        for text in texts_of(part, folders):
            lines += ["", text.rstrip("\n")]
    if missing := packages.keys() - covered:
        fail(f"no license text for {', '.join(sorted(missing))}")
    return ("\n".join(lines) + "\n").encode("utf-8")


def main():
    if sys.argv[1:] not in ([], ["--check"], ["--sources"]):
        fail("usage: notices.py [--check | --sources]")
    os.environ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    os.environ["DOTNET_NOLOGO"] = "1"
    if sys.argv[1:] == ["--sources"]:
        check_sources()
        return
    made = content()
    if not sys.argv[1:]:
        FILE.write_bytes(made)
    elif not FILE.is_file() or FILE.read_bytes() != made:
        fail(f"{FILE.name} is out of date; run scripts/notices.py")


if __name__ == "__main__":
    main()
