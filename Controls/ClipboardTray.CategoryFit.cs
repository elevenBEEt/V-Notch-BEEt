using System.Windows;

namespace VNotch.Controls;

// Shrinks the category chips (text, icons, padding and gaps together) so the whole row fits
// the tray width instead of running off the right edge. The chips are resized for real rather
// than zoomed with a transform, so the selection pill and drag-to-reorder, which measure chip
// ActualWidth and positions, stay aligned. Below MinCategoryChipScale the row scrolls as before.
public sealed partial class ClipboardTray
{
    private const double MinCategoryChipScale = 0.6;
    private double _categoryChipScale = 1.0;

    private void FitCategoryChips()
    {
        if (_disposed || CategoryScroll == null || CategoryPanel == null) return;
        double viewport = CategoryScroll.ViewportWidth;
        double content = CategoryPanel.ActualWidth;
        if (viewport <= 0 || content <= 0) return;

        // Everything in a chip scales linearly, so the full-size width is content / scale.
        double naturalWidth = content / _categoryChipScale;
        double target = Math.Clamp(Math.Floor(viewport / naturalWidth * 100) / 100, MinCategoryChipScale, 1.0);
        if (Math.Abs(target - _categoryChipScale) < 0.01) return;

        _categoryChipScale = target;
        ApplyCategoryChipScale(target);
    }

    private void ApplyCategoryChipScale(double s)
    {
        Resources["CategoryChipFontSize"] = 12 * s;
        Resources["CategoryChipCountFontSize"] = 11 * s;
        Resources["CategoryChipIconSize"] = 13 * s;
        Resources["CategoryChipLockSize"] = 10 * s;
        // Vertical padding stays at 5 so the chips keep a comfortable click height.
        Resources["CategoryChipPadding"] = new Thickness(9 * s, 5, 9 * s, 5);
        Resources["CategoryChipMargin"] = new Thickness(0, 0, 4 * s, 0);
        Resources["CategoryChipIconGap"] = new Thickness(0, 0, 4 * s, 0);
        Resources["CategoryChipCountGap"] = new Thickness(5 * s, 0, 0, 0);
    }
}
