// UpdaterCheck's planner: the default job, and before its last step a folder made and a file of the old version's
// removed, which the default job knows nothing of. With "refuse" beside the new version it throws, and with "bad" it
// returns a job no updater reads: the old version then has to fall back on the default job. With "newer" it returns
// a job of a kind later than this kit's, which the old version has to leave to the new version's updater.xex.
using System;
using System.Collections.Generic;
using System.IO;

public static class UpdatePlanner
{
    public static string Plan(IReadOnlyDictionary<string, string> update)
    {
        string staged = Path.Combine(update["app"], update["staged"]);
        if (File.Exists(Path.Combine(staged, "refuse")))
            throw new InvalidOperationException("the planner was asked to refuse");
        if (File.Exists(Path.Combine(staged, "newer")))
            return "adk360-job 2\nswap\tdefault.xex\n";
        if (File.Exists(Path.Combine(staged, "bad")))
            return "adk360-job 1\nmove\t../outside\tinside\n";
        string[] lines = update["job"].TrimEnd('\n').Split('\n');
        var planned = new List<string>(lines);
        planned.Insert(lines.Length - 1, "mkdir\tplanned-from-" + update["from"] + "-on-" + update["platform"]);
        planned.Insert(lines.Length - 1, "delete\told-setting.txt");
        return string.Join("\n", planned) + "\n";
    }
}
