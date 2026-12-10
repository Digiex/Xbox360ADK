// Starfall's view: the code behind MainView.axaml. Once a frame (XboxApp.Frame) it moves the game on by the time since
// the last and puts each falling thing's shape where the game has it, by its transform's matrix, which the compositor
// moves without laying anything out again. A shape is made when its thing first falls and dropped when it's gone.
// The game's events make the sparks, the points that float up, the shake and the sounds.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace StarfallApp;

public sealed partial class MainView : UserControl
{
    static readonly string BestFile = System.IO.Path.Combine(AppContext.BaseDirectory, "best.txt");

    readonly Game game;
    readonly Random random = new(1);
    readonly Dictionary<Falling, Control> shapes = new();
    readonly List<Spark> sparks = new();
    readonly List<Twinkle> sky = new();
    readonly TranslateTransform catcherMove, shakeMove;
    double last, stickX, dpadX, shake;

    sealed class Spark
    {
        public Control Shape;
        public MatrixTransform Move;
        public double X, Y, SpeedX, SpeedY, Life, Lifetime;
        public bool Rises;
    }

    sealed class Twinkle
    {
        public Ellipse Dot;
        public TranslateTransform Move;
        public double Speed;
    }

    readonly bool demo;
    double restartAt;

    public MainView() : this(0, false)
    {
    }

    public MainView(double seconds, bool demo)
    {
        this.demo = demo;
        InitializeComponent();
        if (seconds > 0 && File.Exists(BestFile))
            File.Delete(BestFile);
        game = new Game(seconds > 0 ? 42 : Environment.TickCount, ReadBest());
        DataContext = game;
        catcherMove = (TranslateTransform)Catcher.RenderTransform;
        shakeMove = (TranslateTransform)World.RenderTransform;
        MakeSky();
        Sounds.Preload();

        game.Caught += (f, points) =>
        {
            Burst(f.X, f.Y, Color.FromRgb(0xFF, 0xD4, 0x5C), 14);
            Float(f.X, f.Y - 30, "+" + points);
            Sounds.Catch[Math.Min(game.Multiplier, Sounds.Catch.Length) - 1].Play();
        };
        game.ShieldTaken += f =>
        {
            Burst(f.X, f.Y, Color.FromRgb(0x6F, 0xE3, 0xFF), 18);
            Float(f.X, f.Y - 30, "Shield");
            Sounds.Shield.Play();
        };
        game.Hit += (f, shielded) =>
        {
            Burst(f.X, f.Y, Color.FromRgb(0xC8, 0x9A, 0x7A), 22);
            shake = shielded ? 8 : 18;
            (shielded ? Sounds.Shielded : Sounds.Hit).Play();
        };
        game.GameOver += () =>
        {
            Sounds.Over.Play();
            SaveBest();
        };

        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
        {
            switch (e.Button)
            {
                case GamePadButton.A when game.Stage is Stage.Title or Stage.Over:
                    StartGame();
                    break;
                case GamePadButton.Start:
                    game.Pause(game.Stage == Stage.Playing);
                    break;
                case GamePadButton.DPadLeft: dpadX = -1; break;
                case GamePadButton.DPadRight: dpadX = 1; break;
                default: return;
            }
            e.Handled = true;
        });
        AddHandler(GamePad.ButtonUpEvent, (object _, GamePadButtonEventArgs e) =>
        {
            if ((e.Button == GamePadButton.DPadLeft && dpadX < 0) || (e.Button == GamePadButton.DPadRight && dpadX > 0))
                dpadX = 0;
        });
        AddHandler(GamePad.ThumbStickMovedEvent, (object _, GamePadThumbStickMovedEventArgs e) =>
        {
            if (e.Side == GamePadSide.Left)
                stickX = e.XPosition;
        });

        last = XboxApp.Now;
        XboxApp.Frame += OnFrame;
        DetachedFromVisualTree += (_, _) => XboxApp.Frame -= OnFrame;
        Focusable = true;
        FocusHelper.Focus(this);

