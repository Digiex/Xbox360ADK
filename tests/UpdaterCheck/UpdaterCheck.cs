// The kit's updater, tried two ways.
//
// On a PC, with arguments, it does one thing in a folder a test made and says in lines of "key: value" how it went
// (tests\updater_vectors.py, tests\updater_test.py):
//   job <app>                             goes on with the job in <app>\updater, as AppUpdater.Continue
//   apply <app> <staged> [from]           plans and does the update to the version in <app>\<staged>
//   plan <app> <staged> [from]            prints the job it would do
//   start <app> [version]                 AppUpdater.OnStart
//   settle <app> [version]                AppUpdater.Settle
//   fetch <api> <repository> <suffix> <zip> <folder> [tag]    finds, downloads and unpacks a release
// "desktop" before a command runs it as an app on a PC does (XboxApp.IsDesktop); without it, by the console's rules.
//
// On the console, with none, it is an app that updates itself. Version 1.0.0 finds version 2.0.0 unpacked in _update
// beside it (the test puts it there), puts it in place and starts again; version 2.0.0 says that it was started by an
// update, and ends. The log has a line "UpdaterCheck: PASS ..." or "UpdaterCheck: FAIL ..." for each thing checked.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

sealed class App : Application
{
    public override void Initialize() => Styles.Add(new XboxTheme());
}

static class Program
{
    const string Staged = "_update";

    static int Main(string[] arguments)
    {
        if (arguments.Length > 0)
            return OnPc(arguments);
        return XboxApp.Run<App>(Build);
    }

    static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

    static void Report(bool pass, string what) => Console.WriteLine($"UpdaterCheck: {(pass ? "PASS" : "FAIL")} {what}");

    static Control Build()
    {
        var text = new TextBlock
        {
            Text = $"UpdaterCheck {Version}", FontSize = 40, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        UpdateStart start = AppUpdater.OnStart();
        Console.WriteLine($"UpdaterCheck: version {Version}, updater.xex {(AppUpdater.HasNativeUpdater ? "there" : "missing")}, start {start.State} {start.StepsDone}/{start.Steps}, {(start.NeedsSettling ? $"to settle in after \"{start.From}\"" : "settled in")}{(start.Settled ? ", by updater.xex" : "")}");
        if (start.Log != null)
            Console.WriteLine("UpdaterCheck: updater.xex's log:\n" + start.Log.TrimEnd());
        XboxApp.FirstPresented += () => Next(start, text);
        return new Panel { Background = Brushes.Black, Children = { text } };
    }

    static async void Next(UpdateStart start, TextBlock text)
    {
        string staged = Path.Combine(AppUpdater.AppFolder, Staged);
        if (start.State == UpdateState.Failed || start.State == UpdateState.Interrupted)
        {
            Report(false, $"the update's job was left {start.State} at step {start.StepsDone + 1} of {start.Steps}");
            XboxApp.Exit(1);
        }
        // By its program: the folder alone may be what a job couldn't remove.
        else if (File.Exists(Path.Combine(staged, "default.xex")))
        {
            text.Text = $"UpdaterCheck {Version}: updating";
            try
            {
                UpdateRun run = await Task.Run(() => AppUpdater.Apply(Staged,
                    p => Dispatcher.UIThread.Post(() => text.Text = $"UpdaterCheck {Version}: step {p.Done} of {p.Steps}")));
                Console.WriteLine($"UpdaterCheck: the job has {run.Steps} steps, {run.DoneNow} done in the app{(run.Finished ? "" : $", stopped by: {run.Error}")}");
                if (!run.Finished && !AppUpdater.HandsOver)
                {
                    Report(false, "the job failed and there is no updater.xex to finish it");
                    XboxApp.Exit(1);
                    return;
                }
                Report(true, run.Finished ? "the job was done in the app" : "the rest of the job is handed to updater.xex");
                AppUpdater.Restart();
            }
            catch (Exception e)
            {
                Report(false, $"the update threw {e}");
                XboxApp.Exit(1);
            }
        }
        else
        {
            if (start.State == UpdateState.Finished && !start.Settled)
            {
                Report(Version == "2.0.0", $"version {Version} started after an update");
                Report(File.Exists(Path.Combine(AppUpdater.AppFolder, AppUpdater.BackupFolder, "default.xex")), "the version before is in bak");
            }
            // Settling in: on the first start of a version, whatever brought it there.
            UpdateRun settle = await Task.Run(() => AppUpdater.Settle());
            if (settle != null)
            {
                Console.WriteLine($"UpdaterCheck: settling in took {settle.Steps} steps, {settle.DoneNow} done in the app{(settle.Finished ? "" : $", stopped by: {settle.Error}")}");
                if (!settle.Finished && !AppUpdater.HandsOver)
                {
                    Report(false, "settling in failed and there is no updater.xex to finish it");
                    XboxApp.Exit(1);
                    return;
                }
                if (!settle.Finished || AppUpdater.RestartAdvised)
                {
                    Report(true, settle.Finished ? "starting again without the older version's assemblies" : "the rest of settling in is handed to updater.xex");
                    AppUpdater.Restart();
                    return;
                }
            }
            if (settle != null || start.Settled)
            {
                string app = AppUpdater.AppFolder;
                Report(!AppUpdater.OnStart().NeedsSettling, $"version {Version} has settled in{(start.Settled ? ", finished by updater.xex" : "")}");
                Report(!File.Exists(Path.Combine(app, "old-place.txt")) && !Directory.Exists(Path.Combine(app, "OldCache")), "what the older version left is gone");
                Report(File.Exists(Path.Combine(app, "Data", "new-place.txt")) && !File.Exists(Path.Combine(app, "new-place.txt")), "and what it kept is where this version keeps it");
            }
            else if (start.State == UpdateState.None)
            {
                Console.WriteLine("UpdaterCheck: settled in already, and nothing to update to");
            }
            XboxApp.Exit();
        }
    }

