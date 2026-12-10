"""Writes the website's API reference from the libraries' documentation comments.

    dotnet tool restore
    python tools/api_reference.py

DocFX (a local dotnet tool, dotnet-tools.json) reads the three
libraries (tools/docfx.json) into YAML under obj/api; this turns that into one
page per namespace, docs/reference/<Namespace>.md, and docs/reference/index.md.
The pages are made, not kept: docs/reference/ is in .gitignore, and the docs
workflow runs this before mkdocs. A run with --no-docfx reuses obj/api.
"""
import collections
import glob
import html
import os
import re
import subprocess
import sys
import urllib.parse

import yaml

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
YML = os.path.join(ROOT, "obj", "api")
OUT = os.path.join(ROOT, "docs", "reference")
REPO = "https://github.com/Digiex/Xbox360ADK"
LIBRARIES = ["Adk360.Platform", "Adk360.Controls", "Adk360.NativeImages"]

KINDS = [("Constructor", "Constructors"), ("Property", "Properties"), ("Method", "Methods"),
         ("Event", "Events"), ("Field", "Fields"), ("Operator", "Operators")]
TYPE_KINDS = {"Class": "class", "Struct": "struct", "Interface": "interface", "Enum": "enum", "Delegate": "delegate"}


def run_docfx():
    for old in glob.glob(os.path.join(YML, "*.yml")):
        os.remove(old)
    # A real build first: Adk360.Platform compiles against Avalonia's internals through a build step that DocFX's
    # own build of the projects leaves out.
    for library in LIBRARIES:
        subprocess.run(["dotnet", "build", os.path.join(ROOT, "library", library, library + ".csproj"),
                        "-c", "Release", "-nologo", "-v:q"], check=True, cwd=ROOT)
    subprocess.run(["dotnet", "tool", "run", "docfx", "metadata", os.path.join(ROOT, "tools", "docfx.json")],
                   check=True, cwd=ROOT)


def load():
    items, refs = {}, {}
    for path in glob.glob(os.path.join(YML, "*.yml")):
        if os.path.basename(path) == "toc.yml":
            continue
        with open(path, encoding="utf-8") as f:
            doc = yaml.safe_load(f)
        for item in doc.get("items", []):
            items[item["uid"]] = item
        for ref in doc.get("references", []):
            refs.setdefault(ref["uid"], ref)
    return items, refs


def anchor(item):
    return re.sub(r"[^a-z0-9]+", "-", item["name"].lower()).strip("-")


class Linker:
    def __init__(self, items, refs):
        self.items, self.refs = items, refs

    def page_of(self, uid):
        """Our page and anchor for a type or member, or None."""
        item = self.items.get(uid)
        while item is not None and item["type"] not in TYPE_KINDS:
            item = self.items.get(item.get("parent"))
        if item is None:
            return None
        return "%s.md#%s" % (item["namespace"], anchor(item))

    def label(self, uid):
        item = self.items.get(uid) or self.refs.get(uid) or {}
        name = item.get("nameWithType") or item.get("name") or re.sub(r"\(.*", "", uid).rsplit(".", 1)[-1]
        return re.sub(r"\(.*\)$", "", name)

    def link(self, uid, label=None, here=None):
        label = label or self.label(uid)
        target = self.page_of(uid)
        if target:
            if here and target.startswith(here + ".md#"):
                target = target[len(here) + 3:]
            return "[`%s`](%s)" % (label, target)
        href = (self.refs.get(uid) or {}).get("href")
        if href and href.startswith("http"):
            return "[`%s`](%s)" % (label, href)
        return "`%s`" % label

    def text(self, s, here):
        """DocFX's HTML-flavoured Markdown for a summary or remarks, as plain Markdown."""
        if not s:
            return ""
        s = re.sub(r'<xref href="([^"]+)"[^>]*>(.*?)</xref>',
                   lambda m: self.link(urllib.parse.unquote(html.unescape(m.group(1))).split("?")[0], m.group(2) or None, here), s)
        # Code examples are kept aside while lines are joined below, and put back as fenced blocks.
        blocks = []

        def keep(m):
            blocks.append(html.unescape(m.group(1)).strip("\n"))
            return "\n\n\x00%d\x00\n\n" % (len(blocks) - 1)
        s = re.sub(r"<pre><code[^>]*>(.*?)</code></pre>", keep, s, flags=re.S)
        s = re.sub(r"<code[^>]*>(.*?)</code>", lambda m: "`%s`" % html.unescape(m.group(1)), s)
        s = re.sub(r"<a href=\"([^\"]+)\">(.*?)</a>", r"[\2](\1)", s)
        s = re.sub(r"</?p>", "\n\n", s)
        s = re.sub(r"<li>", "\n- ", s)
        s = re.sub(r"</?(ul|ol|li)>", "\n", s)
        s = re.sub(r"<(paramref|typeparamref) name=\"([^\"]+)\"\s*/?>(</\1>)?", r"`\2`", s)
        # A source line break is a space; a blank line stays a paragraph break.
        s = re.sub(r"[ \t]*\n[ \t]*", "\n", s)
        s = re.sub(r"(?<!\n)\n(?!\n|- |```)", " ", s)
        s = re.sub(r"\n{3,}", "\n\n", s).strip()
        return re.sub(r"\x00(\d+)\x00", lambda m: "```csharp\n%s\n```" % blocks[int(m.group(1))], s)

    def cell(self, s, here):
        # A table cell is one line: a code example in it becomes inline code.
        text = re.sub(r"```csharp\n(.*?)\n```", lambda m: "`%s`" % re.sub(r"\s+", " ", m.group(1)), self.text(s, here), flags=re.S)
        return text.replace("\n\n", "<br>").replace("\n", " ").replace("|", "\\|")


