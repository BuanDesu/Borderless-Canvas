using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Core.Canvas;

public enum WindowLayoutTemplate { Snap, EqualColumns, MainAndStack, Quadrants }

/// <summary>Slot edges share pixel boundaries, including on odd-sized and negative-coordinate displays.</summary>
public static class WindowLayout
{
    public static IReadOnlyList<PixelRect> Slots(WindowLayoutTemplate template, PixelRect area)
    {
        if (!area.IsValid || area.Width < 2 || area.Height < 2) return [];
        var middleX = area.Left + area.Width / 2;
        var middleY = area.Top + area.Height / 2;
        PixelRect left = new(area.Left, area.Top, middleX, area.Bottom);
        PixelRect right = new(middleX, area.Top, area.Right, area.Bottom);
        PixelRect upperLeft = new(area.Left, area.Top, middleX, middleY);
        PixelRect upperRight = new(middleX, area.Top, area.Right, middleY);
        PixelRect lowerLeft = new(area.Left, middleY, middleX, area.Bottom);
        PixelRect lowerRight = new(middleX, middleY, area.Right, area.Bottom);
        return template switch
        {
            WindowLayoutTemplate.Snap => [left, right, upperLeft, upperRight, lowerLeft, lowerRight],
            WindowLayoutTemplate.EqualColumns => [left, right],
            WindowLayoutTemplate.MainAndStack => [left, upperRight, lowerRight],
            WindowLayoutTemplate.Quadrants => [upperLeft, upperRight, lowerLeft, lowerRight],
            _ => []
        };
    }
}
