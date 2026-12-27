// NetworkApp's view: requests with .NET's HttpClient, awaited, so the frames go on while it waits: A over HTTPS, with the
// certificate authorities the build packages and the console's clock set first when it's wrong, and X over plain HTTP
// (docs/networking.md). Its layout is in MainView.Layout.cs.
using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia.Controls;

namespace NetworkApp;

sealed partial class MainView : UserControl
{
    const string Https = "https://example.com/", Http = "http://example.com/";

    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    bool fetching;

    public MainView(double seconds)
    {
        InitializeLayout();
        address.Text = "GET " + Https;
        AddHandler(GamePad.ButtonDownEvent, async (object _, GamePadButtonEventArgs e) =>
        {
            if (e.Button != GamePadButton.A && e.Button != GamePadButton.X)
                return;
            e.Handled = true;
            await Fetch(e.Button == GamePadButton.A ? Https : Http);
        });
        Focusable = true;
        FocusHelper.Focus(this);

        // In the XAML previewer and adk360-preview: an answer made up, and no fetch.
        if (Design.IsDesignMode)
        {
            status.Text = "200 OK: 1256 bytes in 180 ms";
            headers.Text = "Date: Sun, 13 Dec 2026 12:00:00 GMT\nContent-Type: text/html; charset=utf-8\nContent-Length: 1256";
        }
        else if (seconds > 0)
            Checks.Run(seconds, async () =>
            {
                Checks.Check("the page came back over HTTPS", await Fetch(Https), status.Text + " " + (headers.Text ?? "").Split('\n')[0]);
                Checks.Check("the page came back over HTTP", await Fetch(Http), status.Text);
            });
        else
            _ = Fetch(Https);
    }

    async Task<bool> Fetch(string url)
    {
        if (fetching)
            return false;
        fetching = true;
        address.Text = "GET " + url;
        status.Text = "Fetching…";
        headers.Text = "";
        var clock = Stopwatch.StartNew();
        try
        {
            // A certificate isn't valid before its first day, and a console without a clock battery starts in the past: the
            // kit sets such a clock from a time server, and this waits for it, not for long. With a right clock it's done at once.
            if (url == Https)
            {
                try
                {
                    await ConsoleClock.EnsureAsync().WaitAsync(TimeSpan.FromSeconds(10));
                }
                catch (TimeoutException)
                {
                    // The request then says what's wrong.
                }
                clock.Restart();
            }
            using HttpResponseMessage response = await Client.GetAsync(url);
            byte[] body = await response.Content.ReadAsByteArrayAsync();
            status.Text = $"{(int)response.StatusCode} {response.ReasonPhrase}: {body.Length} bytes in {clock.ElapsedMilliseconds} ms";
            headers.Text = string.Join(Environment.NewLine, response.Headers.Concat(response.Content.Headers).Take(10)
                .Select(h => $"{h.Key}: {string.Join(", ", h.Value)}"));
            return response.IsSuccessStatusCode;
        }
        catch (Exception e)
        {
            status.Text = $"Failed after {clock.ElapsedMilliseconds} ms";
            headers.Text = e.GetBaseException().Message;
            return false;
        }
        finally
        {
            fetching = false;
        }
    }
}
