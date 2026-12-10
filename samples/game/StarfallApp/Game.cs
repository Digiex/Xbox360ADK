// The game, apart from how it's drawn: the catcher, what falls, the score and the lives, moved on by Step once a frame.
// Stars are caught for points, every fifth in a row raising the multiplier; a star missed resets it. Rocks cost a
// life unless a shield, the blue orb, takes the hit. It gets faster as it goes on. The view (MainView) draws it and
// listens to its events; the HUD binds to its properties.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace StarfallApp;

public enum Kind { Star, Rock, Shield }

public enum Stage { Title, Playing, Paused, Over }

/// <summary>Something falling: its middle, its speed, its turn.</summary>
public sealed class Falling
{
    public Kind Kind;
    public double X, Y, SpeedX, SpeedY, Angle, Spin, Radius;
    public int Shape;
}

public sealed class Game : INotifyPropertyChanged
{
    public const double Width = 1280, Height = 720;
    public const double CatcherWidth = 132, CatcherHeight = 24, CatcherY = 636;
    const double CatcherSpeed = 1000;
    const int StartLives = 3, MostMultiplier = 5;

    readonly Random random;
    readonly List<Falling> falling = new();
    double untilNext, playing, invulnerable;
    int score, best, lives, multiplier = 1, streak;
    bool shield;
    Stage stage = Stage.Title;

    public Game(int seed, int best)
    {
        random = new Random(seed);
        this.best = best;
    }

    public event PropertyChangedEventHandler PropertyChanged;
    /// <summary>A star caught, and the points it gave.</summary>
    public event Action<Falling, int> Caught;
    /// <summary>A rock hit the catcher; true if the shield took it.</summary>
    public event Action<Falling, bool> Hit;
    public event Action<Falling> ShieldTaken;
    public event Action<Falling> Missed;
    public event Action GameOver;

    public IReadOnlyList<Falling> Things => falling;
    public double CatcherX { get; private set; } = Width / 2;
    /// <summary>Where the controller steers, -1 (left) to 1 (right).</summary>
    public double Steer { get; set; }
    /// <summary>Whether the game drops things by itself; the check turns it off to drop its own.</summary>
    public bool Spawns { get; set; } = true;
    /// <summary>Whether the catcher blinks, just after a hit.</summary>
    public bool Blinking => invulnerable > 0;

    public Stage Stage
    {
        get => stage;
        private set
        {
            if (Set(ref stage, value))
            {
                Changed(nameof(IsTitle));
                Changed(nameof(IsPaused));
                Changed(nameof(IsOver));
                Changed(nameof(ShowsHud));
            }
        }
    }

    public bool IsTitle => stage == Stage.Title;
    public bool IsPaused => stage == Stage.Paused;
    public bool IsOver => stage == Stage.Over;
    public bool ShowsHud => stage != Stage.Title;

    public int Score
    {
        get => score;
        private set
        {
            if (Set(ref score, value))
                Changed(nameof(ScoreText));
        }
    }

    public string ScoreText => score.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    public int Best
    {
        get => best;
        private set
        {
            if (Set(ref best, value))
                Changed(nameof(BestText));
        }
    }

    public string BestText => "Best " + best.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    public bool IsNewBest { get; private set; }

    public int Lives
    {
        get => lives;
        private set
        {
            if (Set(ref lives, value))
                Changed(nameof(LifeList));
        }
    }

    /// <summary>One item a life, for the HUD's row of catchers.</summary>
    public int[] LifeList => new int[Math.Max(0, lives)];

    public int Multiplier
    {
        get => multiplier;
        private set
        {
            if (Set(ref multiplier, value))
            {
                Changed(nameof(MultiplierText));
                Changed(nameof(HasMultiplier));
            }
        }
    }

    public string MultiplierText => "×" + multiplier;
    public bool HasMultiplier => multiplier > 1;

    public bool HasShield
    {
        get => shield;
        private set => Set(ref shield, value);
    }

    public void Start()
    {
        falling.Clear();
        Score = 0;
        Lives = StartLives;
        Multiplier = 1;
        streak = 0;
        HasShield = false;
        playing = 0;
        invulnerable = 0;
        untilNext = 0.6;
        CatcherX = Width / 2;
        IsNewBest = false;
        Changed(nameof(IsNewBest));
        Stage = Stage.Playing;
    }

    public void Pause(bool paused)
    {
        if (paused && stage == Stage.Playing)
            Stage = Stage.Paused;
        else if (!paused && stage == Stage.Paused)
            Stage = Stage.Playing;
    }

