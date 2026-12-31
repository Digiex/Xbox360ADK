// A new version of the app from its GitHub releases: found, downloaded, checked and unpacked, for AppUpdater to put
// in place. Optional: AppUpdater takes a new version from any folder, however it got there.
using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Adk360.Platform;

/// <summary>
/// A release of the app, as <see cref="ReleaseDownloader"/> found it.
/// </summary>
/// <param name="Tag">The release's tag, <c>v1.2.0</c> say.</param>
/// <param name="Version">The version the tag names; null when it names none.</param>
/// <param name="Prerelease">Marked as a pre-release.</param>
/// <param name="Notes">The release's text.</param>
/// <param name="AssetName">The name of the file to download.</param>
/// <param name="AssetUrl">Where it is.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="Sha256">Its SHA-256 in hex, when the release tells it; null otherwise.</param>
public sealed record AppRelease(string Tag, Version Version, bool Prerelease, string Notes,
    string AssetName, string AssetUrl, long Size, string Sha256);

/// <summary>
/// Finds, downloads and unpacks a new version of the app from the releases of a GitHub repository.
/// </summary>
/// <remarks>
/// <code>
/// var releases = new ReleaseDownloader("me/MyApp", name => name.EndsWith("-Xbox360.zip"));
/// AppRelease latest = await releases.Latest();
/// if (latest?.Version > running)
/// {
///     await releases.Download(latest, "/game:/_update.zip", (got, size) => Show(got, size));
///     await Task.Run(() => ReleaseDownloader.Unpack("/game:/_update.zip", "/game:/_update"));
///     File.Delete("/game:/_update.zip");
///     UpdateRun run = await Task.Run(() => AppUpdater.Apply("_update"));
/// }
/// </code>
/// <para>It talks to GitHub with .NET's <see cref="HttpClient"/> (the certificates in the app's <c>ssl\cert.pem</c>),
/// names no user and sends no token: GitHub answers some sixty such questions an hour from one address.</para>
/// </remarks>
public sealed class ReleaseDownloader
{
    readonly string repository;
    readonly Func<string, bool> asset;

    /// <summary>GitHub's API, without a closing slash. Another server that answers alike, for tests.</summary>
    public string Api { get; set; } = "https://api.github.com";

    /// <summary>The client the requests go through; one of the app's own takes its place.</summary>
    public HttpClient Http { get; set; } = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>How long a request may go without an answer or without more of the file.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(30);

