// ImagesApp's view: reads the picture beside the app, once on the UI thread and once on a thread of its own (a large
// picture decoded on the UI thread holds up the frames while it decodes), and fills the placeholders. Its layout is in
// MainView.Layout.cs.
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Adk360.Controls;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace ImagesApp;

sealed partial class MainView : UserControl
{
    static readonly string PicturePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "picture.png");

    public MainView(double seconds)
    {
        InitializeLayout();
        fromFile.Source = new Bitmap(PicturePath);
        for (uint seed = 0; seed < 12; seed++)
            placeholders.Children.Add(new Rectangle { Width = 56, Height = 46, Fill = Palette.PlaceholderBrush(seed) });

        // A Bitmap can be made on any thread; the Image that shows it is the UI thread's.
        var clock = Stopwatch.StartNew();
        Task.Run(() => new Bitmap(PicturePath)).ContinueWith(task => Dispatcher.UIThread.Post(() =>
        {
            if (task.IsFaulted)
            {
                threadNote.Text = "failed: " + task.Exception.InnerException.Message;
                return;
            }
            fromThread.Source = task.Result;
            threadNote.Text = $"Task.Run(() => new Bitmap(path)): in {clock.ElapsedMilliseconds} ms";
        }));

        if (seconds > 0)
            Checks.Run(seconds, async () =>
            {
                await Checks.Wait(2000);
                Checks.Check("the PNG read from Assets", fromFile.Source is Bitmap b && b.PixelSize.Width == 320, fromFile.Source?.ToString() ?? "none");
                Checks.Check("the PNG decoded on a thread", fromThread.Source is Bitmap, threadNote.Text);
                Checks.Check("the gradient has its bitmap", gradient.Bitmap != null);
            });
    }
}
