// An app that replaces its own files: what to do with them is planned as a job (UpdateJob), done here while the app
// runs as far as that goes, and left to updater.xex (native/updater) for what the running app can't do.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Adk360.Platform;

/// <summary>
/// What <see cref="AppUpdater.OnStart"/> found of an update.
/// </summary>
public enum UpdateState
{
    /// <summary>No update was under way.</summary>
    None,
    /// <summary>An update finished since the app last asked: this is its first start.</summary>
    Finished,
    /// <summary>A job was cut short, by the power say: <see cref="AppUpdater.Continue"/> goes on with it.</summary>
    Interrupted,
    /// <summary>A job failed. Some of the app's files may be the new version's and some the old one's.</summary>
    Failed,
}

/// <summary>
/// What <see cref="AppUpdater.OnStart"/> found.
/// </summary>
/// <param name="State">Whether a job finished, was cut short or failed.</param>
/// <param name="StepsDone">Steps of the job that were done, for <see cref="UpdateState.Interrupted"/> and
/// <see cref="UpdateState.Failed"/>.</param>
/// <param name="Steps">Steps in that job.</param>
/// <param name="Log">What <c>updater.xex</c> logged on its last run; null when it didn't run.</param>
/// <param name="NeedsSettling">This version hasn't settled in yet: <c>updater\version</c> isn't there, or names
/// another version or another file list. <see cref="AppUpdater.Settle"/> does it.</param>
/// <param name="From">The version that settled in last, from <c>updater\version</c>; empty when there is none.</param>
/// <param name="Settled">The job that finished was this version settling in, not an update.</param>
/// <param name="Settling">The job that was cut short or failed is a version settling in, not an update.</param>
public sealed record UpdateStart(UpdateState State, int StepsDone, int Steps, string Log,
    bool NeedsSettling, string From, bool Settled, bool Settling = false);

/// <summary>
/// Puts a new version of the app in place of the one that is running.
/// </summary>
/// <remarks>
/// <para>The app downloads and unpacks its new version into a folder of its own inside its folder
/// (<see cref="ReleaseDownloader"/> does both, and is optional), then calls <see cref="Apply(string, Action{UpdateProgress}, string)"/>
/// and, when that returns, <see cref="Restart"/>:</para>
/// <code>
/// UpdateRun run = await Task.Run(() => AppUpdater.Apply("_update", p => Show(p.Done, p.Steps)));
/// if (run.Finished || AppUpdater.HandsOver)
///     AppUpdater.Restart();
/// else
///     Show(run.Error);
/// </code>
/// <para>Apply plans the job, the list of moves that swaps the files (<see cref="Plan(string, string)"/>), and does it in the app's
/// own process. On the console a step can fail because the file is in use, the app's own <c>default.xex</c> above
/// all. Then the rest of the job is left to <c>updater.xex</c>, a small program the build puts in the app's
/// <c>updater</c> folder when the project sets <c>Adk360Updater</c>: Restart starts it, the app ends, it finishes the
/// job with no file in use and starts the app again. Without it, and on a PC, a job that fails stays failed.</para>
/// <para>Call <see cref="OnStart"/> when the app starts, to learn that an update finished or failed, and
/// <see cref="Settle"/> once it is on screen, to clear out what an older version left.</para>
/// </remarks>
public static class AppUpdater
{
    /// <summary>The folder, in the app's, that holds <c>updater.xex</c> and a job's files.</summary>
    public const string Folder = "updater";

    /// <summary>The app's folder, which the updater works in: by default the one the app runs from.</summary>
    public static string AppFolder { get; set; } = AppContext.BaseDirectory;

    /// <summary>The folder, in the app's, that the files of the version before go into. Emptied when an update
    /// starts.</summary>
    public static string BackupFolder { get; set; } = "bak";

    const string Program = "updater.xex";
    const string Planner = "planner.dll";
    // The planner of the version a job leads to, kept with the job.
    const string PlannerCopy = "update.planner";
    const string FileList = "files.txt";
    const string MainProgram = "default.xex";

