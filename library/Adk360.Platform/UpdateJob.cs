// An update's job: the steps that put an app's new files in place, as text the app runs itself (Run) and
// updater.xex (native/updater/updater.c) runs once the app has ended. The two read and do a job alike, step for step:
// tests/updater_vectors.py runs the same jobs through both.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Adk360.Platform;

/// <summary>
/// One step of an <see cref="UpdateJob"/>.
/// </summary>
/// <param name="Name">What it does: <c>mkdir</c>, <c>move</c>, <c>replace</c>, <c>copy</c>, <c>delete</c>,
/// <c>rmdir</c>, <c>rmtree</c> or <c>launch</c>.</param>
/// <param name="First">The file or folder it names, from the app's folder, with <c>/</c> between names.</param>
/// <param name="Second">Where to, for <c>move</c>, <c>replace</c> and <c>copy</c>; null for the others.</param>
/// <param name="Optional">The job goes on when the step fails.</param>
public sealed record UpdateStep(string Name, string First, string Second = null, bool Optional = false)
{
    /// <summary>The step as its line of the job.</summary>
    public override string ToString() => (Optional ? "?" : "") + Name + "\t" + First + (Second != null ? "\t" + Second : "");
}

/// <summary>
/// How far a job has got, for <see cref="UpdateJob.Run"/>'s caller to show.
/// </summary>
/// <param name="Done">Steps done so far.</param>
/// <param name="Steps">Steps in the job.</param>
/// <param name="Step">The step about to be done; null when the job has ended.</param>
public readonly record struct UpdateProgress(int Done, int Steps, UpdateStep Step);

/// <summary>
/// What became of a job that was run.
/// </summary>
/// <param name="Finished">Every step is done.</param>
/// <param name="Steps">Steps in the job.</param>
/// <param name="DoneBefore">Steps an earlier run had done.</param>
/// <param name="DoneNow">Steps this run did.</param>
/// <param name="Failed">The step that failed; null when none did.</param>
/// <param name="Error">Why it failed.</param>
/// <param name="Launch">The file the job says to start afterwards, from the app's folder; null for the app itself.</param>
public sealed record UpdateRun(bool Finished, int Steps, int DoneBefore, int DoneNow, UpdateStep Failed, string Error, string Launch);

/// <summary>
/// The steps that put an app's new files in place: moves, copies and deletes inside the app's folder, done in order.
/// </summary>
/// <remarks>
/// <para>A job is text (<see cref="ToString"/>, <see cref="Parse"/>): the line <c>adk360-job 1</c>, then a step a
/// line, its name and paths separated by tabs. A path names a file or folder of the app from the app's folder, with
/// <c>/</c> between names; nothing outside the app's folder can be named.</para>
/// <para><see cref="Run"/> does the steps in the app's own process. What it can't do while the app runs, such as
/// replacing a file the console has open, is left to <c>updater.xex</c>, which reads the same job once the app has
/// ended (<see cref="AppUpdater"/> does both). A byte a step is written through to <c>update.done</c> as it is done,
/// so a job cut short goes on where it stopped, whichever of the two picks it up.</para>
/// </remarks>
public sealed class UpdateJob
{
    /// <summary>The job's first line.</summary>
    public const string FirstLine = "adk360-job 1";

    /// <summary>The longest name the console's drives hold, in bytes.</summary>
    public const int ConsoleNameBytes = 42;

    // A path's length, which updater.xex has room for whatever the app's folder is.
    const int MaxPathBytes = 200;
    const int MaxJobBytes = 4 << 20;

    static readonly string[] Names = { "mkdir", "move", "replace", "copy", "delete", "rmdir", "rmtree", "launch" };

    readonly List<UpdateStep> steps = new();

    /// <summary>The steps, in the order they are done.</summary>
    public IReadOnlyList<UpdateStep> Steps => steps;

    /// <summary>Makes a folder and the ones above it. Fine when it is there.</summary>
    public UpdateJob Mkdir(string folder, bool optional = false) => Add(new("mkdir", folder, null, optional));

    /// <summary>Moves a file or a folder, making the folders above <paramref name="to"/>. Fails when there is
    /// something at <paramref name="to"/>; done already when there is nothing at <paramref name="from"/> and
    /// something at <paramref name="to"/>.</summary>
    public UpdateJob Move(string from, string to, bool optional = false) => Add(new("move", from, to, optional));

    /// <summary>Moves a file over the one at <paramref name="to"/>.</summary>
    public UpdateJob Replace(string from, string to, bool optional = false) => Add(new("replace", from, to, optional));

    /// <summary>Copies a file over the one at <paramref name="to"/>.</summary>
    public UpdateJob Copy(string from, string to, bool optional = false) => Add(new("copy", from, to, optional));

