"""Collect notices from the installed runtime's dependency distributions."""
import importlib.metadata as metadata
import json
import shutil
from pathlib import Path

try:
    from packaging.requirements import Requirement
except ImportError:
    from pip._vendor.packaging.requirements import Requirement

ROOT = Path(__file__).resolve().parent
output = ROOT / "dist" / "WeChat-SID-Tool-windows-x64" / "licenses"
output.mkdir(parents=True, exist_ok=True)
pending = ["mitmproxy"]
seen = set()
manifest = []
while pending:
    name = pending.pop()
    distribution = metadata.distribution(name)
    normalized = distribution.metadata["Name"].lower().replace("_", "-")
    if normalized in seen:
        continue
    seen.add(normalized)
    for raw in distribution.requires or []:
        requirement = Requirement(raw)
        if requirement.marker is None or requirement.marker.evaluate():
            pending.append(requirement.name)
    target = output / (normalized + "-" + distribution.version)
    target.mkdir(exist_ok=True)
    copied = []
    for file in distribution.files or []:
        if any(word in Path(str(file)).name.lower() for word in ("license", "copying", "notice", "authors")):
            source = Path(distribution.locate_file(file))
            if source.is_file() and source.stat().st_size < 2_000_000:
                destination = target / str(file).replace("/", "_").replace("\\", "_")
                shutil.copyfile(source, destination)
                copied.append(destination.name)
    (target / "package-metadata.txt").write_text(distribution.read_text("METADATA") or "", encoding="utf-8")
    manifest.append({"name": distribution.metadata["Name"], "version": distribution.version, "license": distribution.metadata.get("License-Expression") or distribution.metadata.get("License"), "copied_notices": copied})
(output / "dependency-notices.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
shutil.copyfile(ROOT / "LICENSE", output.parent / "LICENSE.txt")
(output / "README.txt").write_text(
    "The bundled mitmdump is the unmodified official Windows binary from mitmproxy 12.3.1.\n"
    "Its MIT license is in MITMPROXY-LICENSE.txt. Additional dependency notices are copied\n"
    "from the same-version installed Python distribution and its dependency metadata.\n"
    "The local distribution versions are recorded in dependency-notices.json; frozen\n"
    "runtime dependency patch versions may differ.\n"
    "Upstream source and corresponding releases: https://github.com/mitmproxy/mitmproxy/tree/v12.3.1\n"
    "Official binary source: https://downloads.mitmproxy.org/12.3.1/mitmproxy-12.3.1-windows-x86_64.zip\n",
    encoding="utf-8",
)
print(json.dumps({"dependency_distributions": len(manifest), "notice_files": sum(len(item["copied_notices"]) for item in manifest)}, indent=2))
