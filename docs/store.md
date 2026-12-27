# The Silverdash360 store

[Silverdash360](https://github.com/Digiex/Silverdash360)'s store lists apps from their developers' GitHub releases,
with nobody approving them: a developer registers the app's repository once, and every release after that is checked
and listed by itself. What a release carries is in the store's
[FORMAT.md](https://github.com/Digiex/Silverdash360-Store/blob/main/FORMAT.md); this page is how the kit makes one.

An app made with `dotnet new xbox360app` ([NuGet packages](nuget.md)) has all it needs:

| File | What it is |
|---|---|
| `silverdash-app.json` | The store's manifest: the app's name, category and summary, and what else the store shows |
| `.github/workflows/release.yml` | The release workflow: pushing a tag builds the app and publishes its release |

(Its other workflow, `build.yml`, builds every push to `main`: [Building on GitHub](github-actions.md).)

## The manifest

`silverdash-app.json` beside the project says what the store shows. The template's:

```json
{
  "name": "MyApp",
  "category": "apps",
  "summary": "An app for the Xbox 360, made with the Xbox 360 Homebrew App Development Kit."
}
```

- `category` is `apps` or `games`.
- Add any of FORMAT.md's optional fields: `description`, `needs`, `license`, `homepage`, `maintainers` and
  `minSilverdash`.
- `icon` and `screenshots` name files by their paths from the manifest's folder, such as `"icon": "Assets/icon.png"`:
  the icon is a square PNG of 64 to 512 pixels.
- Leave out `version`, `format`, `package` and `launch`: the build fills them in. Leave out `platform` too: an `xex`
  runs on the Xbox 360 (`xbox360`), which the store takes as given.

## Making the release's assets

```powershell
dotnet publish -c Release -p:Adk360Store=true -p:Version=1.0.0
```

publishes the app as usual, then writes `bin\Release\store`:

- `<name>-<version>.zip`: the package, its files at the zip's root, as Silverdash installs them in `Apps\<folder>`
- `silverdash-app.json`: the manifest, with the version (the project's `Version`), `format` (`xex`), `launch`
  (`default.xex`) and `package` filled in
- the icon and screenshots, named by their file names

The build stops with the problems it found, rather than making a release the store would refuse: the fields' lengths
and values, file names the console's drives don't take, a package over 1 GB, a picture of the wrong kind or size.
`Adk360StoreManifest` and `Adk360StoreDir` change where the manifest is read from and the assets go; the store folder
must be new, empty, or a previous release's. `adk360 store <package> <out folder> --manifest <silverdash-app.json>
[--version <version>]` does the same for a package made another way.

With `-p:Adk360Aot=true` the assets are made after the package is compiled ahead of time, from the compiled package.
The template's release workflow does this, on a xenia-edge the build downloads
([Building on GitHub](github-actions.md)).

## The release workflow

With the app's repository on GitHub, a release is a tag:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

The template's `.github/workflows/release.yml` then, on GitHub's Ubuntu runner:

1. publishes the app, compiled ahead of time so it starts and runs faster, with `-p:Adk360Aot=true`,
   `-p:Adk360Store=true` and the tag's version (`v1.0.0` is `1.0.0`);
2. attests the zip with [`actions/attest-build-provenance`](https://github.com/actions/attest-build-provenance), so
   the store shows the app as built from source;
3. creates the tag's release as a draft with the assets, then publishes it, so the store never reads a release that's
   missing some.

The workflow needs the repository's Actions to be able to write, which they are by default for a repository of your
own. Attestations need the repository to be public (or on GitHub Enterprise Cloud).

## Listing the app

Once the first release is out, register the repository with the store's "Add my app" issue
([the store's README](https://github.com/Digiex/Silverdash360-Store#listing-your-app)). New releases are listed
within half an hour after that.

The store lets the repository's owner register it, whoever published its latest release, or an account its manifest
names in `maintainers`. The workflow's releases are published by `github-actions[bot]`, so for an organisation's
repository, list in `maintainers` the GitHub accounts that may register it or take it off the store:

```json
"maintainers": ["your-login"]
```

Plugins and shells for Silverdash aren't built with the kit: they build against Silverdash's own assemblies, as its
`PLUGINS.md` says.