    static string InFolder(string name) => Path.Combine(AppFolder, Folder, name);
    static string JobFile => InFolder("update.job");
    static string DoneFile => InFolder("update.done");
    static string LastFile => InFolder("update.last");
    static string FailedFile => InFolder("update.failed");
    static string TriesFile => InFolder("update.tries");
    static string VersionFile => InFolder("version");
    // What VersionFile becomes when the job under way, a version settling in, is done.
    static string NextVersionFile => InFolder("update.version");

    /// <summary>Whether the app has <c>updater.xex</c>, which finishes a job the running app can't.</summary>
    public static bool HasNativeUpdater => File.Exists(InFolder(Program));

    /// <summary>Whether a job waits for <c>updater.xex</c>: <see cref="Restart"/> will start it.</summary>
    public static bool HandsOver => !XboxApp.IsDesktop && HasNativeUpdater && File.Exists(JobFile);

    static int? maxNameBytes;

    /// <summary>
    /// The longest name a job may have, in bytes: by default the console's 42 for an app with <c>updater.xex</c>,
    /// which may finish the job on the console's drive, and 255 for one without, and on a PC.
    /// </summary>
    public static int MaxNameBytes
    {
        get => maxNameBytes ?? (HasNativeUpdater && !XboxApp.IsDesktop ? UpdateJob.ConsoleNameBytes : 255);
        set => maxNameBytes = value;
    }

    static string launchAfter;

    /// <summary>
    /// Says which assemblies beside the program are the app's to keep though no file list has them, by file name:
    /// copies of plugins the app put there itself, say. Without it every such assembly counts as an older version's,
    /// and <see cref="Settle"/> and <see cref="DefaultJob"/> move it into <see cref="BackupFolder"/>. Native images
    /// (<c>.ni.dll</c>) are always kept.
    /// </summary>
    public static Func<string, bool> Keep { get; set; }

