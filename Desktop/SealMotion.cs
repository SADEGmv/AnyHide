using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace AnyHide.Desktop;

internal sealed class SealMotion
{
    readonly BitmapImage[] frames = Enumerable.Range(0, 17)
        .Select(index => new BitmapImage(new Uri($"pack://application:,,,/Assets/hx-{index:D2}.png")))
        .ToArray();

    readonly BitmapImage[] scan = Enumerable.Range(0, 30)
        .Select(index => new BitmapImage(new Uri($"pack://application:,,,/Assets/xray-{index:D2}.png")))
        .ToArray();

    public static readonly TimeSpan ScanCycle = TimeSpan.FromSeconds(1.2);

    public void Scanning(Image image)
    {
        image.BeginAnimation(Image.SourceProperty, null);
        image.Source = scan[0];
        if (!SystemParameters.ClientAreaAnimation) return;

        var animation = new ObjectAnimationUsingKeyFrames
        {
            Duration = ScanCycle,
            RepeatBehavior = RepeatBehavior.Forever
        };
        for (int i = 0; i < scan.Length; i++)
            animation.KeyFrames.Add(new DiscreteObjectKeyFrame(scan[i], KeyTime.FromTimeSpan(ScanCycle * ((double)i / scan.Length))));
        image.BeginAnimation(Image.SourceProperty, animation);
    }

    public void Clear(Image image)
    {
        image.BeginAnimation(Image.SourceProperty, null);
        image.Source = null;
    }

    public void Reset(Image image, bool sealedState)
    {
        image.BeginAnimation(Image.SourceProperty, null);
        image.Source = frames[sealedState ? 16 : 0];
    }

    public void Complete(Image image, bool seal)
    {
        Reset(image, seal);
        if (!SystemParameters.ClientAreaAnimation) return;
        var motion = new ObjectAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(480),
            FillBehavior = FillBehavior.Stop
        };
        for (int index = 0; index < frames.Length; index++)
        {
            var frame = frames[seal ? index : 16-index];
            motion.KeyFrames.Add(new DiscreteObjectKeyFrame(frame, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(index*30))));
        }
        image.BeginAnimation(Image.SourceProperty, motion);
    }
}
