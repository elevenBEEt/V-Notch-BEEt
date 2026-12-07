using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using VNotch.Presenters;
using VNotch.Services;
using Xunit;

namespace VNotch.Tests;

[Collection("Localization")]
public sealed class KaraokeLyricsPresenterTests
{
    private const double Pending = 100 / 255.0;

    private static TextBlock[] Letters(TextBlock block) => block.Inlines.OfType<InlineUIContainer>()
        .SelectMany(container => ((StackPanel)container.Child).Children.OfType<TextBlock>())
        .ToArray();

    private static TranslateTransform Lift(TextBlock letter) =>
        (TranslateTransform)((TransformGroup)letter.RenderTransform).Children[1];

    private static ScaleTransform Zoom(TextBlock letter) =>
        (ScaleTransform)((TransformGroup)letter.RenderTransform).Children[0];

    private static void AssertSettled(TextBlock letter, double opacity)
    {
        Assert.Equal(opacity, letter.Opacity, 3);
        Assert.Equal(0, Lift(letter).Y, 3);
        Assert.Equal(1, Zoom(letter).ScaleX, 3);
    }

    private static LyricLine TwoWords => new(TimeSpan.Zero, "Word word", new[]
    {
        new LyricWord(TimeSpan.Zero, TimeSpan.FromSeconds(0.5), 0, 4),
        new LyricWord(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(6), 5, 4)
    });

