// FormApp's view: a TabControl with a page of Avalonia's controls, a page of text and a page of the controls that take
// SimpleTheme's templates (MorePage.cs). Every control is an ordinary
// Avalonia one, with nothing set for the controller: XboxTheme draws it and PadKeys works it.
using System.Linq;
using Adk360.Controls;
using Adk360.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace FormApp;

public class MainView : UserControl
{
    readonly Button press = new() { Content = "Press me" };
    readonly ToggleButton toggle = new() { Content = "Toggle" };
    readonly CheckBox subtitles = new() { Content = "Subtitles" };
    readonly RadioButton stereo = new() { Content = "Stereo", GroupName = "sound", IsChecked = true };
    readonly RadioButton surround = new() { Content = "Surround", GroupName = "sound" };
    readonly ToggleSwitch saver = new() { Content = "Screen saver", OnContent = "On", OffContent = "Off" };
    readonly Slider volume = new() { Minimum = 0, Maximum = 100, Value = 40, SmallChange = 5 };
    readonly ProgressBar level = new() { Minimum = 0, Maximum = 100, Height = 10 };
    readonly ComboBox quality = new() { ItemsSource = new[] { "Low", "Medium", "High" }, PlaceholderText = "Quality", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBox name = new() { PlaceholderText = "Your name", MaxLength = 24 };
    readonly Expander more = new() { Header = "More", Content = Text("An Expander's content shows while it's open.", Palette.SubText) };
    readonly ListBox list = new() { ItemsSource = Enumerable.Range(1, 12).Select(i => $"Row {i}").ToArray(), Height = 190 };
    readonly TabControl tabs = new();
    MorePage morePage;
    readonly TextBlock said = Text("Nothing pressed yet.", Palette.SubText);
    int presses;

    public MainView(double seconds)
    {
        press.Click += (_, _) => said.Text = $"Pressed {++presses} time{(presses == 1 ? "" : "s")}.";
        volume.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty)
                level.Value = volume.Value;
        };
        level.Value = volume.Value;

