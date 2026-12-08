// BindingXaml's view: the code behind MainView.axaml. It makes the model, sets it as the DataContext the bindings read,
// and turns the controller's buttons into changes to the model; the bindings do the rest.
using Adk360.Controls;
using Adk360.Input;
using Avalonia.Controls;

namespace BindingXaml;

public sealed partial class MainView : UserControl
{
    readonly Counter counter = new();

    public MainView() : this(0)
    {
    }

    public MainView(double seconds)
    {
        InitializeComponent();
        DataContext = counter;
        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
        {
            switch (e.Button)
            {
                case GamePadButton.A: counter.Count++; break;
                case GamePadButton.B: counter.Count--; break;
                case GamePadButton.X: counter.Count = 0; break;
                default: return;
            }
            counter.LastButton = e.Button.ToString();
            e.Handled = true;
        });
        Focusable = true;
        FocusHelper.Focus(this);

        if (seconds > 0)
            Checks.Run(seconds, async () =>
            {
                Checks.Check("the summary is bound", SummaryText.Text == "0 of 20", SummaryText.Text);
                for (int i = 0; i < 3; i++)
                    Checks.Press(GamePadButton.A);
                await Checks.Wait(200);
                Checks.Check("A adds, and the text follows", SummaryText.Text == "3 of 20", SummaryText.Text);
                Checks.Check("the bar's width follows", Bar.Bounds.Width == 90, Bar.Bounds.Width.ToString());
                for (int i = 0; i < 30; i++)
                    Checks.Press(GamePadButton.A);
                await Checks.Wait(200);
                Checks.Check("a full count puts the full class on the bar", Bar.Classes.Contains("full"), SummaryText.Text);
                Checks.Press(GamePadButton.X);
                await Checks.Wait(200);
                Checks.Check("X resets it", SummaryText.Text == "0 of 20" && !Bar.Classes.Contains("full"), SummaryText.Text);
            });
    }
}