    /// <summary>Deletes a file. Fine when there is none.</summary>
    public UpdateJob Delete(string file, bool optional = false) => Add(new("delete", file, null, optional));

    /// <summary>Removes an empty folder. Fine when there is none.</summary>
    public UpdateJob Rmdir(string folder, bool optional = false) => Add(new("rmdir", folder, null, optional));

    /// <summary>Removes a folder and everything in it. Fine when there is none.</summary>
    public UpdateJob Rmtree(string folder, bool optional = false) => Add(new("rmtree", folder, null, optional));

    /// <summary>Names the file to start when the job is done, in place of the app's <c>default.xex</c>.</summary>
    public UpdateJob Launch(string file) => Add(new("launch", file));

    /// <summary>Adds a step.</summary>
    /// <exception cref="FormatException">The step has a name that isn't a step's, or a path that isn't inside the
    /// app's folder.</exception>
    public UpdateJob Add(UpdateStep step)
    {
        string wrong = Wrong(step, int.MaxValue);
        if (wrong != null)
            throw new FormatException(wrong);
        steps.Add(step);
        return this;
    }

    /// <summary>
    /// The first thing that is wrong with the job for a drive whose names are at most
    /// <paramref name="maxNameBytes"/> long (<see cref="ConsoleNameBytes"/> on the console); null when nothing is.
    /// </summary>
    public string Check(int maxNameBytes = ConsoleNameBytes)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            string wrong = Wrong(steps[i], maxNameBytes);
            if (wrong != null)
                return $"step {i + 1}: {wrong}";
        }
        return null;
    }

    static string Wrong(UpdateStep step, int maxNameBytes)
    {
        if (step == null || Array.IndexOf(Names, step.Name) < 0)
            return $"\"{step?.Name}\" isn't a step";
        bool two = step.Name is "move" or "replace" or "copy";
        if (two != (step.Second != null))
            return two ? $"{step.Name} takes two paths" : $"{step.Name} takes one path";
        return WrongPath(step.First, maxNameBytes) ?? (two ? WrongPath(step.Second, maxNameBytes) : null);
    }

    // As path_of in updater.c.
    static string WrongPath(string path, int maxNameBytes)
    {
        if (string.IsNullOrEmpty(path) || path[0] == '/' || path[^1] == '/' || Encoding.UTF8.GetByteCount(path) > MaxPathBytes)
            return $"\"{path}\" isn't a path inside the app's folder";
        foreach (string name in path.Split('/'))
        {
            if (name.Length == 0 || name == "." || name == "..")
                return $"\"{path}\" isn't a path inside the app's folder";
            if (Encoding.UTF8.GetByteCount(name) > maxNameBytes)
                return $"\"{name}\" is longer than the {maxNameBytes} bytes the drive holds";
            foreach (char c in name)
            {
                if (c < 0x20 || "\\:*?\"<>|".Contains(c))
                    return $"\"{path}\" has a character a name can't have";
            }
        }
        return null;
    }

    /// <summary>The job as text, as <c>update.job</c> holds it.</summary>
    public override string ToString()
    {
        var text = new StringBuilder(FirstLine).Append('\n');
        foreach (UpdateStep step in steps)
            text.Append(step).Append('\n');
        return text.ToString();
    }

    /// <summary>Reads a job from text.</summary>
    /// <exception cref="FormatException">The text doesn't start with <see cref="FirstLine"/>, or has a line that
    /// isn't a step: no job is read in part.</exception>
    public static UpdateJob Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Encoding.UTF8.GetByteCount(text) > MaxJobBytes)
            throw new FormatException("the job is too long");
        var job = new UpdateJob();
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            // As updater.c: a line ends at its first carriage return.
            string line = lines[i];
            int end = line.IndexOf('\r');
            if (end >= 0)
                line = line.Substring(0, end);
            if (i == 0)
            {
                if (line.TrimStart('\uFEFF') != FirstLine)
                    throw new FormatException($"the job doesn't start with \"{FirstLine}\"");
                continue;
            }
            if (line.Length == 0 || line[0] == '#')
                continue;
            bool optional = line[0] == '?';
            string[] fields = (optional ? line.Substring(1) : line).Split('\t');
            var step = new UpdateStep(fields[0], fields.Length > 1 ? fields[1] : null, fields.Length > 2 ? fields[2] : null, optional);
            string wrong = fields.Length > 3 ? "too many paths" : step.First == null ? $"{step.Name} takes a path" : Wrong(step, int.MaxValue);
            if (wrong != null)
                throw new FormatException($"line {i + 1}: {wrong}");
            job.steps.Add(step);
        }
        return job;
    }

    /// <summary>
    /// Does the job's steps in <paramref name="appFolder"/>, from where an earlier run stopped, until one fails.
    /// </summary>
    /// <remarks>
    /// <paramref name="doneFile"/> holds a byte for each step done, written through to the drive before the next step
    /// starts; a run starts after the steps counted there. The job's own file, and what becomes of it afterwards, are
    /// the caller's (<see cref="AppUpdater"/>). Nothing is put back when a step fails: what was done stays done.
    /// </remarks>
    /// <param name="appFolder">The app's folder, which every path of the job is in.</param>
    /// <param name="doneFile">The file that counts the steps done, <c>updater/update.done</c> in the app's
    /// folder.</param>
    /// <param name="progress">Called before each step, and once at the end.</param>
    public UpdateRun Run(string appFolder, string doneFile, Action<UpdateProgress> progress = null)
    {
        ArgumentNullException.ThrowIfNull(appFolder);
        ArgumentNullException.ThrowIfNull(doneFile);
        int before = (int)Math.Min(File.Exists(doneFile) ? new FileInfo(doneFile).Length : 0, steps.Count);
        int now = 0;
        string launch = null;
        UpdateStep failed = null;
        string error = null;
        using (var done = new FileStream(doneFile, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            for (int i = 0; i < steps.Count && failed == null; i++)
            {
                UpdateStep step = steps[i];
                // What to start is in the job's own words, done before or not.
                if (step.Name == "launch")
                    launch = step.First;
                if (i < before)
                    continue;
                progress?.Invoke(new UpdateProgress(i, steps.Count, step));
                string why = null;
                try
                {
                    Do(step, appFolder);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    why = e.Message;
                }
                if (why != null && !step.Optional)
                {
                    failed = step;
                    error = why;
                    break;
                }
                done.WriteByte((byte)'.');
                done.Flush(true);
                now++;
            }
        }
        progress?.Invoke(new UpdateProgress(before + now, steps.Count, null));
        return new UpdateRun(failed == null, steps.Count, before, now, failed, error, launch);
    }

    static string PathOf(string appFolder, string relative) =>
        Path.Combine(appFolder, relative.Replace('/', Path.DirectorySeparatorChar));

    static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    // Each as its function in updater.c.
    static void Do(UpdateStep step, string appFolder)
    {
        string first = PathOf(appFolder, step.First);
        string second = step.Second != null ? PathOf(appFolder, step.Second) : null;
        switch (step.Name)
        {
            case "mkdir":
                if (File.Exists(first))
                    throw new IOException($"{step.First} is a file");
                Directory.CreateDirectory(first);
                break;
            case "move":
            case "replace":
                if (!Exists(first))
                {
                    // Done before the job was cut short, when it's at the new name.
                    if (Exists(second))
                        break;
                    throw new FileNotFoundException($"no {step.First}");
                }
                if (Exists(second))
                {
                    if (step.Name == "move")
                        throw new IOException($"there's a {step.Second} already");
                    if (Directory.Exists(second))
                        throw new IOException($"{step.Second} is a folder");
                    File.Delete(second);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(second));
                if (Directory.Exists(first))
                {
                    Directory.Move(first, second);
                    break;
                }
                try
                {
                    File.Move(first, second);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // .NET copies a file it can't rename and then deletes the original; when that fails too, for a
                    // file in use, the copy stays. Left there, it would have the step refused when it's tried again,
                    // by updater.xex too: there's something at the new name.
                    if (File.Exists(first) && File.Exists(second))
                    {
                        try
                        {
                            File.Delete(second);
                        }
                        catch (Exception again) when (again is IOException or UnauthorizedAccessException)
                        {
                        }
                    }
                    throw;
                }
                // Seen on a console, with a kit of 2026-12: a file renamed into another folder under another name
                // stayed in its own folder, under the new name, and the rename said it had worked. Put where it goes.
                if (!File.Exists(second))
                {
                    string astray = Path.Combine(Path.GetDirectoryName(first), Path.GetFileName(second));
                    if (!File.Exists(astray))
                        throw new IOException($"{step.Second} isn't there after the move");
                    File.Copy(astray, second);
                    File.Delete(astray);
                }
                break;
            case "copy":
                using (var from = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(second));
                    using var to = new FileStream(second, FileMode.Create, FileAccess.Write, FileShare.None);
                    from.CopyTo(to, 64 << 10);
                    to.Flush(true);
                }
                break;
            case "delete":
                if (Directory.Exists(first))
                    throw new IOException($"{step.First} is a folder");
                File.Delete(first);
                break;
            case "rmdir":
                if (File.Exists(first))
                    throw new IOException($"{step.First} is a file");
                if (Directory.Exists(first))
                    Directory.Delete(first, false);
                break;
            case "rmtree":
                if (File.Exists(first))
                    File.Delete(first);
                else if (Directory.Exists(first))
                    Directory.Delete(first, true);
                break;
        }
    }
}
