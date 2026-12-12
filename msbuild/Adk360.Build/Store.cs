// store <package> <out folder> --manifest <silverdash-app.json> [--version <version>]
//
// An app's release for the Silverdash360 store (docs/store.md): from a package (bin\Release\xbox, or a publish folder)
// and the developer's silverdash-app.json, the out folder gets the three assets a GitHub release carries:
//
//   <name>-<version>.zip   the package's files at its root, as Silverdash installs them in Apps\<folder>
//   silverdash-app.json    the developer's manifest, with version, format, package, launch, icon and screenshots
//                          filled in: version from --version (the build's), format xex, launch default.xex
//   the icon and screenshots the manifest names, by their file names
//
// The manifest names its icon and screenshots by paths from its own folder. What the store checks that the kit can
// check here, it checks: the fields' lengths and values, file names the console's drives take, the package's size and
// the pictures' sizes. The store's FORMAT.md is the whole of it.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

static class Store
{
    const long MaxUnpacked = 1L << 30;
    static readonly string[] Categories = { "apps", "games" };
    static readonly char[] BadNameChars = "\\/:*?\"<>|".ToCharArray();

    public static int Run(string[] args)
    {
        if (args.Length < 2)
            throw new ArgumentException("usage: adk360 store <package> <out folder> --manifest <silverdash-app.json> [--version <version>]");
        string package = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
        string manifestPath = null, version = null;
        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--manifest" when i + 1 < args.Length: manifestPath = args[++i]; break;
                case "--version" when i + 1 < args.Length: version = args[++i]; break;
                default: throw new ArgumentException($"store: unknown option {args[i]}");
            }
        }
        if (manifestPath == null)
            throw new ArgumentException("store: --manifest <silverdash-app.json> is needed");
        manifestPath = Path.GetFullPath(manifestPath);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException($"store: there's no {manifestPath}: write the app's silverdash-app.json (docs/store.md)");
        if (!File.Exists(Path.Combine(package, "default.xex")))
            throw new FileNotFoundException($"store: {package} isn't a package: it has no default.xex");

        JsonObject manifest = JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject
            ?? throw new InvalidDataException($"store: {manifestPath} isn't a JSON object");
        string folder = Path.GetDirectoryName(manifestPath);
        var problems = new List<string>();

        version ??= Text(manifest, "version");
        string name = Text(manifest, "name");
        manifest["schema"] = 1;
        manifest["version"] = version;
        manifest["format"] = "xex";
        manifest["launch"] = "default.xex";
        Check(problems, name, "name", 40);
        Check(problems, version, "version", 32);
        Check(problems, Text(manifest, "summary"), "summary", 80);
        Check(problems, Text(manifest, "description"), "description", 4000, false);
        Check(problems, Text(manifest, "needs"), "needs", 80, false);
        string category = Text(manifest, "category");
        if (!Categories.Contains(category))
            problems.Add($"category must be apps or games (an xex app), not {(category == null ? "missing" : category)}");
        string homepage = Text(manifest, "homepage");
        if (homepage != null && !homepage.StartsWith("https://", StringComparison.Ordinal))
            problems.Add("homepage must be an https:// address");

        // The pictures: copied beside the zip, named by their file names.
        var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string icon = Text(manifest, "icon");
        if (icon != null)
        {
            string path = Path.Combine(folder, icon);
            string problem = Picture(path, square: true, maxBytes: 1 << 20, pngOnly: true);
            if (problem != null)
                problems.Add($"icon {icon}: {problem}");
            manifest["icon"] = Copy(copies, path, problems);
        }
        if (manifest["screenshots"] is JsonArray shots)
        {
            if (shots.Count > 6)
                problems.Add("screenshots: 6 at most");
            var names = new JsonArray();
            foreach (JsonNode shot in shots)
            {
                string path = Path.Combine(folder, (string)shot);
                string problem = Picture(path, square: false, maxBytes: 2 << 20, pngOnly: false);
                if (problem != null)
                    problems.Add($"screenshot {(string)shot}: {problem}");
                names.Add(Copy(copies, path, problems));
            }
            manifest["screenshots"] = names;
        }

        string zipName = $"{Slug(name ?? "app")}-{version}.zip";
        manifest["package"] = zipName;
        if (copies.ContainsKey(zipName) || copies.ContainsKey("silverdash-app.json"))
            problems.Add("a picture has the name of the zip or the manifest");

        string[] files = Directory.GetFiles(package, "*", SearchOption.AllDirectories);
        long unpacked = 0;
        foreach (string file in files)
        {
            string relative = Path.GetRelativePath(package, file).Replace('\\', '/');
            foreach (string part in relative.Split('/'))
                if (part.Length > 42 || part.IndexOfAny(BadNameChars) >= 0)
                    problems.Add($"{relative}: the console's drives take names of up to 42 characters, without \\ / : * ? \" < > |");
            unpacked += new FileInfo(file).Length;
        }
        if (unpacked > MaxUnpacked)
            problems.Add($"the package is {unpacked >> 20} MB: 1 GB at most");

        if (problems.Count > 0)
            throw new InvalidDataException("store: " + string.Join(Environment.NewLine + "store: ", problems));

        // The out folder is new, empty, or a previous release's (its silverdash-app.json and files, no folders): only
        // then are its files replaced, so a mistyped path can't lose anything else.
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
        {
            if (!File.Exists(Path.Combine(output, "silverdash-app.json")) || Directory.EnumerateDirectories(output).Any())
                throw new IOException($"store: {output} isn't empty and isn't a previous release's folder: give a new or empty one");
            foreach (string old in Directory.GetFiles(output))
                File.Delete(old);
        }
        Directory.CreateDirectory(output);
        string zipPath = Path.Combine(output, zipName);
        using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            foreach (string file in files.OrderBy(f => f, StringComparer.Ordinal))
                zip.CreateEntryFromFile(file, Path.GetRelativePath(package, file).Replace('\\', '/'), CompressionLevel.Optimal);
        foreach (var (asset, source) in copies)
            File.Copy(source, Path.Combine(output, asset));
        var options = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        File.WriteAllText(Path.Combine(output, "silverdash-app.json"), manifest.ToJsonString(options).Replace("\r\n", "\n") + "\n",
            new UTF8Encoding(false));

        string sha;
        using (FileStream stream = File.OpenRead(zipPath))
            sha = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        Console.WriteLine($"{name} {version}: {output}");
        Console.WriteLine($"  {zipName}  {new FileInfo(zipPath).Length} bytes, {files.Length} files, {unpacked} unpacked, sha256 {sha}");
        Console.WriteLine("  silverdash-app.json");
        foreach (string asset in copies.Keys)
            Console.WriteLine($"  {asset}");
        return 0;
    }

    static string Text(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue(out string s) ? s : null;

    static void Check(List<string> problems, string value, string field, int max, bool required = true)
    {
        if (value == null || value.Trim().Length == 0)
        {
            if (required)
                problems.Add($"{field} is needed");
        }
        else if (value.Length > max)
            problems.Add($"{field} is {value.Length} characters: {max} at most");
    }

    static string Copy(Dictionary<string, string> copies, string path, List<string> problems)
    {
        string asset = Path.GetFileName(path);
        if (copies.TryGetValue(asset, out string other) && !string.Equals(other, path, StringComparison.OrdinalIgnoreCase))
            problems.Add($"two pictures are named {asset}");
        copies[asset] = path;
        return asset;
    }

    // The app's name as a file name: letters and digits, lower case, others as one '-'.
    static string Slug(string name)
    {
        var s = new StringBuilder();
        foreach (char c in name.ToLowerInvariant())
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
                s.Append(c);
            else if (s.Length > 0 && s[^1] != '-')
                s.Append('-');
        string slug = s.ToString().Trim('-');
        return slug.Length == 0 ? "app" : slug;
    }

    // A PNG's or JPEG's size, as the store checks it: an icon is a square PNG of 64 to 512 pixels.
    static string Picture(string path, bool square, int maxBytes, bool pngOnly)
    {
        if (!File.Exists(path))
            return "there's no such file";
        byte[] data = File.ReadAllBytes(path);
        if (data.Length > maxBytes)
            return $"{data.Length} bytes: {maxBytes >> 20} MB at most";
        int width, height;
        if (data.Length >= 24 && data.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 }))
        {
            width = data[16] << 24 | data[17] << 16 | data[18] << 8 | data[19];
            height = data[20] << 24 | data[21] << 16 | data[22] << 8 | data[23];
        }
        else if (!pngOnly && data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return null;
        else
            return pngOnly ? "must be a PNG" : "must be a PNG or a JPEG";
        if (square && (width != height || width < 64 || width > 512))
            return $"{width}x{height}: a square of 64 to 512 pixels";
        return null;
    }
}
