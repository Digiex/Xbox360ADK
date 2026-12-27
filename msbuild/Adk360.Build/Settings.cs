// The kit's settings (adk360 configure; tools\Configure.ps1 and Config.ps1 read and write the same files): config.json
// at the root of a clone or a release, then config.json in the user's folder for the kit (Settings.UserFolder), where
// configure saves when the tool runs from a package (Adk360.Sdk, or the Adk360.Tool .NET tool) or with --user.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

static class Settings
{
    // Each setting, and what it's for.
    public static readonly (string Name, string Option, string For)[] All =
    {
        ("Xenia", "--xenia", "xenia-edge's executable (adk360 run; an AOT build downloads one if this isn't set)"),
        ("Devkit", "--devkit", "a devkit's or an XBDM console's address (adk360 devkit)"),
        ("Runtime", "--runtime", "a dotnet-runtime-xenon checkout, built (tools\\New-RuntimeProfile.ps1, in a clone)"),
        ("Xsdk", "--xsdk", "the xsdk checkout, as a path in WSL or on Linux (tools\\New-RuntimeProfile.ps1)"),
        ("WslDistro", "--wsl-distro", "the WSL distribution the runtime was built in (Windows only)"),
    };

    // %LOCALAPPDATA%\Adk360 on Windows, ~/.local/share/Adk360 on Linux, ~/Library/Application Support/Adk360 on macOS.
    public static string UserFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Adk360");

    public static string UserFile => Path.Combine(UserFolder, "config.json");

    // The kit's root when the tool runs from a clone or a release (a folder above it with tools\Configure.ps1 and
    // msbuild\Adk360.targets), else null.
    public static string KitRoot
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "msbuild", "Adk360.targets")) &&
                    File.Exists(Path.Combine(dir.FullName, "tools", "Configure.ps1")) &&
                    !File.Exists(Path.Combine(dir.FullName, ".nupkg.metadata")))
                    return dir.FullName;
            return null;
        }
    }

    static IEnumerable<string> Files()
    {
        if (KitRoot != null)
            yield return Path.Combine(KitRoot, "config.json");
        yield return UserFile;
    }

    static JsonObject Read(string file)
    {
        if (!File.Exists(file))
            return null;
        // Windows PowerShell's Set-Content -Encoding utf8 writes a byte order mark.
        string text = File.ReadAllText(file).TrimStart('﻿');
        return JsonNode.Parse(text) as JsonObject;
    }

    public static string Get(string name)
    {
        foreach (string file in Files())
            if (Read(file)?[name] is JsonValue value && value.ToString() is { Length: > 0 } text)
                return text;
        return null;
    }

    public static string Require(string name)
    {
        string value = Get(name);
        if (value != null)
            return value;
        string option = All.First(s => s.Name == name).Option;
        throw new InvalidOperationException($"{name} isn't set: run adk360 configure {option} <value> (docs/nuget.md)");
    }

    // adk360 configure [--user] [--<setting> <value>]...: saves each setting given, keeps the others, then lists them.
    public static int Configure(string[] args)
    {
        bool user = args.Contains("--user") || KitRoot == null;
        string file = user ? UserFile : Path.Combine(KitRoot, "config.json");
        JsonObject config = Read(file) ?? new JsonObject();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--user")
                continue;
            var setting = All.FirstOrDefault(s => s.Option == args[i]);
            if (setting.Name == null || i + 1 >= args.Length)
                throw new ArgumentException($"configure: unknown option or no value: {args[i]} (options: --user, {string.Join(", ", All.Select(s => s.Option))})");
            string value = args[++i];
            if (setting.Name == "Xenia" && !File.Exists(value))
                throw new FileNotFoundException($"no xenia at {value}");
            config[setting.Name] = value;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"settings in {file}");
        foreach (var (name, _, what) in All)
            Console.WriteLine($"{name,-10} {Get(name) ?? "not set: " + what}");
        return 0;
    }
}