    /// <param name="repository">The repository, <c>owner/name</c>.</param>
    /// <param name="asset">Picks the release's file to download by its name; the first that fits is taken.</param>
    public ReleaseDownloader(string repository, Func<string, bool> asset)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        ArgumentNullException.ThrowIfNull(asset);
        this.repository = repository;
        this.asset = asset;
    }

    /// <summary>
    /// The repository's latest release that has a file <c>asset</c> fits; null when there is none.
    /// </summary>
    /// <param name="prereleases">True takes pre-releases too: the newest of the last thirty releases by version.
    /// False asks for the one GitHub marks as latest.</param>
    /// <param name="cancel">Stops it.</param>
    /// <exception cref="HttpRequestException">GitHub couldn't be reached, or refused.</exception>
    public async Task<AppRelease> Latest(bool prereleases = false, CancellationToken cancel = default)
    {
        if (!prereleases)
            return await Get($"{Api}/repos/{repository}/releases/latest", cancel);
        using JsonDocument list = await Json($"{Api}/repos/{repository}/releases?per_page=30", cancel);
        AppRelease newest = null;
        if (list != null && list.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement element in list.RootElement.EnumerateArray())
            {
                AppRelease release = Read(element);
                if (release?.Version != null && (newest == null || release.Version > newest.Version))
                    newest = release;
            }
        }
        return newest;
    }

    /// <summary>The release with a tag; null when there is none, or it has no file <c>asset</c> fits.</summary>
    public Task<AppRelease> Tagged(string tag, CancellationToken cancel = default) =>
        Get($"{Api}/repos/{repository}/releases/tags/{Uri.EscapeDataString(tag)}", cancel);

    async Task<AppRelease> Get(string url, CancellationToken cancel)
    {
        using JsonDocument document = await Json(url, cancel);
        return document == null ? null : Read(document.RootElement);
    }

    HttpRequestMessage Request(string url, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        // GitHub's API turns away a request with no User-Agent.
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Adk360-Updater", "1"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        return request;
    }

    async Task<JsonDocument> Json(string url, CancellationToken cancel)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        patience.CancelAfter(Patience);
        using HttpRequestMessage request = Request(url, "application/vnd.github+json");
        using HttpResponseMessage response = await Http.SendAsync(request, patience.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        // A release's answer is some tens of kilobytes.
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(patience.Token);
        return JsonDocument.Parse(bytes);
    }

    AppRelease Read(JsonElement release)
    {
        if (release.ValueKind != JsonValueKind.Object || !release.TryGetProperty("tag_name", out JsonElement tagElement))
            return null;
        string tag = tagElement.GetString() ?? "";
        if (!release.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array)
            return null;
        foreach (JsonElement file in assets.EnumerateArray())
        {
            string name = Text(file, "name");
            string url = Text(file, "browser_download_url");
            if (name == null || url == null || !asset(name))
                continue;
            string digest = Text(file, "digest");
            return new AppRelease(tag, VersionOf(tag),
                release.TryGetProperty("prerelease", out JsonElement pre) && pre.ValueKind == JsonValueKind.True,
                Text(release, "body") ?? "", name, url,
                file.TryGetProperty("size", out JsonElement size) && size.TryGetInt64(out long bytes) ? bytes : -1,
                digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest.Substring(7).ToLowerInvariant() : null);
        }
        return null;
    }

    static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>The version a tag names: <c>v1.2.0</c> and <c>1.2.0-beta.1</c> are 1.2.0. Null when it names none.</summary>
    public static Version VersionOf(string tag)
    {
        string text = (tag ?? "").TrimStart('v', 'V');
        int end = text.IndexOfAny(new[] { '-', '+', ' ' });
        if (end >= 0)
            text = text.Substring(0, end);
        if (!text.Contains('.'))
            text += ".0";
        return System.Version.TryParse(text, out Version version) ? version : null;
    }

    /// <summary>
    /// Downloads a release's file to <paramref name="path"/>, written straight to the drive, and checks its size and,
    /// when the release tells it, its SHA-256.
    /// </summary>
    /// <param name="release">The release, from <see cref="Latest"/> or <see cref="Tagged"/>.</param>
    /// <param name="path">The file to write; one there is replaced. Deleted again when the download fails.</param>
    /// <param name="progress">Called as it goes with the bytes so far and the file's size, on whatever thread the
    /// download runs on.</param>
    /// <param name="cancel">Stops it.</param>
    /// <exception cref="InvalidDataException">What came isn't the file the release describes.</exception>
    /// <exception cref="HttpRequestException">The file couldn't be fetched.</exception>
    public async Task Download(AppRelease release, string path, Action<long, long> progress = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            patience.CancelAfter(Patience);
            using HttpRequestMessage request = Request(release.AssetUrl, "application/octet-stream");
            using HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, patience.Token);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long got = 0;
            using (Stream from = await response.Content.ReadAsStreamAsync(patience.Token))
            using (var to = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 256 << 10))
            {
                byte[] buffer = new byte[128 << 10];
                while (true)
                {
                    patience.CancelAfter(Patience);
                    int read = await from.ReadAsync(buffer, patience.Token);
                    if (read == 0)
                        break;
                    hash.AppendData(buffer, 0, read);
                    await to.WriteAsync(buffer.AsMemory(0, read), patience.Token);
                    got += read;
                    progress?.Invoke(got, release.Size);
                }
                to.Flush(true);
            }
            if (release.Size >= 0 && got != release.Size)
                throw new InvalidDataException($"{release.AssetName} came as {got} bytes, and the release says {release.Size}");
            string sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (release.Sha256 != null && sha256 != release.Sha256)
                throw new InvalidDataException($"{release.AssetName} isn't the file the release describes (SHA-256 {sha256})");
        }
        catch
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            throw;
        }
    }

    /// <summary>
    /// Unpacks a zip into <paramref name="folder"/>, which is emptied first.
    /// </summary>
    /// <param name="zip">The zip file.</param>
    /// <param name="folder">Where its files go: for <see cref="AppUpdater"/>, a folder inside the app's.</param>
    /// <param name="progress">Called before each file with the files done and their number.</param>
    /// <param name="maxNameBytes">The longest name the drive holds; the console's by default.</param>
    /// <exception cref="InvalidDataException">The zip has a file that would land outside <paramref name="folder"/>, or
    /// one with a name the drive can't hold: nothing is left half unpacked.</exception>
    public static void Unpack(string zip, string folder, Action<int, int> progress = null, int maxNameBytes = UpdateJob.ConsoleNameBytes)
    {
        ArgumentNullException.ThrowIfNull(zip);
        ArgumentException.ThrowIfNullOrEmpty(folder);
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(zip);
            // Every name before the first file is written.
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string path = entry.FullName.Replace('\\', '/').TrimEnd('/');
                if (path.Length == 0)
                    continue;
                foreach (string name in path.Split('/'))
                {
                    if (name.Length == 0 || name == "." || name == ".." || name.IndexOfAny(new[] { ':', '*', '?', '"', '<', '>', '|' }) >= 0)
                        throw new InvalidDataException($"the zip has a file that can't be unpacked: {entry.FullName}");
                    if (System.Text.Encoding.UTF8.GetByteCount(name) > maxNameBytes)
                        throw new InvalidDataException($"the zip has a name longer than the {maxNameBytes} bytes the drive holds: {name}");
                }
            }
            Directory.CreateDirectory(folder);
            int done = 0;
            byte[] buffer = new byte[128 << 10];
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                progress?.Invoke(done++, archive.Entries.Count);
                string relative = entry.FullName.Replace('\\', '/');
                if (relative.Length == 0)
                    continue;
                string path = Path.Combine(folder, relative.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));
                if (relative.EndsWith('/'))
                {
                    Directory.CreateDirectory(path);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using Stream from = entry.Open();
                using var to = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 256 << 10);
                long written = 0;
                for (int read; (read = from.Read(buffer, 0, buffer.Length)) > 0; written += read)
                    to.Write(buffer, 0, read);
                if (written != entry.Length)
                    throw new InvalidDataException($"{entry.FullName} unpacked to {written} bytes, and the zip says {entry.Length}");
            }
            progress?.Invoke(done, archive.Entries.Count);
        }
        catch
        {
            try
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            throw;
        }
    }
}
