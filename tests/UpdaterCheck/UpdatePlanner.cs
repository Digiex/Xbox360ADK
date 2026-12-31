// UpdaterCheck's own part of its planner, which the kit builds with its own (msbuild\planner\UpdatePlanner.cs) into
// updater\planner.dll: a folder made that tells the version the update came from.
using System.Collections.Generic;

public static partial class UpdatePlanner
{
    static partial void Change(IReadOnlyDictionary<string, string> update, ref string job) =>
        job += "mkdir\tkit-planner-from-" + update["from"] + "\n";
}
