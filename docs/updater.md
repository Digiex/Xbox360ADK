# Updating an app's own files

An app that updates itself has to replace files it is using: its `default.xex` above all. A console's file system
doesn't let a running program move or replace a file that is open, and an app built as one file
([`Adk360SingleFile`](project-settings.md)) keeps its `default.xex` open for as long as it runs. So the swap has to be
done by something else, after the app has ended.

The kit does it in two parts. `AppUpdater` plans the swap as a job, a list of moves, and does as much of it as it can
while the app runs. What fails there is left to `updater.xex`, a small native program in the app's `updater` folder:
the app ends, the program finishes the job while no file is in use, and starts the app again, now the new version.
On a PC there is no such program and none is needed: Windows lets a running app's files be moved aside.

!!! note "What has been tried"
    All of it runs on a PC, and its tests pass there. On a retail console (2026-12-31, kernel 2.0.17559, hard
    drive) `tests\UpdaterCheck` 1.0.0 updated itself to 2.0.0: the planner was loaded and run through the JIT, its
    runner did 21 of the job's 25 steps in the app, `updater.xex` did the last 4, the program among them, and 2.0.0
    was told the update had finished. 2.0.0 then settled in: 3 steps in the app, 2 by `updater.xex`. Not tried on
    a console: a USB drive, a job that fails, a job cut short.

    Found there, with a host of the kit's 1.4 line: a file renamed into another folder under another name stayed in
    its own folder under the new name, and the rename reported success. The runner looks for that and puts the file
    where it goes. On a console with the runtime of kit 1.4.0 and before, the app itself can
    move nothing into another folder, so every job is handed to `updater.xex` at its first move.

## In an app

Set `Adk360Updater` in the project, and the package gets `updater\updater.xex`:

```xml
<PropertyGroup>
  <Adk360Updater>true</Adk360Updater>
</PropertyGroup>
```

Unpack the new version into a folder inside the app's, then:

```csharp
UpdateRun run = await Task.Run(() => AppUpdater.Apply("_update", p => Show(p.Done, p.Steps)));
if (run.Finished || AppUpdater.HandsOver)
    AppUpdater.Restart();      // the new version, or updater.xex and then the new version
else
    Show(run.Error);           // failed, with nothing to hand it to
```

`Apply` plans the job and does it; the callback comes on the thread `Apply` runs on. `Restart` ends the app, on the UI
thread, as `XboxApp.Restart` does.

When the app starts, ask what became of an update:

```csharp
UpdateStart start = AppUpdater.OnStart();
```

| `start.State` | |
|---|---|
| `None` | Nothing was under way. |
| `Finished` | This is the first start after an update. Told once. |
| `Interrupted` | A job was cut short, by the power say. `AppUpdater.Continue()` goes on with it, then `Restart()`. Found three starts in a row, it becomes `Failed`. |
| `Failed` | A job failed, in the app with nothing to hand it to, or in `updater.xex`. Some files may be the new version's and some the old one's. `start.Log` has what `updater.xex` logged. `Continue()` tries again from the step that failed; `Forget()` drops the job. |

`OnStart` changes nothing of the app's and costs a few file lookups, so it can run before the first frame.

## Settling in

A version can also arrive without the kit's updater: by an older app's own updater, by a helper, or copied by hand.
Its planner never ran then. So each version settles in once, on its first start, however it got there:

```csharp
UpdateRun settle = AppUpdater.Settle(progress);        // null: settled in already
if (settle != null && (!settle.Finished && AppUpdater.HandsOver || AppUpdater.RestartAdvised))
    AppUpdater.Restart();
```

`updater\version` names the version that settled in last, and the file list it came with. When it names the running
one, `Settle` reads that file and returns null; `start.NeedsSettling` says the same without doing anything. Otherwise
it plans a job and does it as an update's job is done:

- Assemblies beside `default.xex` that `files.txt` doesn't have are an older version's, and the host loads every one:
  they go into `bak`. `RestartAdvised` is true then, since they were loaded with the app.
- The version's own steps, from `Settle` in its `UpdatePlanner.cs` (below): data moved to where this version keeps
  it, folders it no longer has removed. `update["from"]` is the version that settled in last, empty when there was
  no `updater\version`. The steps have to bear being done twice: they run after an update of the kit's too.
- Listed files that aren't there are logged.

When every step is done, `updater\version` is written. A step that fails with a file in use is left to `updater.xex`
(`HandsOver`, then `Restart`), and the next start is told `Finished` with `start.Settled`. A start that finds such a job
cut short or failed has `start.Settling`. `Settle` loads the planner
through the JIT the first time: call it once the app is on screen, on a thread of its own.

## The job the kit plans