    /// <summary>Drops something at a place: the game's own drops, and the check's.</summary>
    public Falling Drop(Kind kind, double x, double y, double speedY)
    {
        var f = new Falling
        {
            Kind = kind,
            X = x,
            Y = y,
            SpeedY = speedY,
            SpeedX = kind == Kind.Rock ? (random.NextDouble() - 0.5) * 60 : 0,
            Spin = (random.NextDouble() - 0.5) * (kind == Kind.Rock ? 180 : 120),
            Angle = random.NextDouble() * 360,
            Radius = kind switch { Kind.Star => 25, Kind.Shield => 17, _ => 22 + random.NextDouble() * 14 },
            Shape = random.Next(4),
        };
        falling.Add(f);
        return f;
    }

    /// <summary>
    /// Moves the game on by some seconds, in steps of at most a twentieth, so a slow frame moves it as far as quick ones
    /// would without things jumping through the catcher; a long stall counts as a quarter of a second.
    /// </summary>
    public void Step(double seconds)
    {
        for (double left = Math.Min(seconds, 0.25); left > 0 && stage == Stage.Playing; left -= 0.05)
            StepBy(Math.Min(left, 0.05));
    }

    void StepBy(double dt)
    {
        playing += dt;
        invulnerable = Math.Max(0, invulnerable - dt);

        double half = CatcherWidth / 2;
        CatcherX = Math.Clamp(CatcherX + Steer * CatcherSpeed * dt, half + 16, Width - half - 16);

        // Faster and busier over the first two minutes: a drop every 0.85 s at first, every 0.3 s by then.
        double ramp = Math.Min(1, playing / 120);
        untilNext -= dt;
        if (Spawns && untilNext <= 0)
        {
            untilNext = 0.85 - 0.55 * ramp + random.NextDouble() * 0.2;
            double roll = random.NextDouble();
            Kind kind = roll < 0.035 && !shield ? Kind.Shield : roll < 0.3 + 0.2 * ramp ? Kind.Rock : Kind.Star;
            Drop(kind, 60 + random.NextDouble() * (Width - 120), -40, 200 + 300 * ramp + random.NextDouble() * 80);
        }

        for (int i = falling.Count - 1; i >= 0; i--)
        {
            Falling f = falling[i];
            f.Y += f.SpeedY * dt;
            f.X += f.SpeedX * dt;
            f.Angle += f.Spin * dt;
            if (Touches(f))
            {
                falling.RemoveAt(i);
                Collide(f);
                if (stage != Stage.Playing)
                    return;
            }
            else if (f.Y - f.Radius > Height)
            {
                falling.RemoveAt(i);
                if (f.Kind == Kind.Star)
                {
                    streak = 0;
                    Multiplier = 1;
                    Missed?.Invoke(f);
                }
            }
        }
    }

    // Whether a falling thing's circle meets the catcher's box.
    bool Touches(Falling f)
    {
        double nearX = Math.Clamp(f.X, CatcherX - CatcherWidth / 2, CatcherX + CatcherWidth / 2);
        double nearY = Math.Clamp(f.Y, CatcherY, CatcherY + CatcherHeight);
        double dx = f.X - nearX, dy = f.Y - nearY;
        return dx * dx + dy * dy <= f.Radius * f.Radius * 0.8;
    }

    void Collide(Falling f)
    {
        switch (f.Kind)
        {
            case Kind.Star:
                int points = 10 * multiplier;
                Score += points;
                streak++;
                if (streak % 5 == 0)
                    Multiplier = Math.Min(MostMultiplier, multiplier + 1);
                Caught?.Invoke(f, points);
                break;
            case Kind.Shield:
                HasShield = true;
                ShieldTaken?.Invoke(f);
                break;
            case Kind.Rock when invulnerable > 0:
                break;
            case Kind.Rock when shield:
                HasShield = false;
                invulnerable = 0.6;
                Hit?.Invoke(f, true);
                break;
            case Kind.Rock:
                Lives--;
                streak = 0;
                Multiplier = 1;
                invulnerable = 1.4;
                Hit?.Invoke(f, false);
                if (lives <= 0)
                    End();
                break;
        }
    }

    void End()
    {
        if (score > best)
        {
            Best = score;
            IsNewBest = true;
            Changed(nameof(IsNewBest));
        }
        Stage = Stage.Over;
        GameOver?.Invoke();
    }

    bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Changed(name);
        return true;
    }

    void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
