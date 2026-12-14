// Runs an animation over and over until it's cancelled. Avalonia's Animation.RunAsync refuses an animation whose
// IterationCount is Infinite ("Looping animations must not use the Run method"): the task it returns fails and the
// animation never moves. The call that runs a looping animation (Apply) isn't public, so this runs one pass at a time.
using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Animation;

namespace Adk360.Controls
{
    /// <summary>Runs an <see cref="Animation"/> again and again, as <c>IterationCount.Infinite</c> would.</summary>
    public static class AnimationLoop
    {
        /// <summary>
        /// Runs the animation on the control, one pass after another, until <paramref name="token"/> is cancelled. The
        /// animation's <see cref="Animation.IterationCount"/> is set to one pass. Call it on the UI thread; the task ends
        /// when it's cancelled.
        /// </summary>
        public static async Task RunLoopingAsync(this Animation animation, Animatable control, CancellationToken token)
        {
            if (animation == null)
                throw new ArgumentNullException(nameof(animation));
            animation.IterationCount = new IterationCount(1);
            try
            {
                while (!token.IsCancellationRequested)
                    await animation.RunAsync(control, token);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
}