    static int OnPc(string[] arguments)
    {
        try
        {
            // "desktop" first: as an app run on a PC (XboxApp.RunDesktop), not as the console's rules tried on one.
            if (arguments[0] == "desktop")
            {
                typeof(XboxApp).GetProperty(nameof(XboxApp.IsDesktop)).SetValue(null, true);
                arguments = arguments.Skip(1).ToArray();
            }
            // Assemblies the app keeps though no list has them, by the start of their names.
            string keep = Environment.GetEnvironmentVariable("UPDATERCHECK_KEEP");
            if (!string.IsNullOrEmpty(keep))
                AppUpdater.Keep = name => name.StartsWith(keep, StringComparison.OrdinalIgnoreCase);
            switch (arguments[0])
            {
                case "job":
                {
                    AppUpdater.AppFolder = arguments[1];
                    // The console's names, as updater.xex holds every job to.
                    AppUpdater.MaxNameBytes = UpdateJob.ConsoleNameBytes;
                    return Say(AppUpdater.Continue());
                }
                case "apply":
                {
                    AppUpdater.AppFolder = arguments[1];
                    return Say(AppUpdater.Apply(arguments[2], p => { if (p.Step != null) Console.WriteLine($"step: {p.Done + 1}/{p.Steps} {p.Step.Name}"); },
                        arguments.Length > 3 ? arguments[3] : null));
                }
                case "plan":
                {
                    AppUpdater.AppFolder = arguments[1];
                    Console.Write(AppUpdater.Plan(arguments[2], arguments.Length > 3 ? arguments[3] : null));
                    return 0;
                }
                case "start":
                {
                    AppUpdater.AppFolder = arguments[1];
                    UpdateStart start = AppUpdater.OnStart(arguments.Length > 2 ? arguments[2] : null);
                    Console.WriteLine($"state: {start.State}");
                    Console.WriteLine($"done: {start.StepsDone}/{start.Steps}");
                    Console.WriteLine($"needs: {start.NeedsSettling}");
                    Console.WriteLine($"from: {start.From}");
                    Console.WriteLine($"settled: {start.Settled}");
                    return 0;
                }
                case "settle":
                {
                    AppUpdater.AppFolder = arguments[1];
                    UpdateRun run = AppUpdater.Settle(null, arguments.Length > 2 ? arguments[2] : null);
                    Console.WriteLine($"restart: {AppUpdater.RestartAdvised}");
                    Console.WriteLine($"hands: {AppUpdater.HandsOver}");
                    return Say(run);
                }
                case "fetch":
                {
                    var releases = new ReleaseDownloader(arguments[2], name => name.EndsWith(arguments[3])) { Api = arguments[1] };
                    AppRelease release = (arguments.Length > 6 ? releases.Tagged(arguments[6]) : releases.Latest(arguments[3].StartsWith("pre"))).GetAwaiter().GetResult();
                    if (release == null)
                    {
                        Console.WriteLine("release: none");
                        return 0;
                    }
                    Console.WriteLine($"release: {release.Tag} {release.Version} {release.AssetName} {release.Size} {release.Sha256}");
                    long last = 0;
                    releases.Download(release, arguments[4], (got, size) => last = got).GetAwaiter().GetResult();
                    Console.WriteLine($"downloaded: {last}");
                    ReleaseDownloader.Unpack(arguments[4], arguments[5]);
                    Console.WriteLine($"unpacked: {Directory.GetFiles(arguments[5], "*", SearchOption.AllDirectories).Length}");
                    return 0;
                }
            }
            Console.WriteLine("error: no such command");
            return 2;
        }
        catch (Exception e)
        {
            Console.WriteLine($"error: {e.GetType().Name}: {e.Message}");
            return 1;
        }
    }

    static int Say(UpdateRun run)
    {
        if (run == null)
        {
            Console.WriteLine("result: none");
            return 0;
        }
        Console.WriteLine($"result: {(run.Finished ? "finished" : "failed")}");
        Console.WriteLine($"steps: {run.Steps} before {run.DoneBefore} now {run.DoneNow}");
        Console.WriteLine($"launch: {run.Launch ?? "default.xex"}");
        if (!run.Finished)
            Console.WriteLine($"why: {run.Error}");
        return 0;
    }
}