    [Fact]
    public void LettersFollowTheHeadThroughGapsAndBackwardSeeks() => SharedStaTestRunner.Run(() =>
    {
        bool previous = AnimationConfig.ReduceMotion;
        AnimationConfig.SetReduceMotion(false);
        var presenter = new KaraokeLyricsPresenter();
        try
        {
            var block = new TextBlock { Foreground = Brushes.White };
            presenter.SetLine(block, new(TimeSpan.FromSeconds(1), "Đi qua", new[]
            {
                new LyricWord(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), 0, 2),
                new LyricWord(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), 3, 3)
            }));
            var letters = Letters(block);
            Assert.Equal(["Đ", "i", "q", "u", "a"], letters.Select(l => l.Text));

            // Halfway through the first word: its first letter is sung, the rest wait.
            presenter.Update(TimeSpan.FromSeconds(1.5), false);
            Assert.Equal(1, letters[0].Opacity, 3);
            Assert.All(letters[1..], l => Assert.Equal(Pending, l.Opacity, 3));

            // In the gap the first word is lit and settled; the second still waits.
            presenter.Update(TimeSpan.FromSeconds(2.5), false);
            AssertSettled(letters[0], 1);
            AssertSettled(letters[1], 1);
            Assert.All(letters[2..], l => AssertSettled(l, Pending));

            // Halfway through the second word: "u" is half lit and on top of the wave.
            presenter.Update(TimeSpan.FromSeconds(3.5), false);
            Assert.Equal(1, letters[2].Opacity, 3);
            Assert.InRange(letters[3].Opacity, Pending + 0.1, 0.9);
            Assert.True(Lift(letters[3]).Y < -1.4, $"lift {Lift(letters[3]).Y}");
            Assert.True(Zoom(letters[3]).ScaleX > 1.08, $"zoom {Zoom(letters[3]).ScaleX}");
            Assert.Equal(Pending, letters[4].Opacity, 3);

            // A backward seek before the line resets every letter, including those left mid-wave.
            presenter.Update(TimeSpan.FromSeconds(0.5), false);
            Assert.All(letters, l => AssertSettled(l, Pending));

            presenter.SetLine(block, new(TimeSpan.Zero, "Plain lyrics"));
            presenter.Update(TimeSpan.FromSeconds(3), true);
            Assert.Equal("Plain lyrics", block.Text);
            Assert.False(presenter.IsRendering);
        }
        finally { presenter.Clear(); AnimationConfig.SetReduceMotion(previous); }
    });

    [Fact]
    public void SeekingPastTheWholeLineAndBackSettlesEveryLetter() => SharedStaTestRunner.Run(() =>
    {
        var presenter = new KaraokeLyricsPresenter();
        var block = new TextBlock();
        presenter.SetLine(block, TwoWords);
        var letters = Letters(block);
        Assert.Equal(8, letters.Length);
        presenter.Update(TimeSpan.FromSeconds(10), false);
        Assert.All(letters, l => AssertSettled(l, 1));
        presenter.Update(TimeSpan.Zero, false);
        Assert.All(letters, l => AssertSettled(l, Pending));
        presenter.Clear();
    });

    [Fact]
    public void TheFrameLoopRunsOnlyWhileTheLineMoves() => SharedStaTestRunner.Run(() =>
    {
        var presenter = new KaraokeLyricsPresenter();
        var block = new TextBlock();
        presenter.SetLine(block, TwoWords);
        var letters = Letters(block);

        presenter.Update(TimeSpan.FromSeconds(0.2), true);
        Assert.True(presenter.IsRendering);
        Assert.False(presenter.IsWaitingForNextWord);

        // A long gap: the loop stops, the sung word is left settled and a timer waits for the next word.
        presenter.Update(TimeSpan.FromSeconds(2), true);
        Assert.False(presenter.IsRendering);
        Assert.True(presenter.IsWaitingForNextWord);
        Assert.All(letters[..4], l => AssertSettled(l, 1));
        Assert.All(letters[4..], l => AssertSettled(l, Pending));

        // Just before the next word the loop is already running.
        presenter.Update(TimeSpan.FromSeconds(4.98), true);
        Assert.True(presenter.IsRendering);
        Assert.False(presenter.IsWaitingForNextWord);

        // After the last word has settled nothing is left to animate.
        presenter.Update(TimeSpan.FromSeconds(10), true);
        Assert.False(presenter.IsRendering);
        Assert.False(presenter.IsWaitingForNextWord);

        presenter.Update(TimeSpan.FromSeconds(5.5), true);
        Assert.True(presenter.IsRendering);
        presenter.Update(TimeSpan.FromSeconds(5.5), false);
        Assert.False(presenter.IsRendering);
        Assert.False(presenter.IsWaitingForNextWord);

        presenter.Update(TimeSpan.FromSeconds(2), true);
        presenter.Clear();
        Assert.False(presenter.IsRendering);
        Assert.False(presenter.IsWaitingForNextWord);
    });

    [Fact]
    public void ASteadyPlaybackTickDoesNotAllocate() => SharedStaTestRunner.Run(() =>
    {
        var presenter = new KaraokeLyricsPresenter();
        presenter.SetLine(new TextBlock(), new(TimeSpan.Zero, "Word", new[] { new LyricWord(TimeSpan.Zero, TimeSpan.FromSeconds(4), 0, 4) }));
        presenter.Update(TimeSpan.FromSeconds(1), false);
        for (int i = 0; i < 100; i++) presenter.Update(TimeSpan.FromSeconds(1), false);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) presenter.Update(TimeSpan.FromSeconds(1), false);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        presenter.Clear();
    });

    [Fact]
    public void AWordRevealsFromLeftToRightAfterWrapping() => SharedStaTestRunner.Run(() =>
    {
        var block = new TextBlock
        {
            Width = 190,
            FontSize = 32,
            FontFamily = new FontFamily("Consolas"),
            TextWrapping = System.Windows.TextWrapping.Wrap,
            Foreground = Brushes.White
        };
        var presenter = new KaraokeLyricsPresenter();
        presenter.SetLine(block, new(TimeSpan.Zero, "Above\nMMMMMMMM", new[]
        {
            new LyricWord(TimeSpan.Zero, TimeSpan.FromSeconds(1), 0, 5),
            new LyricWord(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), 6, 8)
        }));
        presenter.Update(TimeSpan.FromSeconds(1.5), false);
        block.Measure(new System.Windows.Size(190, 160));
        block.Arrange(new System.Windows.Rect(0, 0, 190, block.DesiredSize.Height));
        block.UpdateLayout();
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(190, (int)block.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(block);
        byte[] pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        long left = 0, right = 0;
        for (int y = image.PixelHeight / 2; y < image.PixelHeight; y++)
            for (int x = 0; x < 154; x++)
                if (x < 77) left += pixels[(y * image.PixelWidth + x) * 4 + 3];
                else right += pixels[(y * image.PixelWidth + x) * 4 + 3];
        Assert.True(left > right * 1.4, $"The active word should reveal locally after wrapping: left={left}, right={right}");
        presenter.Clear();
    });
}