With no planner, `AppUpdater.DefaultJob` writes the job from the two versions' `files.txt`:

1. `bak` is emptied.
2. Files the old list has and the new one doesn't, and assemblies beside the program that neither lists, go into `bak`.
3. Each file of the new version takes its place, the one there before going into `bak`.
4. `default.xex` is swapped last: until then the app that starts is the old one, whatever stops the job.
5. The folder the new version was unpacked in is removed.

Files neither version lists, the app's settings and data, stay where they are. Assemblies beside the program are
the exception: set `AppUpdater.Keep` to name the ones the app put there itself, copies of plugins say, or they are
taken for an older version's and moved into `bak`. The `updater` folder isn't part of the
job: the new version's `updater.xex` is copied in before the job starts.

## The planner: a version's own reader and runner

Every app with `Adk360Updater` also gets `updater\planner.dll`. The build compiles it from the kit's own source, the
job reader and runner (`UpdateJob.cs`) and a small `UpdatePlanner` class, against .NET alone. It is the *old* version
that loads it, from the new version's folder, and has it plan and run the update: through the JIT on the console,
since no image is compiled for it. So an update to a version is read and done by that version's own code, whatever
kit the version before was built with.

A version that has to do more than the default job, move its data or drop a folder, adds its part as
`UpdatePlanner.cs` beside the project (or `Adk360UpdatePlannerSource`). It is compiled into the same assembly, not
into the app:

```csharp
using System;
using System.Collections.Generic;

public static partial class UpdatePlanner
{
    static partial void Change(IReadOnlyDictionary<string, string> update, ref string job)
    {
        if (Version.Parse(update["from"]) < new Version(2, 0))
            job += "move\tsettings.txt\tData/settings.txt\n";
    }
}
```