        var left = new StackPanel
        {
            Spacing = 10, Width = 470,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 10,
                    Children = { press, toggle, new Button { Content = "Disabled", IsEnabled = false } },
                },
                said, subtitles, stereo, surround, saver,
                new HeaderedContentControl { Header = "Volume", Content = volume },
                level,
                new ProgressBar { IsIndeterminate = true, Height = 10 },
            },
        };
        var right = new StackPanel
        {
            Spacing = 10, Width = 470, Margin = new Thickness(60, 0, 0, 0),
            Children = { quality, name, more, new Separator(), list },
        };
        tabs.Items.Add(new TabItem
        {
            Header = "Controls",
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } },
        });
        tabs.Items.Add(new TabItem
        {
            Header = "About",
            Content = Text("Every control on the first page is one of Avalonia's own, drawn by XboxTheme.\n" +
                "The D-pad moves between them, A presses or opens, B closes.", Palette.Text),
        });

        // The third page is made when it's first shown: its controls take SimpleTheme's templates, and XboxTheme makes
        // SimpleTheme when the first of them joins the page, not at the app's start.
        var moreHolder = new ContentControl();
        var moreTab = new TabItem { Header = "More", Content = moreHolder };
        tabs.Items.Add(moreTab);
        tabs.SelectionChanged += (_, _) =>
        {
            if (tabs.SelectedItem == moreTab)
                moreHolder.Content ??= morePage = new MorePage();
        };

        Content = new DockPanel
        {
            Margin = new Thickness(96, 54),
            Children = { Docked(Text("D-pad move   A press   B close   BACK and START leave", Palette.SubText), Dock.Bottom), tabs },
        };
        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
        {
            if (e.Button is GamePadButton.Back or GamePadButton.Start)
                Adk360.Platform.XboxApp.Exit(0);
        });
        FocusHelper.Focus(press);

        if (seconds > 0)
            Checks.Run(seconds, Check);
    }

    static TextBlock Text(string text, IBrush brush) => new() { Text = text, Foreground = brush, TextWrapping = TextWrapping.Wrap };

    static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    // The part of a control that takes the focus: a NumericUpDown's TextBox, a DatePicker's button.
    static Control Inner(Control control) => control.GetVisualDescendants().OfType<Control>().First(part => part.Focusable);

    // Gives it the focus and waits until it has it: a page just shown takes it a frame or two later.
    async System.Threading.Tasks.Task Focus(Control control)
    {
        FocusHelper.Focus(control);
        for (int i = 0; i < 60 && Focused != control; i++)
            await Checks.Wait(50);
    }

    object Focused => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();

    async System.Threading.Tasks.Task Check()
    {
        Control[] drawn = { press, toggle, subtitles, stereo, saver, volume, level, quality, name, more, list, tabs };
        Checks.Check("every control has its template", drawn.All(c => c.GetVisualChildren().Any()),
            string.Join(" ", drawn.Where(c => !c.GetVisualChildren().Any()).Select(c => c.GetType().Name)));

        await Checks.Press(GamePadButton.A);
        Checks.Check("A presses a Button", presses == 1);
        await Checks.Press(GamePadButton.DPadRight);
        Checks.Check("the D-pad moves the focus to the right", Focused == toggle, $"{Focused}");
        await Checks.Press(GamePadButton.A);
        Checks.Check("A turns a ToggleButton on", toggle.IsChecked == true);
        await Checks.Press(GamePadButton.DPadRight);
        Checks.Check("a disabled Button is passed over", Focused is not Button { IsEnabled: false }, $"{Focused}");
        FocusHelper.Focus(press);
        await Checks.Wait(100);
        await Checks.Press(GamePadButton.DPadDown);
        Checks.Check("and down, to the CheckBox", Focused == subtitles, $"{Focused}");
        await Checks.Press(GamePadButton.A);
        Checks.Check("A checks a CheckBox", subtitles.IsChecked == true);
        await Checks.Press(GamePadButton.DPadDown, 2);
        Checks.Check("down twice is the second RadioButton", Focused == surround, $"{Focused}");
        await Checks.Press(GamePadButton.A);
        Checks.Check("A picks a RadioButton, and the other is off", surround.IsChecked == true && stereo.IsChecked == false);
        await Checks.Press(GamePadButton.DPadDown);
        await Checks.Press(GamePadButton.A);
        Checks.Check("A turns a ToggleSwitch on", Focused == saver && saver.IsChecked == true, $"{Focused}");
        await Checks.Press(GamePadButton.DPadDown);
        await Checks.Press(GamePadButton.DPadRight, 2);
        Checks.Check("right moves a Slider, and the ProgressBar with it", Focused == volume && volume.Value == 50 && level.Value == 50,
            $"{Focused} {volume.Value}");
        await Checks.Press(GamePadButton.DPadUp);
        Checks.Check("up leaves the Slider", Focused == saver, $"{Focused}");

        FocusHelper.Focus(quality);
        await Checks.Wait(100);
        await Checks.Press(GamePadButton.A);
        await Checks.Wait(300);
        Checks.Check("A opens a ComboBox, the focus on a row", quality.IsDropDownOpen && Focused is ComboBoxItem, $"{quality.IsDropDownOpen} {Focused}");
        await Checks.Press(GamePadButton.DPadDown);
        await Checks.Press(GamePadButton.A);
        await Checks.Wait(300);
        Checks.Check("A picks the row and closes it", !quality.IsDropDownOpen && quality.SelectedIndex >= 0 && Focused == quality,
            $"{quality.IsDropDownOpen} {quality.SelectedIndex} {Focused}");
        await Checks.Press(GamePadButton.A);
        await Checks.Wait(300);
        await Checks.Press(GamePadButton.B);
        await Checks.Wait(300);
        Checks.Check("B closes an open ComboBox", !quality.IsDropDownOpen);

        await Checks.Press(GamePadButton.DPadDown);
        Checks.Check("down from the ComboBox is the TextBox", Focused == name, $"{Focused}");
        await Checks.Press(GamePadButton.DPadDown);
        await Checks.Press(GamePadButton.A);
        Checks.Check("A opens an Expander", more.IsExpanded, $"{Focused}");
        await Checks.Press(GamePadButton.DPadDown, 3);
        Checks.Check("down goes into the ListBox and along its rows", Focused is ListBoxItem && list.SelectedIndex >= 1, $"{Focused} {list.SelectedIndex}");

        FocusHelper.Focus((Control)tabs.ContainerFromIndex(0));
        await Checks.Wait(100);
        await Checks.Press(GamePadButton.DPadRight);
        Checks.Check("right on a tab shows the next page", tabs.SelectedIndex == 1, $"{Focused} {tabs.SelectedIndex}");
        await Checks.Press(GamePadButton.DPadLeft);
        Checks.Check("and left the first again", tabs.SelectedIndex == 0);
        var shown = System.Diagnostics.Stopwatch.StartNew();
        tabs.SelectedIndex = 2;
        for (int i = 0; i < 200 && (morePage == null || TopLevel.GetTopLevel((Control)morePage.Tree.Items[0]) == null); i++)
            await Checks.Wait(50);
        System.Console.WriteLine($"FormApp: the third page was shown after {shown.ElapsedMilliseconds} ms");
        await Checks.Wait(500);
        Control[] others = { morePage.Menu, morePage.Tree, morePage.Number, morePage.Date, morePage.Calendar };
        Checks.Check("the controls XboxTheme has no template for have SimpleTheme's", others.All(c => c.GetVisualChildren().Any()),
            string.Join(" ", others.Where(c => !c.GetVisualChildren().Any()).Select(c => c.GetType().Name)));
        var drive = (TreeViewItem)morePage.Tree.Items[0];
        await Focus(drive);
        await Checks.Press(GamePadButton.DPadDown, 2);
        Checks.Check("down goes along a TreeView's rows", Focused is TreeViewItem { Header: "Music" }, $"{Focused} {(Focused as TreeViewItem)?.Header}");
        await Focus(drive);
        await Checks.Press(GamePadButton.DPadLeft);
        Checks.Check("left closes a TreeView's row", !drive.IsExpanded, $"{Focused}");
        await Checks.Press(GamePadButton.DPadRight);
        Checks.Check("and right opens it", drive.IsExpanded, $"{Focused}");
        await Focus(morePage.Number.GetVisualDescendants().OfType<TextBox>().First());
        await Checks.Press(GamePadButton.DPadUp, 2);
        Checks.Check("up raises a NumericUpDown", morePage.Number.Value == 5, $"{Focused} {morePage.Number.Value}");
        await Checks.Press(GamePadButton.DPadDown);
        Checks.Check("and down lowers it", morePage.Number.Value == 4, $"{Focused} {morePage.Number.Value}");
        var file = (MenuItem)morePage.Menu.Items[0];
        await Focus(file);
        await Checks.Press(GamePadButton.A);
        await Checks.Wait(300);
        Checks.Check("A opens a Menu", file.IsSubMenuOpen, $"{Focused} {(Focused as MenuItem)?.Header}");
        await Checks.Press(GamePadButton.DPadDown);
        Checks.Check("down goes along its items", Focused is MenuItem { Header: "Open" or "Save" }, $"{Focused} {(Focused as MenuItem)?.Header}");
        await Checks.Press(GamePadButton.B);
        await Checks.Wait(300);
        Checks.Check("B closes it", !file.IsSubMenuOpen, $"{Focused}");
        await Focus(Inner(morePage.Date));
        await Checks.Press(GamePadButton.A);
        await Checks.Wait(500);
        Checks.Check("A opens a DatePicker", Focused != null && Focused != (object)morePage.Date && !ReferenceEquals((Focused as Control)?.TemplatedParent, morePage.Date), $"{Focused}");
        await Checks.Press(GamePadButton.DPadDown);
        await Checks.Press(GamePadButton.A);
        await Checks.Wait(500);
        Checks.Check("down and A pick a date", morePage.Date.SelectedDate?.Day != 15 || morePage.Date.SelectedDate?.Month != 1, $"{Focused} {morePage.Date.SelectedDate}");
        tabs.SelectedIndex = 0;
        FocusHelper.Focus(press);
    }
}