    /// <summary>
    /// Tells what became of an update, and whether this version has settled in. For the start of the app, before or
    /// after <see cref="XboxApp.Run{TApp}"/> starts: it looks for four small files and reads one, and changes nothing
    /// of the app's.
    /// </summary>
    /// <remarks>
    /// A job found unfinished three starts in a row is put aside as failed, so an app that goes on with it at every
    /// start (<see cref="Continue"/>) doesn't do so for ever.
    /// </remarks>
    /// <param name="version">The running version, as <see cref="Settle"/> takes it.</param>
    public static UpdateStart OnStart(string version = null)
    {
        var state = UpdateState.None;
        int done = 0, steps = 0;
        bool settled = false;
        try
        {
            if (File.Exists(JobFile) && !File.Exists(FailedFile))
            {
                long tries = File.Exists(TriesFile) ? new FileInfo(TriesFile).Length : 0;
                if (tries >= 2)
                {
                    File.Move(JobFile, FailedFile);
                }
                else
                {
                    File.AppendAllText(TriesFile, ".");
                    state = UpdateState.Interrupted;
                    (done, steps) = Counted(JobFile);
                }
            }
            if (File.Exists(FailedFile))
            {
                state = UpdateState.Failed;
                (done, steps) = Counted(FailedFile);
            }
            else if (state == UpdateState.None && File.Exists(LastFile))
            {
                state = UpdateState.Finished;
                File.Move(LastFile, InFolder("update.old"), true);
                File.Delete(TriesFile);
                // The job's copy of the planner, which updater.xex leaves when it is the one to finish.
                File.Delete(InFolder(PlannerCopy));
                // A version settling in, finished by updater.xex: settled now.
                if (File.Exists(NextVersionFile))
                {
                    File.Move(NextVersionFile, VersionFile, true);
                    settled = true;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"AppUpdater: {e.Message}");
        }
        string log = null;
        if (state != UpdateState.None)
        {
            try
            {
                log = File.ReadAllText(InFolder("updater.log"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        (string from, bool same) = Settled(version);
        bool settling = state is UpdateState.Interrupted or UpdateState.Failed && File.Exists(NextVersionFile);
        return new UpdateStart(state, done, steps, log, !same && state is UpdateState.None or UpdateState.Finished, from, settled, settling);
    }

    static string Running(string version) => version ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "";

    // What updater\version has to say for this version to have settled in: the version, and the file list it came
    // with, by size and time, so that a build of the same version over another counts as new.
    static string Mark(string version)
    {
        string list = Path.Combine(AppFolder, FileList);
        var info = new FileInfo(list);
        return Running(version) + "\n" + (info.Exists ? $"{info.Length} {info.LastWriteTimeUtc.Ticks}" : "") + "\n";
    }

    // The version that settled in last, and whether it is this one.
    static (string From, bool Same) Settled(string version)
    {
        try
        {
            if (!File.Exists(VersionFile))
                return ("", false);
            string text = File.ReadAllText(VersionFile);
            return (text.Split('\n')[0].Trim(), text == Mark(version));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ("", false);
        }
    }

    /// <summary>
    /// Whether <see cref="Settle"/> moved assemblies of an older version away from beside the program. The host
    /// loaded them with the app: start the app again (<see cref="Restart"/>) to be rid of them.
    /// </summary>
    public static bool RestartAdvised { get; private set; }

    /// <summary>
    /// Settles this version in, once: what its own planner has to do after it is in place, however it got there, by
    /// an update of the kit's, an older app's own updater, or files copied by hand.
    /// </summary>
    /// <remarks>
    /// <para><c>updater\version</c> names the version that settled in last. When it names this one, nothing is done
    /// and null returned, at the cost of reading that file. Otherwise a job is planned and done as an update's is:
    /// assemblies beside the program that the file list (<c>files.txt</c>) doesn't have, an older version's, go into
    /// <see cref="BackupFolder"/>; then whatever the version's planner adds (<c>Settle</c> in its
    /// <c>UpdatePlanner.cs</c>): files moved to where this version keeps them, folders it no longer has removed. The
    /// steps have to bear being done twice, since they are also done after an update that did them already.</para>
    /// <para>When every step is done, <c>updater\version</c> is written. When one fails with a file in use,
    /// <see cref="HandsOver"/> is true: <see cref="Restart"/> has <c>updater.xex</c> finish it, and the version counts
    /// as settled when the app starts next. It loads the planner through the JIT the first time: call it once the app
    /// is on screen, not before.</para>
    /// </remarks>
    /// <param name="progress">Called before each step and at the end.</param>
    /// <param name="version">The running version; by default the app's assembly's.</param>
    /// <returns>Null when the version had settled in already; otherwise how the job went.</returns>
    public static UpdateRun Settle(Action<UpdateProgress> progress = null, string version = null)
    {
        (string from, bool same) = Settled(version);
        if (same || File.Exists(JobFile) || File.Exists(FailedFile))
            return null;
        var job = new UpdateJob();
        List<string> list = ReadList(Path.Combine(AppFolder, FileList));
        if (list != null)
        {
            var listed = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
            foreach (string name in StaleBeside(listed))
                job.Replace(name, BackupFolder + "/" + name);
            string[] missing = listed.Where(f => !File.Exists(Path.Combine(AppFolder, f.Replace('/', Path.DirectorySeparatorChar)))).ToArray();
            if (missing.Length > 0)
                Console.WriteLine($"AppUpdater: {missing.Length} files of this version's list aren't there: {string.Join(", ", missing.Take(8))}");
        }
        bool stale = job.Steps.Count > 0;
        string planner = InFolder(Planner);
        if (File.Exists(planner))
        {
            try
            {
                MethodInfo settle = PlannerMethod(planner, "Settle");
                var update = new Dictionary<string, string>
                {
                    ["app"] = AppFolder,
                    ["backup"] = BackupFolder,
                    ["from"] = from,
                    ["to"] = Running(version),
                    ["platform"] = XboxApp.IsDesktop ? "pc" : "xbox360",
                    ["job"] = job.ToString(),
                };
                if (settle?.Invoke(null, new object[] { update }) is string text && text.Length > 0)
                {
                    UpdateJob planned = UpdateJob.Parse(text);
                    string wrong = planned.Check(MaxNameBytes);
                    if (wrong != null)
                        throw new FormatException(wrong);
                    job = planned;
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"AppUpdater: this version's planner isn't used to settle in: {(e as TargetInvocationException)?.InnerException?.Message ?? e.Message}");
            }
        }
        string mark = Mark(version);
        Directory.CreateDirectory(Path.Combine(AppFolder, Folder));
        if (job.Steps.Count == 0)
        {
            File.WriteAllText(VersionFile, mark);
            return new UpdateRun(true, 0, 0, 0, null, null, null);
        }
        Console.WriteLine($"AppUpdater: version {Running(version)} settles in{(from.Length > 0 ? " after " + from : "")}: {job.Steps.Count} steps");
        stagedPlanner = File.Exists(planner) ? planner : null;
        try
        {
            Begin(job.ToString());
        }
        finally
        {
            stagedPlanner = null;
        }
        File.WriteAllText(NextVersionFile, mark);
        // Run writes the version file when every step is done.
        UpdateRun run = Run(job, progress);
        RestartAdvised |= stale && (run.Finished || HandsOver);
        return run;
    }

    static (int Done, int Steps) Counted(string job)
    {
        try
        {
            int steps = UpdateJob.Parse(File.ReadAllText(job)).Steps.Count;
            return ((int)Math.Min(File.Exists(DoneFile) ? new FileInfo(DoneFile).Length : 0, steps), steps);
        }
        catch (FormatException)
        {
            return (0, 0);
        }
    }

    static List<string> ReadList(string path) =>
        File.Exists(path) ? File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : null;

    static bool IsImage(string name) => name.EndsWith(".ni.dll", StringComparison.OrdinalIgnoreCase);

    // Assemblies beside the program that the list doesn't have. Native images made on the console aren't in it and
    // aren't stale by that: the kit tells by itself which of them are an older build's.
    static IEnumerable<string> StaleBeside(HashSet<string> listed) =>
        Directory.GetFiles(AppFolder, "*.dll").Select(Path.GetFileName)
            .Where(n => !listed.Contains(n) && !IsImage(n) && Keep?.Invoke(n) != true)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The job the kit plans by itself for a new version unpacked in <paramref name="staged"/>, a folder inside the
    /// app's.
    /// </summary>
    /// <remarks>
    /// <see cref="BackupFolder"/> is emptied; each file of the new version takes its place, the one there before going
    /// into the backup folder; files the old version's list has and the new one's doesn't, and assemblies beside the
    /// program that neither has, go there too; the program itself (<c>default.xex</c>) is swapped last; and
    /// <paramref name="staged"/> is removed. Files neither version lists, the app's settings and data, stay where they
    /// are. The <c>updater</c> folder isn't part of the job: <see cref="Apply(string, Action{UpdateProgress}, string)"/>
    /// copies the new version's in, its <c>updater.xex</c> with it, before the job starts.
    /// </remarks>
    public static UpdateJob DefaultJob(string staged)
    {
        ArgumentException.ThrowIfNullOrEmpty(staged);
        string from = Path.Combine(AppFolder, staged.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(from))
            throw new DirectoryNotFoundException($"no new version in {from}");
        string root = Path.GetFullPath(from).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fresh = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => f.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(p => !p.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase))
            // The program last: until then the app that starts is the old one, whatever stops the job.
            .OrderBy(p => p.Equals(MainProgram, StringComparison.OrdinalIgnoreCase)).ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var listed = new HashSet<string>(fresh, StringComparer.OrdinalIgnoreCase);
        bool There(string path) => File.Exists(Path.Combine(AppFolder, path.Replace('/', Path.DirectorySeparatorChar)));

        var job = new UpdateJob().Rmtree(BackupFolder);
        var gone = (ReadList(Path.Combine(AppFolder, FileList)) ?? new List<string>())
            .Where(p => !listed.Contains(p) && !p.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase)
                && !p.Equals(FileList, StringComparison.OrdinalIgnoreCase) && There(p)).ToList();
        foreach (string path in gone)
            job.Move(path, BackupFolder + "/" + path);
        foreach (string name in StaleBeside(new HashSet<string>(listed.Concat(gone), StringComparer.OrdinalIgnoreCase)))
            job.Move(name, BackupFolder + "/" + name);
        foreach (string path in fresh)
        {
            if (There(path))
                job.Move(path, BackupFolder + "/" + path);
            job.Move(staged + "/" + path, path);
        }
        return job.Rmtree(staged, optional: true);
    }

    /// <summary>
    /// The job for a new version unpacked in <paramref name="staged"/>: the new version's own, when it brings a
    /// planner, or else <see cref="DefaultJob"/>.
    /// </summary>
    /// <remarks>
    /// <para>A planner is an assembly at <c>updater/planner.dll</c> in the new version, with a public class
    /// <c>UpdatePlanner</c> that has</para>
    /// <code>public static string Plan(IReadOnlyDictionary&lt;string, string&gt; update)</code>
    /// <para>It is loaded into the old version, which runs it, so it should use nothing but .NET's own classes; on the
    /// console it runs through the JIT. It gets <c>app</c> (the app's folder), <c>staged</c>, <c>backup</c>,
    /// <c>from</c> (the old version, as <paramref name="fromVersion"/>), <c>platform</c> (<c>xbox360</c> or
    /// <c>pc</c>) and <c>job</c> (the default job's text), and returns a job's text, or null for the default one. It
    /// is how a version moves files the default job knows nothing of, differently for each version it comes from.
    /// When it can't be loaded, throws, or returns a job that can't be read, the default job is used.</para>
    /// <para>The class may also have</para>
    /// <code>public static string Run(IReadOnlyDictionary&lt;string, string&gt; update, Action&lt;int, int, string&gt; progress)</code>
    /// <para>the new version's own runner, which does the job's file work in the old version in place of the old
    /// version's: <c>job</c> and <c>done</c> are the job's file and the file that counts its steps, which it has to
    /// keep as <see cref="UpdateJob.Run"/> does. It returns null when every step is done, or else what stopped it.
    /// When it throws, the old version's runner goes on from the steps counted. <see cref="UpdateJob"/>'s source uses
    /// nothing but .NET, and compiles into a planner as it is.</para>
    /// <para>The planner writes its job as text and uses none of the kit's classes: the kit it would get is the old
    /// version's, loaded already, and a newer one can't be loaded over it. A job of a newer kind than the old version
    /// reads, which only the new version's <c>updater.xex</c> can do, isn't given up for that:
    /// <see cref="Apply(string, Action{UpdateProgress}, string)"/> hands it to that program whole.</para>
    /// </remarks>
    /// <param name="staged">The folder, inside the app's, with the new version.</param>
    /// <param name="fromVersion">The version that is running, for the planner; by default the app's assembly's.</param>
    public static UpdateJob Plan(string staged, string fromVersion = null) => Plan(staged, fromVersion, out _);

    // unread: the planner's text, when this version can't read it as a job.
    static UpdateJob Plan(string staged, string fromVersion, out string unread)
    {
        unread = null;
        UpdateJob fallback = DefaultJob(staged);
        string planner = Path.Combine(AppFolder, staged.Replace('/', Path.DirectorySeparatorChar), Folder, Planner);
        if (!File.Exists(planner))
            return fallback;
        try
        {
            // A planner may bring a runner alone.
            MethodInfo plan = PlannerMethod(planner, "Plan");
            if (plan == null)
                return fallback;
            var update = new Dictionary<string, string>
            {
                ["app"] = AppFolder,
                ["staged"] = staged,
                ["backup"] = BackupFolder,
                ["from"] = fromVersion ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "",
                ["platform"] = XboxApp.IsDesktop ? "pc" : "xbox360",
                ["job"] = fallback.ToString(),
            };
            if (plan.Invoke(null, new object[] { update }) is not string text || text.Length == 0)
                return fallback;
            UpdateJob job;
            try
            {
                job = UpdateJob.Parse(text);
            }
            catch (FormatException)
            {
                // Of another kind by its first line. A job of this kind with a line that's wrong is just wrong.
                string first = text.Split('\n')[0].Trim('\uFEFF', '\r', ' ');
                if (first != UpdateJob.FirstLine && first.StartsWith("adk360-job ", StringComparison.Ordinal))
                    unread = text;
                throw;
            }
            string wrong = job.Check(MaxNameBytes);
            if (wrong != null)
                throw new FormatException(wrong);
            Console.WriteLine($"AppUpdater: the new version's planner gave a job of {job.Steps.Count} steps");
            return job;
        }
        catch (Exception e)
        {
            Console.WriteLine($"AppUpdater: the new version's planner isn't used: {(e as TargetInvocationException)?.InnerException?.Message ?? e.Message}");
            return fallback;
        }
    }

    static string loadedFrom;
    static Type loadedPlanner;

    // A public static method of the planner's UpdatePlanner class; null when it has none of that name. Throws when
    // the file is no assembly, or has no such class.
    static MethodInfo PlannerMethod(string file, string name)
    {
        string key = $"{file} {new FileInfo(file).Length} {File.GetLastWriteTimeUtc(file).Ticks}";
        if (loadedFrom != key)
        {
            // From its bytes: the file isn't held, and is moved or removed with the rest.
            Assembly assembly = Assembly.Load(File.ReadAllBytes(file));
            loadedPlanner = assembly.GetExportedTypes().FirstOrDefault(t => t.Name == "UpdatePlanner")
                ?? throw new MissingMemberException("no public class UpdatePlanner");
            loadedFrom = key;
        }
        return loadedPlanner.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
    }

    // The new version's runner, when its planner has one: it does the job's file work in place of this version's.
    // Null when there is none, or it threw: this version's then goes on from the steps update.done counts.
    static UpdateRun RunByPlanner(UpdateJob job, Action<UpdateProgress> progress)
    {
        string file = InFolder(PlannerCopy);
        if (!File.Exists(file))
            return null;
        try
        {
            MethodInfo runner = PlannerMethod(file, "Run");
            if (runner == null)
                return null;
            long before = File.Exists(DoneFile) ? new FileInfo(DoneFile).Length : 0;
            var update = new Dictionary<string, string>
            {
                ["app"] = AppFolder,
                ["job"] = JobFile,
                ["done"] = DoneFile,
                ["platform"] = XboxApp.IsDesktop ? "pc" : "xbox360",
            };
            Action<int, int, string> report = (done, steps, what) => progress?.Invoke(new UpdateProgress(done, steps, null));
            string error = runner.Invoke(null, new object[] { update, report }) as string;
            long after = File.Exists(DoneFile) ? new FileInfo(DoneFile).Length : 0;
            Console.WriteLine("AppUpdater: the job was run by the new version's runner");
            return new UpdateRun(string.IsNullOrEmpty(error), job?.Steps.Count ?? (int)after, (int)before, (int)Math.Max(0, after - before),
                null, string.IsNullOrEmpty(error) ? null : error, job?.Steps.LastOrDefault(s => s.Name == "launch")?.First);
        }
        catch (Exception e)
        {
            Console.WriteLine($"AppUpdater: the new version's runner isn't used: {(e as TargetInvocationException)?.InnerException?.Message ?? e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Plans the job for the new version in <paramref name="staged"/> (<see cref="Plan(string, string)"/>) and does it.
    /// </summary>
    /// <param name="staged">The folder, inside the app's, with the new version unpacked.</param>
    /// <param name="progress">Called before each step and at the end, on the thread this is called on.</param>
    /// <param name="fromVersion">The version that is running, for a planner.</param>
    /// <returns>How it went. <see cref="UpdateRun.Finished"/>: call <see cref="Restart"/> to start the new version.
    /// Otherwise, with <see cref="HandsOver"/>: call Restart to have <c>updater.xex</c> finish it. Otherwise it
    /// failed.</returns>
    public static UpdateRun Apply(string staged, Action<UpdateProgress> progress = null, string fromVersion = null)
    {
        UpdateJob job = Plan(staged, fromVersion, out string unread);
        // The new version's updater folder, before the job: its updater.xex and whatever else it has there, which
        // nothing has open while the app runs. Never a job's own files.
        string programs = Path.Combine(AppFolder, staged.Replace('/', Path.DirectorySeparatorChar), Folder);
        bool newProgram = File.Exists(Path.Combine(programs, Program));
        if (Directory.Exists(programs))
        {
            Directory.CreateDirectory(Path.Combine(AppFolder, Folder));
            foreach (string file in Directory.GetFiles(programs))
            {
                if (!Path.GetFileName(file).StartsWith("update.", StringComparison.OrdinalIgnoreCase))
                    File.Copy(file, InFolder(Path.GetFileName(file)), true);
            }
        }
        string planner = Path.Combine(programs, Planner);
        stagedPlanner = File.Exists(planner) ? planner : null;
        try
        {
            // A job this version can't read. The new version's own runner may, and its updater.xex, which checks
            // every line before it does anything and puts the job aside as failed if it can't either.
            bool runner = false;
            try
            {
                runner = stagedPlanner != null && PlannerMethod(stagedPlanner, "Run") != null;
            }
            catch (Exception)
            {
            }
            if (unread != null && (runner || (newProgram && !XboxApp.IsDesktop)))
            {
                Begin(unread);
                Console.WriteLine("AppUpdater: the planner's job is of a kind this version doesn't read: left to the new version's runner and updater.xex");
                UpdateRun other = Run(null, progress);
                // Nobody read it and nothing was done: the default job, which this version does read.
                if (other.Finished || HandsOver || other.DoneBefore + other.DoneNow > 0)
                    return other;
                Forget();
            }
            return Apply(job, progress);
        }
        finally
        {
            stagedPlanner = null;
        }
    }

    /// <summary>
    /// Does a job of the app's own making.
    /// </summary>
    /// <exception cref="FormatException">The job names something the drive can't hold: nothing is done.</exception>
    /// <exception cref="InvalidOperationException">A job is under way already: <see cref="Continue"/> or
    /// <see cref="Forget"/> it first.</exception>
    public static UpdateRun Apply(UpdateJob job, Action<UpdateProgress> progress = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        string wrong = job.Check(MaxNameBytes);
        if (wrong != null)
            throw new FormatException(wrong);
        Begin(job.ToString());
        return Run(job, progress);
    }

    static string stagedPlanner;

    static void Begin(string job)
    {
        if (File.Exists(JobFile))
            throw new InvalidOperationException("an update's job is under way already");
        Directory.CreateDirectory(Path.Combine(AppFolder, Folder));
        Forget();
        // The new version's planner as this job's own, for its runner: there for as long as the job is.
        if (stagedPlanner != null)
            File.Copy(stagedPlanner, InFolder(PlannerCopy), true);
        // The job last: with it there, updater.xex has all it needs.
        using var file = new FileStream(JobFile, FileMode.Create, FileAccess.Write, FileShare.None);
        file.Write(System.Text.Encoding.UTF8.GetBytes(job));
        file.Flush(true);
    }

    /// <summary>
    /// Goes on with a job that was cut short or failed (<see cref="OnStart"/>'s <see cref="UpdateState.Interrupted"/>
    /// and <see cref="UpdateState.Failed"/>), from the step it stopped at.
    /// </summary>
    /// <returns>As <see cref="Apply(string, Action{UpdateProgress}, string)"/>; null when there is no job.</returns>
    public static UpdateRun Continue(Action<UpdateProgress> progress = null)
    {
        if (!File.Exists(JobFile))
        {
            if (!File.Exists(FailedFile))
                return null;
            File.Move(FailedFile, JobFile);
        }
        UpdateJob job;
        try
        {
            // Read whole, and every name checked, before the first step is taken, as updater.xex does.
            job = UpdateJob.Parse(File.ReadAllText(JobFile));
            string wrong = job.Check(MaxNameBytes);
            if (wrong != null)
                throw new FormatException(wrong);
        }
        catch (FormatException e)
        {
            // Not this version's to read: the new version's runner's, if the job came with one.
            bool runner = false;
            try
            {
                runner = File.Exists(InFolder(PlannerCopy)) && PlannerMethod(InFolder(PlannerCopy), "Run") != null;
            }
            catch (Exception)
            {
            }
            if (runner)
                return Run(null, progress);
            File.Move(JobFile, FailedFile, true);
            return new UpdateRun(false, 0, 0, 0, null, e.Message, null);
        }
        return Run(job, progress);
    }

    static UpdateRun Run(UpdateJob job, Action<UpdateProgress> progress)
    {
        UpdateRun run = RunByPlanner(job, progress) ?? job?.Run(AppFolder, DoneFile, progress)
            ?? new UpdateRun(false, 0, 0, 0, null, "the job is of a newer kind than this version runs", null);
        launchAfter = run.Launch;
        if (run.Finished)
        {
            File.Move(JobFile, LastFile, true);
            File.Delete(DoneFile);
            File.Delete(FailedFile);
            File.Delete(TriesFile);
            File.Delete(InFolder(PlannerCopy));
            // A version settling in, gone on with after a start: settled now.
            if (File.Exists(NextVersionFile))
                File.Move(NextVersionFile, VersionFile, true);
            Console.WriteLine($"AppUpdater: {run.Steps} steps, {run.DoneBefore} done before, {run.DoneNow} done now");
        }
        else
        {
            Console.WriteLine($"AppUpdater: step {run.DoneBefore + run.DoneNow + 1} of {run.Steps} failed ({run.Error}): {run.Failed?.ToString().Replace('\t', ' ')}");
            // Nothing to hand it to: put aside, as updater.xex does with a job it can't finish.
            if (!HandsOver)
                File.Move(JobFile, FailedFile, true);
        }
        return run;
    }

    /// <summary>
    /// Forgets a job that failed or was cut short, with what it counted. The files stay as the job left them.
    /// </summary>
    public static void Forget()
    {
        foreach (string file in new[] { JobFile, DoneFile, FailedFile, TriesFile, InFolder(PlannerCopy), NextVersionFile })
            File.Delete(file);
    }

    /// <summary>
    /// Ends the app and starts what comes next: <c>updater.xex</c> when a job waits for it
    /// (<see cref="HandsOver"/>), which finishes the job and starts the app; or else the app again, the new version
    /// once a job has finished. On the UI thread, as <see cref="XboxApp.Restart"/>.
    /// </summary>
    public static void Restart()
    {
        if (HandsOver)
        {
            XboxApp.Launch(InFolder(Program));
            return;
        }
        string other = launchAfter != null ? Path.Combine(AppFolder, launchAfter.Replace('/', Path.DirectorySeparatorChar)) : null;
        if (other != null && !XboxApp.IsDesktop && File.Exists(other))
            XboxApp.Launch(other);
        else
            XboxApp.Restart();
    }
}
