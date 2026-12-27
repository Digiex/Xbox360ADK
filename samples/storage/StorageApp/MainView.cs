// StorageApp's view: files with .NET's System.IO. The app's folder (the one default.xex is in) is game:, which .NET
// names /game:/ (AppContext.BaseDirectory). It is writable when the app runs from the hard drive or a USB stick, not
// from a disc. Its layout is in MainView.Layout.cs.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Input;
using Avalonia.Controls;

namespace StorageApp;

sealed partial class MainView : UserControl
{
    static readonly string Data = Path.Combine(AppContext.BaseDirectory, "data");
    static readonly string CountFile = Path.Combine(Data, "launches.txt");
    static readonly string NotesFile = Path.Combine(Data, "notes.txt");

    static readonly string[] Drives = { "/hdd:/", "/usb0:/", "/usb1:/", "/usb2:/", "/mu0:/", "/mu1:/", "/dvd:/" };

    readonly int count;

    public MainView(double seconds)
    {
        InitializeLayout();
        folder.Text = "The app's folder: " + AppContext.BaseDirectory;
        Console.WriteLine("StorageApp: " + folder.Text);
        // In the XAML previewer and adk360-preview: sample text, and nothing written.
        if (Design.IsDesignMode)
        {
            drives.Text = "Other drives: /hdd:/ (52.3 GB free), /usb0:/ (7.1 GB free)";
            launches.Text = "Launch number 3.";
            notes.Text = "A pressed at 2026-12-13 12:00:00\nA pressed at 2026-12-13 12:00:05";
            return;
        }
        try
        {
            Directory.CreateDirectory(Data);
            count = (File.Exists(CountFile) && int.TryParse(File.ReadAllText(CountFile), out int n) ? n : 0) + 1;
            File.WriteAllText(CountFile, count.ToString());
            launches.Text = count == 1 ? "The first launch." : $"Launch number {count}.";
        }
        catch (Exception e)
        {
            launches.Text = "Can't write here: " + e.Message;
        }
        ShowNotes();
        ShowDrives();

        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
        {
            if (e.Button == GamePadButton.A)
                AddNote();
            else if (e.Button == GamePadButton.X)
                File.Delete(NotesFile);
            else
                return;
            ShowNotes();
            e.Handled = true;
        });
        Focusable = true;
        FocusHelper.Focus(this);

        if (seconds > 0)
            Checks.Run(seconds, async () =>
            {
                Checks.Check("the launch count was kept", File.Exists(CountFile) && File.ReadAllText(CountFile) == count.ToString(), launches.Text);
                int before = Lines().Length;
                Checks.Press(GamePadButton.A);
                await Checks.Wait(200);
                Checks.Check("A adds a line to notes.txt", Lines().Length == before + 1, Lines().LastOrDefault() ?? "");
            });
    }

    // The drives there are now. .NET's DriveInfo.GetDrives finds none on the console, so each is asked by its name; in
    // xenia there's only the app's own, /game:/. Off the UI thread, as a drive may have to spin up first.
    async void ShowDrives()
    {
        string[] found = await Task.Run(() => Drives.Where(Directory.Exists).Select(Describe).ToArray());
        drives.Text = found.Length == 0 ? "No other drives here." : "Other drives: " + string.Join(", ", found);
        Console.WriteLine("StorageApp: " + drives.Text);
    }

    static string Describe(string drive)
    {
        try
        {
            return $"{drive} ({new DriveInfo(drive).AvailableFreeSpace / 1e9:0.0} GB free)";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return drive;
        }
    }

    static string[] Lines() => File.Exists(NotesFile) ? File.ReadAllLines(NotesFile) : Array.Empty<string>();

    static void AddNote() => File.AppendAllText(NotesFile, $"A pressed at {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}");

    void ShowNotes()
    {
        string[] lines = Lines();
        notes.Text = lines.Length == 0 ? "No notes yet." : string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - 8)));
    }
}
