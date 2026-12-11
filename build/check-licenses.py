#!/usr/bin/env python3
"""Fails when a NuGet dependency (direct or transitive) is under GPL or AGPL.

Reads `dotnet list package --include-transitive --format json` and the license element of each
package's .nuspec in the NuGet cache. Usage: python3 build/check-licenses.py PolarionMcp.slnx
"""
import json, os, re, subprocess, sys

sln = sys.argv[1] if len(sys.argv) > 1 else "PolarionMcp.slnx"
out = subprocess.run(["dotnet", "list", sln, "package", "--include-transitive", "--format", "json"],
                     check=True, capture_output=True, text=True).stdout
data = json.loads(out)
cache = os.environ.get("NUGET_PACKAGES") or os.path.expanduser("~/.nuget/packages")

packages = set()
for project in data.get("projects", []):
    for fw in project.get("frameworks", []):
        for key in ("topLevelPackages", "transitivePackages"):
            for p in fw.get(key, []):
                packages.add((p["id"], p.get("resolvedVersion") or p.get("requestedVersion")))

bad, unknown = [], []
for pid, ver in sorted(packages):
    nuspec = os.path.join(cache, pid.lower(), ver.lower(), pid.lower() + ".nuspec")
    try:
        text = open(nuspec, encoding="utf-8").read()
    except OSError:
        unknown.append(f"{pid} {ver}")
        continue
    m = re.search(r"<license[^>]*>([^<]+)</license>", text)
    lic = m.group(1).strip() if m else (re.search(r"<licenseUrl>([^<]+)</licenseUrl>", text) or [None, "?"])[1]
    print(f"{pid} {ver}: {lic}")
    if re.search(r"\bA?GPL", lic, re.IGNORECASE) and "LGPL" not in lic.upper():
        bad.append(f"{pid} {ver}: {lic}")

if unknown:
    print("Not in the NuGet cache (run dotnet restore first): " + ", ".join(unknown))
if bad:
    print("GPL/AGPL dependencies are not allowed:\n  " + "\n  ".join(bad))
    sys.exit(1)
print(f"{len(packages)} packages checked, no GPL/AGPL.")
