// Tile templates for TileGrid, from Silverdash360's (Controls\Tiles.cs): a base that shows the selection (an accent
// frame and the tile a little larger, dimmer while the grid hasn't focus), a list row (an icon, two lines of text, a
// detail on the right, an optional progress bar), a letter heading a sorted list, and a grid of more than one kind of
// tile. Their colours are Palette's, so restyling Palette restyles them.
//
//     grid.TileTemplate = new RowTemplate(o => new RowData { Title = ((Song)o).Name, Subtitle = ((Song)o).Artist });
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace Adk360.Controls
{
    /// <summary>
    /// A base for tile templates that shows the selection as the kit's templates do: an accent frame, and the tile a
    /// little larger; dimmer while the grid doesn't have focus. Its colours are <see cref="Palette"/>'s.
    /// </summary>
    /// <remarks>
    /// In <see cref="Create"/>, make the tile with <see cref="NewTile"/>, add its content, and return it through
    /// <see cref="Finish"/>, which adds the frame. Override <see cref="OnSelected"/> to change more of the tile when
    /// it's selected.
    /// </remarks>
    public abstract class TileTemplateBase : ITileTemplate
    {
        /// <summary>
        /// How much the selected tile grows while the grid has focus: 1 for not at all. The default is 1.06.
        /// </summary>
        protected double Grow = 1.06;
        /// <summary>
        /// The point of the tile the selected tile grows from. The default is its centre.
        /// </summary>
        protected RelativePoint GrowOrigin = RelativePoint.Center;

        /// <summary>
        /// How much the selected tile grows (<see cref="Grow"/>), for a grid drawing a selection of its own in the same
        /// style, as <see cref="TileGrid"/> does while it quick-scrolls.
        /// </summary>
        public double SelectedGrow => Grow;
        /// <summary>
        /// The point the selected tile grows from (<see cref="GrowOrigin"/>), for a grid drawing a selection of its
        /// own in the same style.
        /// </summary>
        public RelativePoint SelectedGrowOrigin => GrowOrigin;

        /// <inheritdoc/>
        public abstract Control Create(object item);

        /// <summary>
        /// Shows or hides the selection on a tile: the frame at full strength while the grid has focus, faint while
        /// it doesn't, and the tile grown by <see cref="Grow"/> while it has focus. Then calls
        /// <see cref="OnSelected"/>.
        /// </summary>
        /// <param name="tile">A tile made with <see cref="NewTile"/> and <see cref="Finish"/>.</param>
        /// <param name="selected">Whether the tile is the selected one and the selection shows.</param>
        /// <param name="focused">Whether the grid has focus.</param>
        public void SetSelected(Control tile, bool selected, bool focused)
        {
            Panel root = (Panel)tile;
            Border frame = (Border)root.Children[root.Children.Count - 1];
            frame.Opacity = selected ? (focused ? 1 : 0.35) : 0;
            double scale = selected && focused ? Grow : 1;
            tile.RenderTransformOrigin = GrowOrigin;
            ScaleTransform transform = (ScaleTransform)tile.RenderTransform;
            transform.ScaleX = transform.ScaleY = scale;
            OnSelected(tile, selected && focused);
            Marquee.Select(tile, selected && focused);
        }

        /// <summary>
        /// Called when a tile's selection changes, to change more of the tile. Does nothing by default.
        /// </summary>
        /// <param name="tile">The tile.</param>
        /// <param name="selected">Whether the tile is selected and the grid has focus.</param>
        protected virtual void OnSelected(Control tile, bool selected)
        {
        }

        /// <summary>
        /// Makes a tile's root, to add content to and then pass to <see cref="Finish"/>.
        /// </summary>
        /// <param name="background">The tile's background.</param>
        protected static Grid NewTile(IBrush background) => new()
        {
            Background = background,
            RenderTransform = new ScaleTransform(),
            RenderTransformOrigin = RelativePoint.Center,
        };

        /// <summary>
        /// Adds the selection's frame over a tile's content. Call it last.
        /// </summary>
        /// <param name="tile">The tile from <see cref="NewTile"/>.</param>
        /// <returns>The tile.</returns>
        protected static Grid Finish(Grid tile)
        {
            tile.Children.Add(new Border { BorderBrush = Palette.Accent, BorderThickness = new Thickness(4), Opacity = 0 });
            return tile;
        }
    }

    /// <summary>
    /// A tile template for a letter heading the items under it in a list sorted by name: the letter large, with a line
    /// of text under it, such as a count. Its tiles are reused.
    /// </summary>
    public sealed class LetterTileTemplate : TileTemplateBase, IReusableTileTemplate
    {
        readonly Func<object, string> letter;
        readonly Func<object, string> detail;

        /// <summary>
        /// Creates the template.
        /// </summary>
        /// <param name="letter">Gives an item's letter.</param>
        /// <param name="detail">Gives the line under the letter, such as the number of items under it.</param>
        public LetterTileTemplate(Func<object, string> letter, Func<object, string> detail)
        {
            this.letter = letter;
            this.detail = detail;
        }

        /// <inheritdoc/>
        public override Control Create(object item)
        {
            Grid tile = NewTile(Palette.Panel);
            tile.Children.Add(new Border { Height = 6, VerticalAlignment = VerticalAlignment.Top, Background = Palette.Accent });
            TextBlock big = Palette.TextBlock(letter(item), 120, Palette.Text);
            big.FontWeight = FontWeight.Bold;
            big.HorizontalAlignment = HorizontalAlignment.Center;
            big.VerticalAlignment = VerticalAlignment.Center;
            big.Margin = new Thickness(0, 0, 0, 24);
            tile.Children.Add(big);
            TextBlock count = Palette.TextBlock(detail(item), 15, Palette.SubText);
            count.HorizontalAlignment = HorizontalAlignment.Center;
            count.VerticalAlignment = VerticalAlignment.Bottom;
            count.Margin = new Thickness(0, 0, 0, 16);
            tile.Children.Add(count);
            return Finish(tile);
        }

        /// <summary>
        /// Gets the kind of an item's tile: the template itself, so all its tiles can show each other's items.
        /// </summary>
        public object Kind(object item) => this;

        /// <inheritdoc/>
        public void Reuse(Control tile, object item)
        {
            Panel root = (Panel)tile;
            ((TextBlock)root.Children[1]).Text = letter(item);
            ((TextBlock)root.Children[2]).Text = detail(item);
        }
    }

    /// <summary>
    /// A tile template for a grid of more than one kind of tile, such as letters heading rows: each tile is made by the
    /// template picked for its item, and reused when that template reuses its tiles.
    /// </summary>
    public sealed class MixedTileTemplate : IReusableTileTemplate
    {
        readonly Func<object, ITileTemplate> pick;

        /// <summary>
        /// Creates the template.
        /// </summary>
        /// <param name="pick">
        /// Picks the template for an item. Return the same template objects each time, not new ones.
        /// </param>
        public MixedTileTemplate(Func<object, ITileTemplate> pick) => this.pick = pick;

        /// <summary>
        /// Makes the tile for an item with the template picked for it. The tile's <see cref="Control.Tag"/> is set to
        /// that template.
        /// </summary>
        public Control Create(object item)
        {
            ITileTemplate template = pick(item);
            Control tile = template.Create(item);
            tile.Tag = template;
            return tile;
        }

        /// <inheritdoc/>
        public void SetSelected(Control tile, bool selected, bool focused) =>
            ((ITileTemplate)tile.Tag).SetSelected(tile, selected, focused);

        /// <summary>
        /// Gets the kind of an item's tile: the picked template with that template's kind, or <c>null</c> when the
        /// picked template doesn't reuse tiles.
        /// </summary>
        public object Kind(object item)
        {
            ITileTemplate template = pick(item);
            return template is IReusableTileTemplate reusable && reusable.Kind(item) is object kind ? (template, kind) : null;
        }

        /// <inheritdoc/>
        public void Reuse(Control tile, object item) => ((IReusableTileTemplate)tile.Tag).Reuse(tile, item);
    }

    /// <summary>
    /// What a <see cref="RowTemplate"/> row shows for an item.
    /// </summary>
    public sealed class RowData
    {
        /// <summary>
        /// The first line, and the icon's initials while there's no art. Too long, it's cut short and scrolls while the
        /// row is selected (when there's no <see cref="NewMark"/>).
        /// </summary>
        public string Title;
        /// <summary>
        /// The second line, smaller; <c>null</c> or empty for none.
        /// </summary>
        public string Subtitle;
        /// <summary>
        /// Text on the right of the row, at most half its width; <c>null</c> or empty for none.
        /// </summary>
        public string Detail;
        /// <summary>
        /// 0 to 1 for a progress bar under the text, or <c>null</c> for none.
        /// </summary>
        public double? Progress;
        /// <summary>
        /// Picks the icon's colour while there's no art (<see cref="Palette.PlaceholderFill"/>).
        /// </summary>
        public uint ArtSeed;
        /// <summary>
        /// Loads the icon's art and calls back with it, on the UI thread; <c>null</c> for none. Called once, when the
        /// row is made.
        /// </summary>
        public Action<Action<IImage>> Art;
        /// <summary>
        /// Whether the row is drawn dimmer (at 60% opacity), such as for something not available.
        /// </summary>
        public bool Dimmed;
        /// <summary>
        /// Whether the icon shows a padlock in place of the initials, for something still locked.
        /// </summary>
        public bool Locked;
        /// <summary>
        /// The text of a mark in the accent colour beside the title, such as "new"; <c>null</c> for none.
        /// </summary>
        public string NewMark;
    }

    /// <summary>
    /// A tile template for list rows: an icon (art, or the title's initials on a colour of its own), the title and
    /// subtitle, and a detail on the right of at most half the row. Text that doesn't fit is cut short and scrolls while
    /// the row is selected. The selected row doesn't grow; its background lightens.
    /// </summary>
    /// <example>
    /// <code>
    /// grid.TileTemplate = new RowTemplate(o => new RowData { Title = ((Song)o).Name, Subtitle = ((Song)o).Artist });
    /// </code>
    /// </example>
    public sealed class RowTemplate : TileTemplateBase
    {
        readonly Func<object, RowData> describe;

        /// <summary>
        /// Creates the template.
        /// </summary>
        /// <param name="describe">Gives what an item's row shows.</param>
        public RowTemplate(Func<object, RowData> describe)
        {
            this.describe = describe;
            Grow = 1.0;
        }

        /// <summary>
        /// The icon's width and height, in pixels; 0 leaves it out. The default is 64.
        /// </summary>
        public double IconSize = 64;

        /// <inheritdoc/>
        public override Control Create(object item)
        {
            RowData row = describe(item);
            Grid tile = NewTile(Palette.Panel);
            Grid layout = new Grid { Margin = new Thickness(8) };
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IconSize > 0 ? IconSize + 14 : 6) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (IconSize > 0)
            {
                Grid icon = new Grid
                {
                    Width = IconSize,
                    Height = IconSize,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = row.Locked ? Palette.PanelHighlight : null,
                };
                if (!row.Locked)
                    icon.Children.Add(Palette.PlaceholderFill(row.ArtSeed));
                TextBlock initials = Palette.TextBlock(row.Locked ? "" : Palette.Initials(row.Title), IconSize * 0.38, Palette.Text);
                initials.HorizontalAlignment = HorizontalAlignment.Center;
                initials.VerticalAlignment = VerticalAlignment.Center;
                icon.Children.Add(initials);
                if (row.Locked)
                    icon.Children.Add(Padlock(IconSize * 0.45));
                Image art = new Image { Stretch = Stretch.UniformToFill };
                icon.Children.Add(art);
                row.Art?.Invoke(source =>
                {
                    art.Source = source;
                    initials.IsVisible = false;
                });
                layout.Children.Add(icon);
            }

            StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (row.NewMark != null)
            {
                text.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        Palette.TextBlock(row.Title, 21, Palette.Text),
                        new Border
                        {
                            Background = Palette.Accent,
                            Padding = new Thickness(7, 1, 7, 2),
                            Margin = new Thickness(10, 0, 0, 0),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = Palette.TextBlock(row.NewMark, 14, Palette.Text),
                        },
                    },
                });
            }
            else
            {
                text.Children.Add(Marquee.On(tile, Palette.TextBlock(row.Title, 21, Palette.Text)));
            }
            if (!string.IsNullOrEmpty(row.Subtitle))
                text.Children.Add(Palette.TextBlock(row.Subtitle, 15, Palette.SubText));
            if (row.Progress.HasValue)
            {
                Grid bar = new Grid { Height = 4, Margin = new Thickness(0, 6, 0, 0), Background = Palette.PanelHighlight };
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, row.Progress.Value), GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - row.Progress.Value), GridUnitType.Star) });
                bar.Children.Add(new Border { Background = Palette.Success });
                text.Children.Add(bar);
            }
            Grid.SetColumn(text, 1);
            layout.Children.Add(text);

            if (!string.IsNullOrEmpty(row.Detail))
            {
                Marquee detail = Marquee.On(tile, Palette.TextBlock(row.Detail, 17, Palette.SubText));
                detail.VerticalAlignment = VerticalAlignment.Center;
                detail.Margin = new Thickness(12, 0, 8, 0);
                Grid.SetColumn(detail, 2);
                layout.Children.Add(detail);
                layout.SizeChanged += (_, e) => detail.MaxWidth = Math.Max(0, e.NewSize.Width * 0.5);
            }
            tile.Children.Add(layout);
            if (row.Dimmed)
                tile.Opacity = 0.6;
            return Finish(tile);
        }

        /// <summary>
        /// Lightens the selected row's background.
        /// </summary>
        protected override void OnSelected(Control tile, bool selected) =>
            ((Grid)tile).Background = selected ? Palette.PanelHighlight : Palette.Panel;

        // A padlock: a shackle over a body with a keyhole.
        static Control Padlock(double size)
        {
            Canvas canvas = new Canvas { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            double body = size * 0.55;
            Ellipse shackle = new Ellipse { Width = size * 0.56, Height = size * 0.7, Stroke = Palette.SubText, StrokeThickness = size * 0.1 };
            Canvas.SetLeft(shackle, size * 0.22);
            canvas.Children.Add(shackle);
            Rectangle block = new Rectangle { Width = size * 0.8, Height = body, RadiusX = size * 0.06, RadiusY = size * 0.06, Fill = Palette.SubText };
            Canvas.SetLeft(block, size * 0.1);
            Canvas.SetTop(block, size - body);
            canvas.Children.Add(block);
            Ellipse keyhole = new Ellipse { Width = size * 0.14, Height = size * 0.14, Fill = Palette.PanelHighlight };
            Canvas.SetLeft(keyhole, size * 0.43);
            Canvas.SetTop(keyhole, size - body * 0.65);
            canvas.Children.Add(keyhole);
            return canvas;
        }
    }
}