The same class can take `Settle`, with the same two arguments, for [settling in](#settling-in):

```csharp
    static partial void Settle(IReadOnlyDictionary<string, string> update, ref string job) =>
        job += "?move\tsettings.txt\tData/settings.txt\nrmtree\tOldCache\n";
```

`update` has `app` (the app's folder), `staged`, `backup`, `from` (the old version), `platform` (`xbox360` or `pc`)
and `job`, the default job's text, which `Change` may add to or replace.

What the old version asks of the assembly, by name and nothing else:

| | |
|---|---|
| `public static string Plan(IReadOnlyDictionary<string, string> update)` | The job as text; null for the default job. |
| `public static string Settle(IReadOnlyDictionary<string, string> update)` | The job that settles the version in, as text; `update` has `app`, `backup`, `from`, `to`, `platform` and `job`. Asked of the running version's own `updater\planner.dll`. |
| `public static string Run(IReadOnlyDictionary<string, string> update, Action<int, int, string> progress)` | Does the job in `update["job"]` from the step `update["done"]` counts to, keeping that count. Null when every step is done, or else what stopped it. |

- **When either fails.** A planner that can't be loaded, throws, or returns a job with a line that's wrong is logged
  and not used: the default job is done. A runner that throws is logged and the old version's own runner goes on from
  the steps counted.
- **It uses nothing of the kit.** The kit's classes it would get are the old version's, already loaded, and a newer
  `Adk360.Platform` can't be loaded over them. That is why the reader and runner are compiled *into* the planner.
  The build warns (ADK1004) when a planner references an assembly that is neither .NET's nor the kit's: the version
  that loads it may not have it.
- **A job of a newer kind.** If a later kit's jobs start with another first line than `adk360-job 1`, the old version
  can't read them and doesn't try: the new version's runner does the job, and what it leaves goes to the new
  version's `updater.xex`, which was copied in first.
- **An assembly of your own** in place of the built one: `Adk360UpdatePlanner`, the path of a DLL with those two
  methods on a public class `UpdatePlanner`.

## Downloading a release

`ReleaseDownloader` is optional: `AppUpdater` takes a new version from any folder, however it got there.

```csharp
var releases = new ReleaseDownloader("me/MyApp", name => name.EndsWith("-Xbox360.zip"));
AppRelease latest = await releases.Latest();
if (latest?.Version > running)
{
    await releases.Download(latest, "/game:/_update.zip", (got, size) => Show(got, size));
    await Task.Run(() => ReleaseDownloader.Unpack("/game:/_update.zip", "/game:/_update"));
    File.Delete("/game:/_update.zip");
}
```

- `Latest()` is the release GitHub marks as latest; `Latest(prereleases: true)` the newest of the last thirty by
  version; `Tagged("v1.2.0")` one by its tag. Each is null when the release has no file the name check fits.
- `Download` writes straight to the drive and checks the size, and the SHA-256 when the release tells it. A file that
  doesn't match isn't kept.
- `Unpack` refuses a zip with a file outside its folder, or a name the console's drive can't hold, before it writes
  anything.
- It names no user and sends no token. GitHub answers some sixty such questions an hour from one address.

## updater.xex

The rest of this page is the program itself and its job format, for an app that writes its own jobs
(`AppUpdater.Apply(UpdateJob)`) or uses the program without the kit's classes.

## Where the files go

```
MyApp\
  default.xex
  ...
  updater\
    updater.xex     the program
    update.job      the steps, written by the app
    update.done     how far a job got, while it runs
    update.last     the last job that finished
    update.failed   a job that failed
    planner.dll     the version's planner, if it has one
    updater.log     what the program did
```

`updater.xex` takes the folder above its own as the app's. It reads `update.job` beside itself, and when every step
is done starts `default.xex` in the app's folder.

## The job

`update.job` is text: the first line `adk360-job 1`, then a step a line, the step's name and its paths separated by
tabs. A path names a file or folder of the app, from the app's folder, with `/` between names. Nothing outside the
app's folder can be named: no drive, no `..`, and a name of at most 42 characters, as the console's drives take.

| Step | |
|---|---|
| `mkdir <folder>` | Makes a folder and the ones above it. Fine when it is there. |
| `move <from> <to>` | Moves a file or a folder, making the folders above `<to>`. Refused when there is something at `<to>`. |
| `replace <from> <to>` | Moves a file over the one at `<to>`. |
| `copy <from> <to>` | Copies a file over the one at `<to>`. |
| `delete <file>` | Fine when there is none. |
| `rmdir <folder>` | An empty folder. Fine when there is none. |
| `rmtree <folder>` | A folder and everything in it. Fine when there is none. |
| `launch <file>` | What to start at the end, in place of `default.xex`. |
| `# ...` | A comment. |

A `?` before a step's name, as in `?rmtree _staging`, has the job go on when that step fails.

```
adk360-job 1
rmtree	bak
move	default.xex	bak/default.xex
move	_new/default.xex	default.xex
move	MyApp.dll	bak/MyApp.dll
move	_new/MyApp.dll	MyApp.dll
?rmtree	_new
```

## What happens when something goes wrong

- **A line that isn't a step, or a path outside the app.** The whole job is read before the first step is taken, and
  a job with such a line isn't started. The app is started as it was.
- **A step fails.** The job stops there. What was done stays done, the rest is left, and the app is started all the
  same. Nothing is put back: order the steps so that the app's own program is replaced last.
- **The power goes.** After each step a byte is written through to `update.done`. Started again, the program skips
  the steps counted there. A move whose file is no longer at `<from>` and is at `<to>` counts as done.

When a job has finished, `update.job` is renamed to `update.last` and `update.done` is deleted. A job that failed or
wasn't started is renamed to `update.failed`, with `update.done` as it was: the app that starts finds no job to hand
over a second time. An `update.job` still there when the app starts is one that was cut short.

## Building it

`tools\Build-Updater.ps1` builds the program in WSL into `runtime\updater`, where a project with `Adk360Updater` takes
it; a release of the kit and `Adk360.Sdk` carry it built. It needs an xsdk whose `rename` and `unlink` take files that
are open elsewhere. `-Test` also builds it for the PC and runs the job tests through it.

## Tests

| | |
|---|---|
| `tests\updater_vectors.py` | 43 jobs, each through `updater.c` built for the PC and through `UpdateJob`: the two have to leave the same files and the same marks. |
| `tests\updater_test.py` | The default job, the planner the kit builds and one made by hand (which throws, returns a bad job or a newer kind of job, has a runner that throws, or is no assembly), what a start is told, a PC app's rules, and the downloader against a stand-in for GitHub that redirects. |
| `tests\UpdaterCheck` | The app both use on a PC. On the console it updates itself: version 1.0.0 with version 2.0.0 unpacked in `_update` beside it. |

## What has been tried

On 2026-12-31, on a retail kernel 2.0.17559, from the hard drive and from a USB drive:

| | |
|---|---|
| A job of every kind of step, ending with the app's `default.xex` swapped through `bak` | Works |
| A job cut short, started again with `update.done` counting one step | Works: that step is skipped |
| A job with an unknown step and a path with `..` | Not started; the app is started |
| Clearing a `bak` folder that has files and folders in it | Works |
| Silverdash360 1.1.0 updated to a later build, 158 steps | Works, from both drives |

A job put aside as `update.failed` has been seen on a console once, by a bug since fixed (a move the app couldn't
finish left a copy at the new name); the app that started said so and ended.

Not tried: the power going during a job on a real console, a drive that fills up during a `copy`, and a memory unit.
