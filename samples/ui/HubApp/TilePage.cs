// A tile's page: its colour, large. The tile's number comes in the address (/tile?n=7); B goes back (the frame takes
// it). Its layout is in TilePage.Layout.cs.
using System.Globalization;
using Adk360.Controls;

namespace HubApp;

sealed partial class TilePage : AppPage
{
    public const string Path = "/tile";
    public int Number { get; private set; }

    protected override void OnNavigatedTo(NavigationArgs e)
    {
        Number = e.Query.TryGetValue("n", out string n) ? int.Parse(n, CultureInfo.InvariantCulture) : 0;
        ButtonLegend.SetBButtonText(this, "back");
        InitializeLayout();
        Focusable = true;
        FocusHelper.Focus(this);
    }
}
