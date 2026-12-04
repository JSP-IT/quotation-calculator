#!/usr/bin/env python3
"""Fails if a NuGet package shipped with the application has a license outside the allow-list.

Reads the restore output (obj/project.assets.json) of the web project, so run `dotnet restore` first.
Test-only packages are not shipped and are not checked.
"""
import json
import pathlib
import re
import sys

ALLOWED = {"MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "MS-PL", "Zlib", "ISC", "PostgreSQL", "Unlicense", "0BSD"}
# Packages that predate license expressions and point to the MIT-licensed .NET runtime.
KNOWN_URLS = {"https://github.com/dotnet/corefx/blob/master/LICENSE.TXT": "MIT", "https://dot.net/": "MIT"}

root = pathlib.Path(__file__).resolve().parent.parent
assets = json.loads((root / "src/QuotationCalculator.Web/obj/project.assets.json").read_text(encoding="utf-8"))
folders = [pathlib.Path(p) for p in assets["packageFolders"]]

problems, report = [], []
for name, info in sorted(assets["libraries"].items()):
    if info.get("type") != "package":
        continue
    package, version = name.split("/")
    nuspec = next((f / info["path"] / f"{package.lower()}.nuspec" for f in folders if (f / info["path"] / f"{package.lower()}.nuspec").exists()), None)
    text = nuspec.read_text(encoding="utf-8") if nuspec else ""
    expression = re.search(r'<license type="expression">([^<]+)</license>', text)
    url = re.search(r"<licenseUrl>([^<]+)</licenseUrl>", text)
    license_ = expression.group(1).strip() if expression else KNOWN_URLS.get(url.group(1).strip() if url else "", "UNKNOWN")
    parts = {p.strip("() ") for p in re.split(r"\s+(?:OR|AND)\s+", license_)}
    ok = bool(parts & ALLOWED) if " OR " in license_ else parts <= ALLOWED
    report.append(f"{'ok ' if ok else 'BAD'} {package} {version}: {license_}")
    if not ok:
        problems.append(f"{package} {version}: {license_}")

print("\n".join(report))
if problems:
    print("\nLicenses outside the allow-list:\n  " + "\n  ".join(problems), file=sys.stderr)
    sys.exit(1)
print(f"\n{len(report)} packages checked, all licenses allowed.")
