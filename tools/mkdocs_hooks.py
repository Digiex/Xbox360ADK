"""MkDocs hook for the documentation site (mkdocs.yml).

The docs link to samples, tools and other files outside docs/ with relative
paths, which work when reading them on GitHub. The site only contains docs/,
so this rewrites those links to the files on GitHub.

The licence pages are LICENSE.md and THIRD-PARTY-NOTICES.md at the root,
added to the site as they are, so there's one copy of each.

The docs write the kit's version as VERSION (Adk360.Sdk/VERSION, the release
zip's URL), so no file in the repository names it; the site has the latest
release's in its place: the newest v<version> tag behind the commit built
(the docs workflow runs again when a release is published). The home page's
button reads it as config.extra.release.
"""
import os
import posixpath
import re
import subprocess

from mkdocs.structure.files import File

REPO = "https://github.com/Digiex/Xbox360ADK"
BRANCH = "main"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# A page made from a file at the root: its path on the site, the file, and
# the heading it gets if the file has none of its own at the top.
ROOT_PAGES = {
    "license.md": ("LICENSE.md", "Licence"),
    "third-party.md": ("THIRD-PARTY-NOTICES.md", None),
}

# [text](target) and [text](target#anchor), but not images or absolute URLs.
LINK = re.compile(r"(?<!!)\[([^\]]*)\]\(([^)\s#]+)(#[^)\s]*)?\)")


VERSION = re.compile(r"(?<![A-Z0-9_])VERSION(?![A-Za-z0-9_])")


def latest_release():
    """The newest release tag behind HEAD, without its v; None outside a clone or before the first."""
    try:
        tag = subprocess.run(["git", "describe", "--tags", "--match", "v[0-9]*", "--abbrev=0"], cwd=ROOT,
                             capture_output=True, text=True, check=True).stdout.strip()
    except (OSError, subprocess.CalledProcessError):
        return None
    return tag[1:] if tag else None


def on_config(config):
    config.extra["release"] = latest_release() or "0.0.0"
    return config


def on_files(files, config):
    for uri, (source, heading) in ROOT_PAGES.items():
        with open(os.path.join(ROOT, source), encoding="utf-8") as f:
            text = f.read()
        if heading:
            text = "# %s\n\n%s" % (heading, text)
        files.append(File.generated(config, uri, content=text))
    return files


LIST_ITEM = re.compile(r"^(\d+\.|[-*+]) ")


def github_lists(markdown):
    """Lists as GitHub reads them, for Python-Markdown: a list straight after
    a paragraph's line (no blank line between) is a list, and an item nested
    by two spaces is nested. Code blocks are left as they are."""
    out, fence, in_list = [], False, False
    for line in markdown.split("\n"):
        stripped = line.lstrip(" ")
        indent = len(line) - len(stripped)
        if stripped.startswith("```"):
            fence = not fence
        if fence or stripped.startswith("```"):
            out.append(line)
            continue
        if not stripped:
            out.append(line)
            continue
        if indent == 0:
            if LIST_ITEM.match(line):
                prev = out[-1] if out else ""
                if prev.strip() and not in_list and not prev.startswith("|"):
                    out.append("")
                in_list = True
            elif not out or not out[-1].strip() or line.startswith("#"):
                in_list = False
        elif in_list and indent < 4:
            line = " " * (indent * 2) + stripped
        out.append(line)
    return "\n".join(out)


def on_page_markdown(markdown, page, config, files):
    markdown = VERSION.sub(config.extra["release"], github_lists(markdown))
    src = page.file.src_uri
    if src in ROOT_PAGES:
        # "Edit on GitHub" edits the file at the root.
        page.edit_url = "%s/edit/%s/%s" % (REPO, BRANCH, ROOT_PAGES[src][0])
    # Where the page's file is in the repository, for its relative links.
    page_dir = "" if src in ROOT_PAGES else posixpath.dirname("docs/" + src)

    def rewrite(match):
        text, target, anchor = match.group(1), match.group(2), match.group(3) or ""
        if re.match(r"^[a-z]+:", target) or target.startswith("/"):
            return match.group(0)
        path = posixpath.normpath(posixpath.join(page_dir, target))
        if src in ROOT_PAGES and path.startswith("docs/"):
            # A root page sits at the site's top, beside the docs' pages.
            return "[%s](%s%s)" % (text, path[len("docs/"):], anchor)
        if path.startswith("docs/") or path.startswith(".."):
            return match.group(0)
        kind = "tree" if os.path.isdir(os.path.join(ROOT, path)) else "blob"
        return "[%s](%s/%s/%s/%s%s)" % (text, REPO, kind, BRANCH, path, anchor)

    return LINK.sub(rewrite, markdown)
