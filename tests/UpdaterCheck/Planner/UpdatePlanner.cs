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

    // The new version's own runner: the kit's UpdateJob, compiled into this assembly, run in the old version. It
    // leaves a mark in the updater folder, for the tests; with "runner-throws" beside the app it throws, and the old
    // version's runner has to do the job.
    public static string Run(IReadOnlyDictionary<string, string> update, Action<int, int, string> progress)
    {
        if (File.Exists(Path.Combine(update["app"], "runner-throws")))
            throw new InvalidOperationException("the runner was asked to throw");
        Adk360.Platform.UpdateJob job = Adk360.Platform.UpdateJob.Parse(File.ReadAllText(update["job"]));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(update["done"]), "ran-by-the-new-runner"), "");
        Adk360.Platform.UpdateRun run = job.Run(update["app"], update["done"], p => progress?.Invoke(p.Done, p.Steps, p.Step?.Name));
        return run.Finished ? null : run.Error ?? "a step failed";
    }
}