def signature(item):
    content = item.get("syntax", {}).get("content", "")
    return content.replace("|", "\\|")


def source_link(item):
    src = item.get("source") or {}
    remote = src.get("remote") or {}
    if not remote.get("path"):
        return ""
    return "%s/blob/main/%s#L%d" % (REPO, remote["path"].replace("\\", "/"), src.get("startLine", 0) + 1)


def main():
    if "--no-docfx" not in sys.argv:
        run_docfx()
    items, refs = load()
    if not items:
        sys.exit("no DocFX output in %s" % YML)
    linker = Linker(items, refs)
    types = [i for i in items.values() if i["type"] in TYPE_KINDS]
    by_ns = collections.defaultdict(list)
    for t in types:
        by_ns[t["namespace"]].append(t)

    os.makedirs(OUT, exist_ok=True)
    for old in glob.glob(os.path.join(OUT, "*.md")):
        os.remove(old)

    index = ["# API reference", "",
             "The kit's own API: `Adk360.Platform` (the console's platform for Avalonia, the controller, the Guide, "
             "sound and media), `Adk360.Controls` (controls in the console's look) and `Adk360.NativeImages` "
             "(ahead-of-time images), from the libraries' documentation comments. Avalonia and .NET are documented "
             "by [Avalonia](https://docs.avaloniaui.net/) and [Microsoft](https://learn.microsoft.com/dotnet/api/).",
             "", "| Namespace | Types | Packages |", "|---|---|---|"]
    for ns in sorted(by_ns):
        ts = sorted(by_ns[ns], key=lambda t: t["name"].lower())
        packages = sorted({a for t in ts for a in t.get("assemblies", [])})
        index.append("| [%s](%s.md) | %d | %s |" % (ns, ns, len(ts), ", ".join("`%s`" % p for p in packages)))

        page = ["# %s" % ns, "", "| Type | Summary |", "|---|---|"]
        for t in ts:
            page.append("| [`%s`](#%s) | %s |" % (t["name"], anchor(t), linker.cell(t.get("summary"), ns)))
        for t in ts:
            page += ["", "## %s { #%s }" % (t["name"], anchor(t)), ""]
            facts = ["%s in the package `%s`" % (TYPE_KINDS[t["type"]].capitalize(), ", ".join(t.get("assemblies", [])))]
            bases = [b for b in t.get("inheritance", []) if b != "System.Object"]
            if bases and t["type"] == "Class":
                facts.append("inherits " + linker.link(bases[-1], here=ns))
            src = source_link(t)
            if src:
                facts.append("[source](%s)" % src)
            page += ["```csharp", t.get("syntax", {}).get("content", ""), "```", "", " · ".join(facts), ""]
            page.append(linker.text(t.get("summary"), ns))
            if t.get("remarks"):
                page += ["", linker.text(t["remarks"], ns)]
            members = [items[c] for c in t.get("children", []) if c in items]
            for kind, title in KINDS:
                group = [m for m in members if m["type"] == kind]
                if not group:
                    continue
                if t["type"] == "Enum":
                    title = "Values"
                    rows = [("`%s`" % m["name"], linker.cell(m.get("summary"), ns)) for m in group]
                else:
                    group.sort(key=lambda m: m["name"].lower())
                    rows = []
                    for m in group:
                        summary = m.get("summary") or ""
                        if m.get("remarks"):
                            summary += "\n\n" + m["remarks"]
                        rows.append(("`%s`" % signature(m), linker.cell(summary, ns)))
                page += ["", "**%s**" % title, "", "| %s | Summary |" % ("Value" if t["type"] == "Enum" else "Member"), "|---|---|"]
                page += ["| %s | %s |" % r for r in rows]
        with open(os.path.join(OUT, ns + ".md"), "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(page) + "\n")
    with open(os.path.join(OUT, "index.md"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(index) + "\n")
    print("API reference: %d namespaces, %d types in %s" % (len(by_ns), len(types), OUT))


if __name__ == "__main__":
    main()
