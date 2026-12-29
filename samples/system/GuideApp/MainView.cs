// GuideApp's view: opens XAM's message box and keyboard and shows its popup (Guide), and the kit's OverlayDialog beside them. XAM draws its
// dialogs over the app and takes the controller while they're up; the app goes on drawing underneath. Guide's calls
// are tasks, answered when the dialog closes. Then what else the console tells an app: its language and region, a right clock, and
// starting the app again. Its layout is in MainView.Layout.cs.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Platform;
using Avalonia.Controls;
using Avalonia.Layout;

namespace GuideApp;

// An action's tile: its name and what opens.
sealed class ActionTiles : TileTemplateBase
{
    public override Control Create(object item)
    {
        var (title, detail) = ((string, string))item;
        Grid tile = NewTile(Palette.Panel);
        tile.Children.Add(new StackPanel
        {
            Margin = new Avalonia.Thickness(14),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Palette.TextBlock(title, 24, Palette.Text), Palette.TextBlock(detail, 15, Palette.SubText) },
        });
        return Finish(tile);
    }
}

sealed partial class MainView : UserControl
{
    static readonly NotificationPosition[] corners =
    {
        NotificationPosition.TopRight, NotificationPosition.BottomRight, NotificationPosition.BottomLeft, NotificationPosition.TopLeft,
    };
    int notifications;

    public MainView(double seconds)
    {
        InitializeLayout();
        // In the XAML previewer and adk360-preview, as on the console: XAM isn't on the PC.
        available.Text = Guide.IsAvailable || Design.IsDesignMode ? "XAM's dialogs are there." : "XAM isn't there: Guide's calls fail.";
        actions.TileTemplate = new ActionTiles();
        actions.Items = new List<object>
        {
            ("Message box", "Guide.ShowMessageBoxAsync"),
            ("Keyboard", "Guide.ShowKeyboardAsync"),
            ("Overlay dialog", "OverlayDialog.ShowAsync"),
            ("Notification", "Guide.ShowNotification"),
            ("Language", "ConsoleLanguage"),
            ("Clock", "ConsoleClock.EnsureAsync"),
            ("Start again", "XboxApp.Restart"),
        };
        actions.ItemInvoked += async (_, _) => await Open(actions.SelectedIndex);
        FocusHelper.Focus(actions);

        if (seconds > 0)
            Checks.Run(seconds, async () =>
            {
                // The overlay is the app's own, so the check can answer it; XAM's dialogs wait for a person.
                actions.SelectedIndex = 2;
                Task open = Open(2);
                await Checks.Wait(500);
                Checks.Check("the overlay dialog is up", OverlayDialog.Current != null);
                Checks.Press(Adk360.Input.GamePadButton.A);
                await open;
                Checks.Check("A answers it", answer.Text == "Overlay dialog: Yes", answer.Text);
                await Open(3);
                Checks.Check("XAM takes a notification", answer.Text == "Notification: shown, TopRight", answer.Text);
                await Open(4);
                Checks.Check("the console's language", ConsoleLanguage.Language.Length > 0 && answer.Text.StartsWith("Language"), answer.Text);
                await Open(5);
                Checks.Check("the clock is right", answer.Text.StartsWith("Clock: right"), answer.Text);
                actions.SelectedIndex = 6;
                open = Open(6);
                await Checks.Wait(500);
                Checks.Press(Adk360.Input.GamePadButton.B);
                await open;
                Checks.Check("B on 'Start again?' stays", answer.Text == "Start again: stayed", answer.Text);
                Checks.Check("Guide says whether XAM is there", true, available.Text);
            });
    }

    async Task Open(int which)
    {
        try
        {
            switch (which)
            {
                case 0:
                    int? pressed = await Guide.ShowMessageBoxAsync("GuideApp", "XAM's message box, over the app.", new[] { "First", "Second", "Third" },
                        icon: MessageBoxIcon.Warning);
                    answer.Text = pressed == null ? "Message box: cancelled" : $"Message box: button {pressed}";
                    break;
                case 1:
                    string text = await Guide.ShowKeyboardAsync("GuideApp", "Type anything.", "hello");
                    answer.Text = text == null ? "Keyboard: cancelled" : $"Keyboard: \"{text}\"";
                    break;
                case 3:
                    // A corner further each time: the console keeps the position for the popups after it too.
                    var position = corners[notifications++ % corners.Length];
                    answer.Text = Guide.ShowNotification("GuideApp: a notification", position)
                        ? $"Notification: shown, {position}" : "Notification: not shown";
                    break;
                case 4:
                    // The console's language and region, and the best of the languages an app has: its texts' language.
                    answer.Text = $"Language: the console's menus are in {ConsoleLanguage.Language}, its region is {ConsoleLanguage.Region}; " +
                        $"of en, fi and pt-BR this app would use {ConsoleLanguage.Choose(new[] { "en", "fi", "pt-BR" })}";
                    break;
                case 5:
                    // Sets a clock that's older than the app from a time server; at once when there's nothing to do.
                    answer.Text = "Clock: checking…";
                    bool right = await ConsoleClock.EnsureAsync();
                    answer.Text = $"Clock: {(right ? "right" : "couldn't be set")}, {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC";
                    break;
                case 6:
                    // Ends the app and starts it again. Nothing after XboxApp.Run in Main runs: save first.
                    if (await OverlayDialog.ShowAsync("Start again?", "The app ends and starts again.", new[] { "Start again", "Stay" }, focusButton: 1) == 0)
                        XboxApp.Restart();
                    answer.Text = "Start again: stayed";
                    break;
                default:
                    int? chosen = await OverlayDialog.ShowAsync("GuideApp", "The kit's dialog, drawn by the app.", new[] { "Yes", "No" });
                    answer.Text = chosen == null ? "Overlay dialog: cancelled" : $"Overlay dialog: {(chosen == 0 ? "Yes" : "No")}";
                    break;
            }
        }
        catch (GuideAlreadyVisibleException)
        {
            answer.Text = "The Guide is already open.";
        }
        FocusHelper.Focus(actions);
    }
}
