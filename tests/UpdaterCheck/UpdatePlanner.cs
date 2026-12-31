// UpdaterCheck's own part of its planner, which the kit builds with its own (msbuild\planner\UpdatePlanner.cs) into
// updater\planner.dll: a folder made that tells the version the update came from, and what settles a version in.
using System.Collections.Generic;

public static partial class UpdatePlanner
{
    static partial void Change(IReadOnlyDictionary<string, string> update, ref string job) =>
        job += "mkdir\tkit-planner-from-" + update["from"] + "\n";

    // Settling in: a file an older version kept beside the program goes to where this one keeps it, and a folder this
    // one no longer has is removed. With "settle-busy" beside the app, a step that only updater.xex can do: the
    // running program moved aside and back.
    static partial void Settle(IReadOnlyDictionary<string, string> update, ref string job)
    {
        job += "?move\told-place.txt\tData/new-place.txt\nrmtree\tOldCache\nmkdir\tsettled-from-" + (update["from"].Length > 0 ? update["from"] : "nothing") + "\n";
        if (System.IO.File.Exists(System.IO.Path.Combine(update["app"], "settle-busy")))
            job += "move\tdefault.xex\tdefault.moved\nmove\tdefault.moved\tdefault.xex\n";
    }
}
