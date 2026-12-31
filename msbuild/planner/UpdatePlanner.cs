// The planner the kit builds into every app with Adk360Updater, as updater\planner.dll: this file and the kit's job
// reader and runner (UpdateJob.cs), and the app's own UpdatePlanner.cs when it has one. The version *before* the one
// it is packaged with loads it and has it plan and run the update (AppUpdater), so a version's updates are done by its
// own reader and runner, whatever kit the version before was built with. Nothing here uses anything but .NET.
using System;
using System.Collections.Generic;
using System.IO;
using Adk360.Platform;

/// <summary>
/// An update's planner and runner, loaded by the version of the app that is being updated.
/// </summary>
public static partial class UpdatePlanner
{
    /// <summary>What the methods here take and return, for the version that loads them to tell.</summary>
    public const int Contract = 1;

    /// <summary>
    /// The update's job as text: the default job (<c>update["job"]</c>), as the app's own
    /// <c>UpdatePlanner.cs</c> changed it.
    /// </summary>
    public static string Plan(IReadOnlyDictionary<string, string> update)
    {
        string job = update["job"];
        Change(update, ref job);
        return job;
    }

    // The app's part, in its UpdatePlanner.cs:
    //     public static partial class UpdatePlanner
    //     {
    //         static partial void Change(IReadOnlyDictionary<string, string> update, ref string job) => job += "delete\told.txt\n";
    //     }
    static partial void Change(IReadOnlyDictionary<string, string> update, ref string job);

    /// <summary>
    /// The job that settles this version in on its first start (<c>AppUpdater.Settle</c>), however it got there:
    /// the kit's (<c>update["job"]</c>, which moves an older version's assemblies away), as the app's own
    /// <c>UpdatePlanner.cs</c> changed it. <c>update["from"]</c> is the version that settled in last, empty when
    /// that isn't known. Its steps have to bear being done twice.
    /// </summary>
    public static string Settle(IReadOnlyDictionary<string, string> update)
    {
        string job = update["job"];
        Settle(update, ref job);
        return job;
    }

    // The app's part, as Change above:
    //     static partial void Settle(IReadOnlyDictionary<string, string> update, ref string job) => job += "rmtree\tOldCache\n";
    static partial void Settle(IReadOnlyDictionary<string, string> update, ref string job);

    /// <summary>
    /// Does the job in <c>update["job"]</c> from the step <c>update["done"]</c> counts to. Null when every step is
    /// done, or else what stopped it.
    /// </summary>
    public static string Run(IReadOnlyDictionary<string, string> update, Action<int, int, string> progress)
    {
        UpdateJob job = UpdateJob.Parse(File.ReadAllText(update["job"]));
        UpdateRun run = job.Run(update["app"], update["done"], p => progress?.Invoke(p.Done, p.Steps, p.Step?.Name));
        return run.Finished ? null : run.Error ?? "a step failed";
    }
}
