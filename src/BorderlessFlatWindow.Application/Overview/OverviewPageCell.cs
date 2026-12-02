using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Overview;

public readonly record struct OverviewPageCell(RectD Bounds, string Name, PointD CameraPosition, int Viewport = -1);
