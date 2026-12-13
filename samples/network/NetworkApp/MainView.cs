// NetworkApp's view: an HTTP request with .NET's HttpClient, made on the thread pool and awaited, so the frames go on
// while it waits. The address is plain HTTP; HTTPS needs the certificate authorities where OpenSSL looks for them,
// game:\ssl\cert.pem (Silverdash360 ships Mozilla's). Its layout is in MainView.Layout.cs.
using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Input;
using Avalonia.Controls;

namespace NetworkApp;

sealed partial class MainView : UserControl
{
    const string Address = "http://example.com/";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    bool fetching;

    public MainView(double seconds)
    {
        InitializeLayout();
        address.Text = "GET " + Address;
        AddHandler(GamePad.ButtonDownEvent, async (object _, GamePadButtonEventArgs e) =>
        {
            if (e.Button != GamePadButton.A)
                return;
            e.Handled = true;
            await Fetch();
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
                bool ok = await Fetch();
                Checks.Check("the page came back", ok, status.Text);
            });
        else
            _ = Fetch();
    }

    async Task<bool> Fetch()
    {
        if (fetching)
            return false;
        fetching = true;
        status.Text = "Fetching…";
        headers.Text = "";
        var clock = Stopwatch.StartNew();
        try
        {
            using HttpResponseMessage response = await Http.GetAsync(Address);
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
