# Networking

.NET's own classes work on the console: `HttpClient`, sockets, `Dns`. Await them, and the frames go on while the app
waits:

```csharp
static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };

async Task Load()
{
    status.Text = "Loading…";
    try
    {
        await ConsoleClock.EnsureAsync().WaitAsync(TimeSpan.FromSeconds(10));   // below: HTTPS needs the right time
        status.Text = await http.GetStringAsync("https://example.com/");
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or TimeoutException)
    {
        status.Text = "Couldn't load: " + e.Message;
    }
}
```

After an `await` the code is on the UI thread again, so it can set a control's text. [NetworkApp](samples.md#networkapp)
is a whole app that does this; [WeatherApp](samples.md#weatherapp) reads JSON from a web service.

- **One `HttpClient`** for the whole app, not one a request, so that connections are used again.
- **JSON:** `JsonDocument` reads it with no reflection. Large answers are better parsed in `Task.Run`, off the UI thread.
- **Pictures:** `new Bitmap(stream)` decodes; do that in `Task.Run` too, and set the image's `Source` after the `await`.
- **Many downloads at once** share about 270 KB of the console's memory for what's received and not yet read
  ([Network memory](media.md#network-memory)): keep the sockets' default buffers, and read each steadily.
- **Video** over `https://` goes through a function of the app's own ([Callback I/O](media.md#callback-io)).

## HTTPS

.NET's `HttpClient` checks a server's certificate against the authorities in the app's `ssl\cert.pem`. The build puts
Mozilla's in every package (190 KB, from [curl.se](https://curl.se/docs/caextract.html)), so HTTPS works with nothing to set up.

- **Another file:** set `Adk360CertificateFile` in the project to its path, such as `<Adk360CertificateFile>Assets\cacert.pem</Adk360CertificateFile>`,
  or put it at `ssl\cert.pem` beside the project. It's a PEM file, and goes in the package as `ssl\cert.pem` whatever it's called.
- **A path with no file** is a warning in the build. The package then gets no certificate file, rather than the kit's, which
  may trust more than the app means to.
- **None:** `Adk360CertificateFile` set to `none` leaves the kit's out. An `ssl\cert.pem` the project copies to its own output is kept.
- **When it's missing on the console** (not copied, or deleted), no server is trusted. The first request that fails for it
  writes a line to the log and shows the console's message box, once a run.
- **The console's clock** has to be right too: certificates aren't valid before their first day. The kit
  [sets a wrong one](#the-consoles-clock).

```csharp
XboxApp.ShowsCertificateBox = false;                       // no box; the log still says it
XboxApp.CertificateText.Title = "Ei suojattua yhteyttä";   // the box's texts, in the app's language (CertificateText)
```

## The console's clock

A console with no working clock battery starts in the past after every power cut, and then every HTTPS request fails. So
`XboxApp.Run` checks the clock, and when it's older than the app's build it asks `time.windows.com` for the time and sets
the console's clock, in the background. It asks too, once a run, when a server's certificate is out of its dates, or an app's
own `RemoteCertificateValidationCallback` refuses one, for a clock that's behind some other way. One that's ahead isn't set back, as the time server's answer isn't signed and an expired certificate
would pass: the log says so, and the user sets it in the console's settings. Nothing is sent when the clock looks right, and a clock Xbox Live sets is left alone. The log
says what was done (`ConsoleClock: set to …`).

An app that loads over HTTPS as it starts waits for it, as a request made before it's done fails:

```csharp
await ConsoleClock.EnsureAsync();      // at once when the clock is fine; false when it couldn't be set
```

With no network that takes over two minutes to give up, so an app may stop waiting sooner:
`await ConsoleClock.EnsureAsync().WaitAsync(TimeSpan.FromSeconds(10))` throws a `TimeoutException`, and the kit goes on trying.

`ConsoleClock.SetsItself = false` before `XboxApp.Run` leaves the clock alone, for an app with a setting for it, say;
`EnsureAsync` still sets it when called.