        if (seconds > 0)
            Checks.Run(seconds, Check);
        else if (demo)
            StartGame();
    }

    void StartGame()
    {
        foreach (Control shape in shapes.Values)
            Things.Children.Remove(shape);
        shapes.Clear();
        game.Start();
        Sounds.Start.Play();
    }

    void OnFrame()
    {
        double now = XboxApp.Now, seconds = (now - last) / 1000;
        last = now;

        game.Steer = demo ? Autopilot() : Math.Clamp(stickX + dpadX, -1, 1);
        if (demo && game.Stage == Stage.Over)
        {
            if (restartAt == 0)
                restartAt = now + 3000;
            else if (now >= restartAt)
            {
                restartAt = 0;
                StartGame();
            }
        }
        game.Step(seconds);
        if (game.Stage == Stage.Paused)
            return;
        double dt = Math.Min(seconds, 0.25);

        // What falls: a shape for each thing, at its place and turn.
        var gone = new List<Falling>();
        foreach (Falling f in shapes.Keys)
            if (!Contains(game.Things, f))
                gone.Add(f);
        foreach (Falling f in gone)
        {
            Things.Children.Remove(shapes[f]);
            shapes.Remove(f);
        }
        foreach (Falling f in game.Things)
        {
            if (!shapes.TryGetValue(f, out Control shape))
            {
                shape = Shapes.For(f);
                shapes[f] = shape;
                Things.Children.Add(shape);
            }
            ((MatrixTransform)shape.RenderTransform).Matrix =
                Matrix.CreateRotation(f.Angle * Math.PI / 180) * Matrix.CreateTranslation(f.X, f.Y);
        }

        catcherMove.X = game.CatcherX;
        catcherMove.Y = Game.CatcherY;
        Catcher.Opacity = game.Blinking && (int)(now / 90) % 2 == 0 ? 0.3 : 1;

        // The sky drifts, a little faster while playing.
        double drift = game.Stage == Stage.Playing ? 1 : 0.4;
        foreach (Twinkle t in sky)
        {
            t.Move.Y += t.Speed * drift * dt;
            if (t.Move.Y > Game.Height)
            {
                t.Move.Y -= Game.Height + 10;
                t.Move.X = random.NextDouble() * Game.Width;
            }
        }

        for (int i = sparks.Count - 1; i >= 0; i--)
        {
            Spark s = sparks[i];
            s.Life += dt;
            if (s.Life >= s.Lifetime)
            {
                Sparks.Children.Remove(s.Shape);
                sparks.RemoveAt(i);
                continue;
            }
            s.X += s.SpeedX * dt;
            s.Y += s.SpeedY * dt;
            if (!s.Rises)
                s.SpeedY += 600 * dt;
            s.Move.Matrix = Matrix.CreateTranslation(s.X, s.Y);
            s.Shape.Opacity = 1 - s.Life / s.Lifetime;
        }

        shake = Math.Max(0, shake - 60 * dt);
        shakeMove.X = shake > 0 ? (random.NextDouble() - 0.5) * shake : 0;
        shakeMove.Y = shake > 0 ? (random.NextDouble() - 0.5) * shake : 0;
    }

    // The demo's player: heads for the lowest star it can still reach, away from a rock about to land on it.
    double Autopilot()
    {
        double target = game.CatcherX, lowest = double.MinValue;
        foreach (Falling f in game.Things)
            if (f.Kind != Kind.Rock && f.Y < Game.CatcherY && f.Y > lowest
                && Math.Abs(f.X - game.CatcherX) < (Game.CatcherY - f.Y) / f.SpeedY * 1000 + 60)
            {
                lowest = f.Y;
                target = f.X;
            }
        foreach (Falling f in game.Things)
            if (f.Kind == Kind.Rock && f.Y > Game.CatcherY - 260 && f.Y < Game.CatcherY + 10
                && Math.Abs(f.X - target) < Game.CatcherWidth / 2 + f.Radius + 20)
                target = f.X + (f.X > game.CatcherX ? -1 : 1) * (Game.CatcherWidth / 2 + f.Radius + 40);
        return Math.Clamp((target - game.CatcherX) / 60, -1, 1);
    }

    static bool Contains(IReadOnlyList<Falling> things, Falling f)
    {
        for (int i = 0; i < things.Count; i++)
            if (things[i] == f)
                return true;
        return false;
    }

    // Sparks flying out from a place, falling as they fade.
    void Burst(double x, double y, Color color, int count)
    {
        var brush = new SolidColorBrush(color);
        for (int i = 0; i < count; i++)
        {
            double angle = random.NextDouble() * Math.PI * 2, speed = 120 + random.NextDouble() * 260;
            double size = 4 + random.NextDouble() * 5;
            var move = new MatrixTransform();
            var dot = new Ellipse
            {
                Width = size, Height = size, Fill = brush, RenderTransform = move,
                RenderTransformOrigin = RelativePoint.TopLeft, Margin = new Thickness(-size / 2, -size / 2, 0, 0),
            };
            sparks.Add(new Spark
            {
                Shape = dot, Move = move, X = x, Y = y, SpeedX = Math.Cos(angle) * speed,
                SpeedY = Math.Sin(angle) * speed - 120, Lifetime = 0.45 + random.NextDouble() * 0.3,
            });
            Sparks.Children.Add(dot);
        }
    }

    // Words that float up from a place and fade.
    void Float(double x, double y, string text)
    {
        var move = new MatrixTransform();
        var label = new TextBlock
        {
            Text = text, FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Brushes.White,
            RenderTransform = move, RenderTransformOrigin = RelativePoint.TopLeft, Margin = new Thickness(-30, -18, 0, 0),
        };
        sparks.Add(new Spark { Shape = label, Move = move, X = x, Y = y, SpeedY = -90, Lifetime = 0.8, Rises = true });
        Sparks.Children.Add(label);
    }

    void MakeSky()
    {
        for (int i = 0; i < 90; i++)
        {
            double size = random.NextDouble() < 0.85 ? 1.5 + random.NextDouble() * 1.5 : 3 + random.NextDouble() * 1.5;
            var move = new TranslateTransform(random.NextDouble() * Game.Width, random.NextDouble() * Game.Height);
            var dot = new Ellipse
            {
                Width = size, Height = size, Fill = Brushes.White, Opacity = 0.25 + random.NextDouble() * 0.6,
                RenderTransform = move, RenderTransformOrigin = RelativePoint.TopLeft,
            };
            sky.Add(new Twinkle { Dot = dot, Move = move, Speed = size * 9 });
            Sky.Children.Add(dot);
        }
    }

    // The best score, kept beside default.xex (where the app runs from a hard drive or a USB stick).
    static int ReadBest()
    {
        try
        {
            return File.Exists(BestFile) ? int.Parse(File.ReadAllText(BestFile).Trim(), CultureInfo.InvariantCulture) : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    void SaveBest()
    {
        try
        {
            File.WriteAllText(BestFile, game.Best.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception e)
        {
            Console.WriteLine("StarfallApp: the best score wasn't kept: " + e.Message);
        }
    }

    // The check: the title, steering, a star caught, the multiplier, the shield, the lives, game over and again. It
    // turns the game's own drops off and drops things onto the catcher itself.
    async Task Check()
    {
        Checks.Check("the title shows", TitleScreen.IsVisible && !OverScreen.IsVisible);
        Checks.Press(GamePadButton.A);
        await Checks.Wait(100);
        game.Spawns = false;
        Checks.Check("A starts a game", game.Stage == Stage.Playing && !TitleScreen.IsVisible && game.Lives == 3
            && LifeRow.ItemCount == 3, $"{game.Stage}, {game.Lives} lives");

        double x = game.CatcherX;
        Checks.Stick(1);
        await Checks.Wait(300);
        Checks.Stick(0);
        Checks.Check("the stick steers", game.CatcherX > x + 100, $"{x:0} to {game.CatcherX:0}");

        Falling star = game.Drop(Kind.Star, game.CatcherX, Game.CatcherY - 120, 400);
        await Checks.Wait(60);
        Checks.Check("a falling star gets a shape", shapes.ContainsKey(star) && Things.Children.Count == 1);
        bool caught = await Checks.Until(() => game.Score == 10, 2000);
        Checks.Check("the star is caught", caught && ScoreText.Text == "10" && sparks.Count > 0,
            $"score {ScoreText.Text}, {sparks.Count} sparks");
        await Checks.Wait(60);
        Checks.Check("its shape is gone", Things.Children.Count == 0, Things.Children.Count + " shapes");

        for (int i = 0; i < 4; i++)
        {
            game.Drop(Kind.Star, game.CatcherX, Game.CatcherY - 40 - i * 30, 400);
        }
        await Checks.Until(() => game.Score >= 50, 2000);
        Checks.Check("five in a row make it ×2", game.Multiplier == 2 && game.Score == 50, $"{game.MultiplierText}, {game.Score}");

        game.Drop(Kind.Shield, game.CatcherX, Game.CatcherY - 60, 400);
        await Checks.Until(() => game.HasShield, 2000);
        game.Drop(Kind.Rock, game.CatcherX, Game.CatcherY - 60, 400);
        await Checks.Until(() => !game.HasShield, 2000);
        Checks.Check("the shield takes a rock", game.Lives == 3, game.Lives + " lives");

        for (int i = 0; i < 3; i++)
        {
            await Checks.Wait(1500);
            game.Drop(Kind.Rock, game.CatcherX, Game.CatcherY - 60, 400);
            await Checks.Until(() => game.Lives == 2 - i, 2000);
        }
        await Checks.Wait(200);
        Checks.Check("three rocks end it", game.Stage == Stage.Over && OverScreen.IsVisible && LifeRow.ItemCount == 0,
            $"{game.Stage}, {game.Lives} lives");
        Checks.Check("the score is the best", game.Best == 50 && game.IsNewBest && ReadBest() == 50, $"best {game.Best}");

        Checks.Press(GamePadButton.A);
        await Checks.Wait(100);
        Checks.Check("A plays again", game.Stage == Stage.Playing && game.Score == 0 && game.Lives == 3, $"{game.Stage}");
        Checks.Press(GamePadButton.Start);
        await Checks.Wait(100);
        Checks.Check("Start pauses", game.Stage == Stage.Paused && PausedScreen.IsVisible);
        Checks.Press(GamePadButton.Start);
        await Checks.Wait(100);
        Checks.Check("and goes on", game.Stage == Stage.Playing && !PausedScreen.IsVisible);

        // The game on its own for a while, its drops back on, to see it keeps its frames.
        game.Spawns = true;
        long frames = XboxApp.Frames;
        await Checks.Wait(5000);
        Checks.Check("it plays on by itself", XboxApp.Frames - frames > 25 && game.Things.Count > 0,
            $"{XboxApp.Frames - frames} frames in 5 s, {game.Things.Count} falling");
        try
        {
            File.Delete(BestFile);
        }
        catch (Exception)
        {
        }
    }
}

/// <summary>The falling things' shapes, each drawn around 0,0 and placed by its transform.</summary>
static class Shapes
{
    static readonly IBrush StarFill = new RadialGradientBrush
    {
        GradientStops = { new GradientStop(Color.FromRgb(0xFF, 0xF6, 0xC8), 0), new GradientStop(Color.FromRgb(0xFF, 0xC2, 0x2E), 1) },
    };
    static readonly IBrush RockFill = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromRgb(0x9A, 0x84, 0x74), 0), new GradientStop(Color.FromRgb(0x4A, 0x3A, 0x36), 1) },
    };
    static readonly IBrush Crater = new SolidColorBrush(Color.FromArgb(0x70, 0x2A, 0x1E, 0x1C));
    static readonly IBrush Orb = new SolidColorBrush(Color.FromArgb(0x50, 0x6F, 0xE3, 0xFF));
    static readonly IBrush OrbLine = new SolidColorBrush(Color.FromRgb(0x6F, 0xE3, 0xFF));
    static readonly Geometry Star = StarGeometry(26, 11);

    public static Control For(Falling f)
    {
        var move = new MatrixTransform();
        Control shape = f.Kind switch
        {
            Kind.Star => new Path { Data = Star, Fill = StarFill, Stroke = Brushes.White, StrokeThickness = 1.5 },
            Kind.Shield => new Canvas
            {
                Children =
                {
                    new Ellipse { Width = 34, Height = 34, Margin = new Thickness(-17, -17, 0, 0), Fill = Orb, Stroke = OrbLine, StrokeThickness = 3 },
                    new Ellipse { Width = 10, Height = 10, Margin = new Thickness(-9, -11, 0, 0), Fill = Brushes.White, Opacity = 0.8 },
                },
            },
            _ => Rock(f.Radius, f.Shape),
        };
        shape.RenderTransform = move;
        shape.RenderTransformOrigin = RelativePoint.TopLeft;
        return shape;
    }

    // A rock: a lumpy polygon, one of four shapes, with two craters.
    static Control Rock(double r, int shape)
    {
        var lumps = new Random(shape * 31 + 5);
        var points = new List<Point>();
        for (int i = 0; i < 10; i++)
        {
            double a = i * Math.PI * 2 / 10, d = r * (0.78 + lumps.NextDouble() * 0.3);
            points.Add(new Point(Math.Cos(a) * d, Math.Sin(a) * d));
        }
        return new Canvas
        {
            Children =
            {
                new Polygon { Points = points, Fill = RockFill, Stroke = new SolidColorBrush(Color.FromRgb(0x2A, 0x20, 0x1E)), StrokeThickness = 2 },
                new Ellipse { Width = r * 0.5, Height = r * 0.4, Margin = new Thickness(-r * 0.45, -r * 0.35, 0, 0), Fill = Crater },
                new Ellipse { Width = r * 0.3, Height = r * 0.26, Margin = new Thickness(r * 0.2, r * 0.15, 0, 0), Fill = Crater },
            },
        };
    }

    static Geometry StarGeometry(double outer, double inner)
    {
        var geometry = new StreamGeometry();
        using (StreamGeometryContext g = geometry.Open())
        {
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5, d = i % 2 == 0 ? outer : inner;
                var p = new Point(Math.Cos(a) * d, Math.Sin(a) * d);
                if (i == 0)
                    g.BeginFigure(p, true);
                else
                    g.LineTo(p);
            }
            g.EndFigure(true);
        }
        return geometry;
    }
}
