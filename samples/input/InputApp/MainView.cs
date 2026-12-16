// InputApp's view: takes the controllers' routed events and shows them. The events go to the focused element and
// bubble up, so the view, focused, sees them all. Any of the four controllers drives it; each event's UserIndex says
// which. The media remote, a USB keyboard and a chatpad show too: the remote's and the keys' buttons light the
// controller's, a media button and a typed character are named under them. Its layout is in MainView.Layout.cs.
using Adk360.Controls;
using Adk360.Input;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;

namespace InputApp;

sealed partial class MainView : UserControl
{
    public MainView(double seconds)
    {
        InitializeLayout();
        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
        {
            keys[e.Button].Background = Palette.Accent;
            lastEvent.Text = $"{e.Button} down{(e.IsRepeat ? " (repeat)" : "")}{On(e.UserIndex)}";
        });
        AddHandler(GamePad.ButtonUpEvent, (object _, GamePadButtonEventArgs e) =>
        {
            keys[e.Button].Background = Palette.Panel;
            lastEvent.Text = $"{e.Button} up{On(e.UserIndex)}";
        });
        AddHandler(GamePad.ThumbStickMovedEvent, (object _, GamePadThumbStickMovedEventArgs e) =>
        {
            // Right and up are positive; the canvas's y grows downwards.
            Ellipse dot = e.Side == GamePadSide.Left ? leftDot : rightDot;
            double room = (PadSize - DotSize) / 2;
            Canvas.SetLeft(dot, room + e.XPosition * room);
            Canvas.SetTop(dot, room - e.YPosition * room);
            lastEvent.Text = $"{e.Side} stick at {e.XPosition:0.00}, {e.YPosition:0.00}{On(e.UserIndex)}";
        });
        AddHandler(GamePad.TriggerMovedEvent, (object _, GamePadTriggerMovedEventArgs e) =>
        {
            (e.Side == GamePadSide.Left ? leftBar : rightBar).Height = e.Position * BarHeight;
            lastEvent.Text = $"{e.Side} trigger at {e.Position:0.00}{On(e.UserIndex)}";
        });
        AddHandler(GamePad.MediaCommandEvent, (object _, GamePadMediaCommandEventArgs e) =>
            lastEvent.Text = $"{e.Command}{(e.IsRepeat ? " (repeat)" : "")}");
        TextInput += (_, e) => lastEvent.Text = $"typed \"{e.Text}\"";
        Focusable = true;
        FocusHelper.Focus(this);

        if (seconds > 0)
            Checks.Run(seconds, async () =>
            {
                Checks.Check("the view has the focus", IsFocused);
                RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, GamePadButton.X, false));
                await Checks.Wait(200);
                Checks.Check("X lights while held", keys[GamePadButton.X].Background == Palette.Accent, lastEvent.Text);
                RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonUpEvent, GamePadButton.X, false));
                await Checks.Wait(200);
                Checks.Check("X goes out when let go", keys[GamePadButton.X].Background == Palette.Panel, lastEvent.Text);
                RaiseEvent(new GamePadThumbStickMovedEventArgs(GamePadSide.Left, 1, 0));
                await Checks.Wait(200);
                Checks.Check("the left stick moves its dot right", Canvas.GetLeft(leftDot) > (PadSize - DotSize) / 2, lastEvent.Text);
                RaiseEvent(new GamePadTriggerMovedEventArgs(GamePadSide.Right, 0.5));
                await Checks.Wait(200);
                Checks.Check("RT fills half its bar", rightBar.Height == BarHeight / 2, lastEvent.Text);
                RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, GamePadButton.A, false) { UserIndex = 2 });
                await Checks.Wait(200);
                Checks.Check("a press says its controller", lastEvent.Text == "A down on controller 3", lastEvent.Text);
                RaiseEvent(new GamePadMediaCommandEventArgs(MediaCommand.Play));
                await Checks.Wait(200);
                Checks.Check("a media button says its name", lastEvent.Text == "Play", lastEvent.Text);
                // Which slots have a controller: a slot without one reads as not connected, and none can be read off
                // the console.
                for (int user = 0; user < GamePadInputs.Count; user++)
                    System.Console.WriteLine($"InputApp: controller {user + 1} {(GamePadInput.ReadController(user, out _) ? "connected" : "not connected")}");
            });
    }

    // Which controller an event came from, 1 to 4 as the ring of light numbers them; nothing for one raised by code.
    static string On(int userIndex) => userIndex >= 0 ? $" on controller {userIndex + 1}" : "";
}
