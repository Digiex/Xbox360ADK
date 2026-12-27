# Building on GitHub

GitHub's own machines can build an app and publish its releases, compiled [ahead of time](aot.md), with nothing to set
up: the build downloads the xenia-edge it compiles on. It's free for public repositories.

An app made with `dotnet new xbox360app` from 1.3.0 on has both workflows:

| File | When it runs | What it makes |
|---|---|---|
| `.github/workflows/build.yml` | On every push to `main` (or `master`), on pull requests, and by hand | The app's package, to download from the run's page |
| `.github/workflows/release.yml` | When a tag such as `v1.0.0` is pushed | A GitHub release, in the form [the Silverdash360 store](store.md#the-release-workflow) takes |

## Adding it to an app

For an app that has no workflow, save this as `.github/workflows/build.yml` in its repository. The project is expected
at the repository's root; with it elsewhere, give its path after `dotnet publish`.

```yaml
# Builds the app on every push to main, compiled ahead of time: the run's page has the package to download, its files as
# they go on the console. The kit's docs: https://digiex.github.io/Xbox360ADK/github-actions/
name: Build

on:
  push:
    branches: [main, master]
  pull_request:
  workflow_dispatch:

permissions:
  contents: read

jobs:
  build:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.0.x'
      # The xenia-edge the build downloads to compile on, and the images it has compiled, kept for the next builds and
      # for release.yml's: a new cache is made when a project file changes, as when it takes a new version of the kit.
      - uses: actions/cache@v4
        with:
          path: ~/.local/share/Adk360
          key: adk360-${{ runner.os }}-${{ hashFiles('**/*.csproj') }}
      - name: Xvfb, the display xenia-edge needs
        run: which xvfb-run || (sudo apt-get update && sudo apt-get install -y xvfb)
      - name: Build the package
        run: dotnet publish -c Release -p:Adk360Aot=true -o "$RUNNER_TEMP/package"
      - uses: actions/upload-artifact@v4
        with:
          name: ${{ github.event.repository.name }}
          path: ${{ runner.temp }}/package
```

What an AOT build needs in a workflow you already have:

1. the kit at 1.3.0 or later in the project file, `<Project Sdk="Adk360.Sdk/1.3.0">`;
2. `-p:Adk360Aot=true` on `dotnet publish` (versions after 1.3.1 compile a Release build ahead of time without it);
3. an x64 Ubuntu (or Windows) runner, with Xvfb on Ubuntu: xenia-edge wants a display, even with nothing drawn;
4. the `actions/cache` step, which isn't required but saves minutes on every build.

`-p:Adk360Store=true` makes a release's files as well ([The Silverdash360 store](store.md)).

## What's kept between builds

GitHub's machines start empty every time. The cache step keeps the kit's folder, `~/.local/share/Adk360`, from one
build to the next. It has:

- the xenia-edge the build downloaded, so it isn't downloaded again;
- the compiled images. Those of .NET, Avalonia and the kit stay the same until the app takes a new version of the kit,
  so only the app's own code is compiled again.

On GitHub's Ubuntu runner on 2026-12-27, publishing the HelloApp sample took 3 min 40 s with no cache, and 46 s with
one (63 MB) and the app unchanged. The app's own image, which a change to its code compiles again, takes another 10 to
15 s.

- The cache's key is the project files, so a change to one (a new kit version, a package added) makes a new cache.
- GitHub lets a tag's build read the caches of the default branch, but not another tag's. So the release workflow finds
  one only if `build.yml` has made it: push to `main` first, then the tag.
- GitHub deletes a cache nobody has used for 7 days. The next build then downloads and compiles everything again.

On your own PC nothing needs setting up for this: the same folder is in your user profile
([Where files are written](nuget.md#where-files-are-written)), and every app's builds share it.
