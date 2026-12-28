# Files and drives

.NET's `System.IO` works as it does anywhere. The app's own folder, the one `default.xex` is in, is
`AppContext.BaseDirectory`, which is also the current folder:

```csharp
static readonly string SettingsFile = Path.Combine(AppContext.BaseDirectory, "data", "settings.txt");

static void Save(string text)
{
    Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
    string next = SettingsFile + ".new";
    File.WriteAllText(next, text);
    File.Move(next, SettingsFile, overwrite: true);     // so a power cut midway leaves the old file whole
}

static string Load() => File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile) : "";
```

The folder can be written when the app runs from the hard drive or a USB stick, not from a disc. An app that updates itself, or that
a user copies over, keeps what's in `data`, as the package has no such folder. [StorageApp](samples.md#storageapp) is a small app that
keeps files this way.

An app made to run from a USB stick starts sooner with its ahead-of-time images compressed
(`<Adk360AotCompress>true</Adk360AotCompress>`, [Project settings](project-settings.md)): there's a quarter as much
of them to read. From the hard drive it starts later that way, so it's off unless set.

## Paths

| Path | Is |
|---|---|
| `/game:/` | the app's folder (`AppContext.BaseDirectory`) |
| `/hdd:/` | the hard drive |
| `/usb:/` or `/usb0:/`, `/usb1:/`, `/usb2:/` | USB drives, in the order the console found them |
| `/mu0:/`, `/mu1:/` | memory units |
| `/dvd:/` | the disc |

The slash in front may be left out (`usb:/Videos`), and is there in the paths .NET gives back. `\` works in place of `/`.

```csharp
foreach (string drive in new[] { "/hdd:/", "/usb0:/", "/usb1:/", "/usb2:/" })
    if (Directory.Exists(drive))
        foreach (string file in Directory.EnumerateFiles(drive, "*.mp3"))
            Console.WriteLine(file);
```

- **Which drives there are:** ask each with `Directory.Exists`, as above. `DriveInfo.GetDrives()` finds none.
- **Free space:** `new DriveInfo("/game:/").AvailableFreeSpace`.
- **In xenia** there's only `game:`: the others don't exist.
- **Names** can have up to 42 characters on the console's drives; the build shortens the package's own where it can
  ([Build it](getting-started.md#2-build-it)). Xenia takes longer ones, so a name that's too long shows on the console only.
- **`Path.GetTempPath()`** is `tmp` in the app's folder. `Environment.GetFolderPath` gives nothing for a user's folders: keep the
  app's files beside it.
- **Large files and folders** are better read in `Task.Run`, off the UI thread: a read there holds up the frames.

These were read in xenia on 2026-12-27, but for the drives it hasn't got, whose names are xsdk's (`src/path.c`).
