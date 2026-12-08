// AnimationApp's view: the three ways to move things. A transition animates a property to each new value it's given;
// an Animation runs keyframes by itself; and XboxApp.Frame, raised once a frame on the UI thread, lets code set values
// by the clock. All three run on the UI thread. Its layout is in MainView.Layout.cs.
using System;
using System.Threading;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace AnimationApp;

sealed partial class MainView : UserControl
{
    readonly CancellationTokenSource pulsing = new();
    bool right;
    long frames;
    double since;

    public MainView(double seconds)
    {
        InitializeLayout();
        slide.Transitions = new Transitions
        {
            new DoubleTransition { Property = TranslateTransform.XProperty, Duration = TimeSpan.FromMilliseconds(600), Easing = Motion.EaseOut() },
        };
        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
        {
            if (e.Button != GamePadButton.A)
                return;
            right = !right;
            slide.X = right ? TrackWidth - SquareSize : 0;
            e.Handled = true;
        });

        var pulse = new Animation
        {
            Duration = TimeSpan.FromSeconds(1.6),
            IterationCount = IterationCount.Infinite,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 1.0) } },
                new KeyFrame { Cue = new Cue(0.5), Setters = { new Setter(OpacityProperty, 0.2) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0) } },
            },
        };
        _ = pulse.RunAsync(bar, pulsing.Token);

        XboxApp.Frame += OnFrame;
        DetachedFromVisualTree += (_, _) => { XboxApp.Frame -= OnFrame; pulsing.Cancel(); };
        Focusable = true;
        FocusHelper.Focus(this);

        if (seconds > 0)
            Checks.Run(seconds, async () =>
            {
                double angle = turn.Angle, opacity = bar.Opacity;
                Checks.Press(GamePadButton.A);
                await Checks.Wait(300);
                Checks.Check("the square is on its way", slide.X > 0 && slide.X < TrackWidth - SquareSize, "x " + slide.X.ToString("0"));
                await Checks.Wait(700);
                Checks.Check("the square got there", Math.Abs(slide.X - (TrackWidth - SquareSize)) < 1, "x " + slide.X.ToString("0"));
                Checks.Check("the spinner turned", turn.Angle != angle, "angle " + turn.Angle.ToString("0"));
                Checks.Check("the bar pulses", bar.Opacity != opacity, "opacity " + bar.Opacity.ToString("0.00"));
            });
    }

    // Once a drawn frame: a turn every two seconds, whatever the frame rate.
    void OnFrame()
    {
        turn.Angle = XboxApp.Now / 2000 * 360 % 360;
        frames++;
        if (XboxApp.Now - since >= 1000)
        {
            frameRate.Text = $"{frames * 1000 / (XboxApp.Now - since):0} frames a second";
            frames = 0;
            since = XboxApp.Now;
        }
    }
}
