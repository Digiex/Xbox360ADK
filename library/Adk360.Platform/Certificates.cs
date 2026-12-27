// HTTPS checks a server's certificate against the authorities in game:\ssl\cert.pem, where the host's OpenSSL looks. The
// build puts Mozilla's there (Adk360CertificateFile, msbuild\Adk360.targets). Without the file .NET trusts no server, and
// all that comes of it is an exception the app may show as "no connection", or not at all. So the kit says it: in the log,
// and once a run in the console's message box.
//
// A certificate out of its dates is ConsoleClock's, which asks for the time.
//
// It sees the exception as it's thrown (AppDomain.FirstChanceException), whether or not the app catches it: nothing runs
// until something throws. An app that takes such certificates itself, in a validation callback, throws none and gets no box.
using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Adk360.Platform;

/// <summary>
/// The texts of the message box the kit shows when HTTPS failed because the app has no certificate file
/// (<see cref="XboxApp.CertificateText"/>), in English by default: an app sets its own language's.
/// </summary>
/// <remarks>
/// The console's box takes 42 characters of title and 383 of text: what's longer is cut.
/// </remarks>
public sealed class CertificateText
{
    /// <summary>
    /// The box's title.
    /// </summary>
    public string Title { get; set; } = "No secure connections";
    /// <summary>
    /// The box's text; <c>{0}</c> is the missing file.
    /// </summary>
    public string Text { get; set; } = "The app can't connect securely (HTTPS), because its certificate file is missing: {0}\n" +
        "Copy all of the app's files to the console again.";
    /// <summary>
    /// The box's one button.
    /// </summary>
    public string Button { get; set; } = "OK";
}

static class Certificates
{
    // Where the host's OpenSSL looks (its OPENSSLDIR is /game:/ssl), unless these variables, OpenSSL's own, say otherwise
    // (an env: line in app.txt).
    static string File => Environment.GetEnvironmentVariable("SSL_CERT_FILE") is { Length: > 0 } file ? file : "/game:/ssl/cert.pem";
    static string Folder => Environment.GetEnvironmentVariable("SSL_CERT_DIR") is { Length: > 0 } folder ? folder : "/game:/ssl/certs";

    static int told;
    // The missing file, for the box, until the frame loop shows it (XboxApp).
    static string missing;

    public static void Watch() => AppDomain.CurrentDomain.FirstChanceException += OnThrown;

    public static void Unwatch() => AppDomain.CurrentDomain.FirstChanceException -= OnThrown;

    // On the thread that throws, before anything catches it.
    static void OnThrown(object sender, FirstChanceExceptionEventArgs e)
    {
        // By name: the type itself would load its assembly for every app's first exception of any kind.
        if (e.Exception.GetType().FullName != "System.Security.Authentication.AuthenticationException")
            return;
        try
        {
            // Out of its dates: the console's clock may be what's wrong.
            // An app with a validation callback of its own gets no reason in the message: it may be that.
            if (e.Exception.Message.Contains("NotTimeValid") || e.Exception.Message.Contains("RemoteCertificateValidationCallback") ||
                ConsoleClock.IsWrong)
                ConsoleClock.OnCertificateDates();
            if (told != 0 || !IsUntrusted(e.Exception.Message) || HasAny() || Interlocked.Exchange(ref told, 1) != 0)
                return;
            string shown = File.Replace("/game:/", @"game:\").Replace('/', '\\');
            Console.WriteLine($"XboxApp: HTTPS failed: no certificate file at {shown}, so no server is trusted (Adk360CertificateFile, docs/getting-started.md)");
            // Not through the dispatcher: before Avalonia is set up, it would become this thread's, and the app couldn't start.
            if (XboxApp.ShowsCertificateBox)
                Volatile.Write(ref missing, shown);
        }
        catch (Exception x)
        {
            Console.WriteLine($"XboxApp: the certificate box: {x.Message}");
        }
    }

    // SslStream's messages: the chain's errors by name, or that the app's own callback said no, which it does to a
    // chain that ends in nothing trusted.
    static bool IsUntrusted(string message) =>
        message.Contains("UntrustedRoot") || message.Contains("PartialChain") || message.Contains("RemoteCertificateValidationCallback");

    static bool HasAny() => new FileInfo(File) is { Exists: true, Length: > 0 } ||
        (Directory.Exists(Folder) && Directory.EnumerateFiles(Folder).Any());

    // On the UI thread, once a frame: shows the box if it's wanted.
    public static void ShowIfMissing()
    {
        if (Volatile.Read(ref missing) != null && Interlocked.Exchange(ref missing, null) is { } file)
            Dispatcher.UIThread.Post(() => _ = Show(file));
    }

    static Task Show(string file)
    {
        CertificateText text = XboxApp.CertificateText;
        return XboxApp.ShowBox(text.Title, string.Format(text.Text, file), text.Button, "the certificate box");
    }
}
