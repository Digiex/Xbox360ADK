"""Sets the kit's version wherever the docs and examples name it.

    python tools/set_version.py 1.0.2

The version is mkdocs.yml's extra.release; this replaces it, and the places that
name it, with the new one: the project files' Adk360.Sdk/<version>, the release
zip's name and download URL, the exact-version reference [<version>] and
New-Release.ps1's -Version examples. Only those patterns are touched, so a
licence's version or a note about an earlier release stays as it is.
tools/New-Release.ps1 stops when its -Version isn't mkdocs.yml's release.
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FILES = ["mkdocs.yml", "README.md", "pack/README.md", "msbuild/Adk360.targets", "tools/New-Release.ps1",
         "docs/getting-started.md", "docs/nuget.md", "docs/building-from-source.md", "docs/index.md"]
PATTERNS = [r"(Adk360\.Sdk/){v}\b", r"(releases/download/v){v}\b", r"(Xbox360ADK-(?:runtime-)?){v}\b",
            r"(`\[){v}(\]`)", r"(-Version ){v}\b", r"(set_version\.py ){v}\b", r"(^\s*release: ){v}\b"]


def current():
    with open(os.path.join(ROOT, "mkdocs.yml"), encoding="utf-8") as f:
        return re.search(r"^\s*release:\s*(\S+)", f.read(), re.M).group(1)


def main():
    if len(sys.argv) != 2 or not re.fullmatch(r"\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?", sys.argv[1]):
        sys.exit("usage: python tools/set_version.py <version>, such as 1.0.2")
    new, old = sys.argv[1], current()
    if new == old:
        print("the version is %s already" % old)
        return
    changed = 0
    for name in FILES:
        path = os.path.join(ROOT, name)
        with open(path, encoding="utf-8", newline="") as f:
            text = f.read()
        count = 0
        for pattern in PATTERNS:
            regex = re.compile(pattern.format(v=re.escape(old)), re.M)
            text, n = regex.subn(lambda m: m.group(1) + new + (m.group(2) if m.lastindex > 1 else ""), text)
            count += n
        if count:
            with open(path, "w", encoding="utf-8", newline="") as f:
                f.write(text)
            print("%-30s %d" % (name, count))
            changed += count
    print("%s -> %s: %d places; commit them before tools/New-Release.ps1 -Version %s" % (old, new, changed, new))


if __name__ == "__main__":
    main()
