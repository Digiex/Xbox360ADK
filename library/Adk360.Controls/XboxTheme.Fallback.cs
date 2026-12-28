// The rest of Avalonia's controls under XboxTheme. One it has no template of its own for (a Calendar, a TreeView, a
// Menu, a DatePicker) takes Avalonia's SimpleTheme's, in its dark colours with the kit's accent. SimpleTheme makes a
// theme for each of its ninety controls when it's made, on the console half a second, so it's made the first time
// such a control looks for its theme, and an app with none never makes it. Avalonia.Themes.Simple.dll is in every
// app already (msbuild\Adk360.targets).
//
// It isn't among the app's styles: it's kept here, and this answers for it, as one of XboxTheme's resources that's
// asked after XboxTheme's own. So a Button inside one of SimpleTheme's templates is still XboxTheme's, and SimpleTheme's
// brushes are found only once something of its is shown.
using System;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Simple;

namespace Adk360.Controls
{
    public sealed partial class XboxTheme
    {
        // SimpleTheme's resources look each other up through their owner, which is this: the same answers, and no
        // word to the app's whole tree that its resources changed when SimpleTheme is made.
        sealed class Fallback : ResourceProvider, IResourceHost
        {
            SimpleTheme simple;

            public event EventHandler<ResourcesChangedEventArgs> ResourcesChanged { add { } remove { } }

            public void NotifyHostedResourcesChanged(ResourcesChangedEventArgs e) { }

            public override bool HasResources => true;

            public override bool TryGetResource(object key, ThemeVariant theme, out object value)
            {
                value = null;
                if (simple == null)
                {
                    // Every element asks for a theme by its type, a TextBlock and a Border too: only a templated
                    // control of Avalonia's that nothing before this had a theme for makes SimpleTheme.
                    if (key is not Type type || type.Assembly != typeof(Button).Assembly || !typeof(TemplatedControl).IsAssignableFrom(type))
                        return false;
                    var start = DateTime.UtcNow;
                    simple = new SimpleTheme();
                    ((IResourceProvider)simple).AddOwner(this);
                    Console.WriteLine($"XboxTheme: SimpleTheme made for a {type.Name}, {(DateTime.UtcNow - start).TotalMilliseconds:0} ms");
                }
                if (key is string name && Own(name) is { } own)
                {
                    value = own;
                    return true;
                }
                // Dark whatever the app's variant is: the window under it is the kit's black.
                return simple.TryGetResource(key, ThemeVariant.Dark, out value);
            }

            // The kit's accent for SimpleTheme's: its four accent brushes are one colour, each fainter than the last, and
            // its highlight is the same colour. Made when first asked for, from the accent as it is then.
            readonly IBrush[] accents = new IBrush[5];

            IBrush Own(string name) => name switch
            {
                "ThemeAccentBrush" => Accent(0, 0xCC),
                "ThemeAccentBrush2" => Accent(1, 0x99),
                "ThemeAccentBrush3" => Accent(2, 0x66),
                "ThemeAccentBrush4" => Accent(3, 0x33),
                "HighlightBrush" => Accent(4, 0xFF),
                _ => null,
            };

            IBrush Accent(int index, byte alpha)
            {
                Color accent = Palette.Accent.Color;
                return accents[index] ??= new SolidColorBrush(Color.FromArgb(alpha, accent.R, accent.G, accent.B)).ToImmutable();
            }
        }
    }
}
