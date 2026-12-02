using System;

namespace GaiaDesktop.WinUI.Helpers;

internal static class DialogViewport
{
    public static (double Width, double Height) Constrain(
        double windowWidth,
        double windowHeight,
        double preferredWidth,
        double preferredHeight,
        double verticalChrome = 200)
    {
        return (
            ConstrainDimension(windowWidth, preferredWidth, 96),
            ConstrainDimension(windowHeight, preferredHeight, verticalChrome));
    }

    private static double ConstrainDimension(double available, double preferred, double chrome)
    {
        if (!double.IsFinite(available) || !double.IsFinite(preferred))
        {
            return 0;
        }

        return Math.Min(Math.Max(0, preferred), Math.Max(0, available - chrome));
    }
}
