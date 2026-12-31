# Updating an app's own files

An app that updates itself has to replace files it is using: its `default.xex` above all. A console's file system
doesn't let a running program move or replace a file that is open, and an app built as one file
([`Adk360SingleFile`](project-settings.md)) keeps its `default.xex` open for as long as it runs. So the swap has to be
done by something else, after the app has ended.

That something is `updater.xex`, a small native program in the kit's source, `native/updater`. The app unpacks its new
version into a folder of its own, writes down what to do with the files as a job, and starts `updater.xex`. The app
ends, the program does the job while no file is in use, and starts the app again, now the new version.

!!! note "What is there, and what isn't yet"
    The program and its job format are there, and tried on a console. The rest is planned and not built: a project
    setting that puts `updater.xex` into an app's package, a managed class that writes and runs a job (on a PC too)
    and reports progress, and a downloader for a GitHub release. Until then an app builds `updater.xex` from the
    kit's source, ships it, and writes the job itself, as the example below does.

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
  same. Nothing is put back: order the steps so that the app's own program is replaced last, and have the app look
  at `updater\updater.log` or at its own files when it starts.
- **The power goes.** After each step a byte is written through to `update.done`. Started again, the program skips
  the steps counted there. A move whose file is no longer at `<from>` and is at `<to>` counts as done.

When a job has finished, `update.job` is renamed to `update.last` and `update.done` is deleted. An `update.job` that
is still there when the app starts is a job that did not finish.

## Using it from an app

Build the program in WSL, with an xsdk checkout whose `rename` and `unlink` take files that are open elsewhere:

```sh
make -C native/updater XSDK=$HOME/xsdk OUT=$HOME/build/adk-updater
```

Ship `updater.xex` with the app, and once the new version is unpacked:

```csharp
string app = "/game:";     // the app's folder, as the kit's file calls name it
Directory.CreateDirectory(Path.Combine(app, "updater"));
File.Copy(Path.Combine(app, "Assets", "updater.xex"), Path.Combine(app, "updater", "updater.xex"), true);
File.Delete(Path.Combine(app, "updater", "update.done"));
File.WriteAllText(Path.Combine(app, "updater", "update.job"), string.Join("\n", steps) + "\n");
XboxApp.Launch(Path.Combine(app, "updater", "updater.xex"));
```

Write the job last: with it there, the program has everything it needs. `XboxApp.Launch` ends the app.

The screen is blank while the program works.

## What has been tried

On 2026-12-31, on a retail kernel 2.0.17559, from the hard drive and from a USB drive:

| | |
|---|---|
| A job of every kind of step, ending with the app's `default.xex` swapped through `bak` | Works |
| A job cut short, started again with `update.done` counting one step | Works: that step is skipped |
| A job with an unknown step and a path with `..` | Not started; the app is started |
| Clearing a `bak` folder that has files and folders in it | Works |
| Silverdash360 1.1.0 updated to a later build, 158 steps | Works, from both drives |

Not tried: the power going during a job on a real console, a drive that fills up during a `copy`, and a memory unit.
