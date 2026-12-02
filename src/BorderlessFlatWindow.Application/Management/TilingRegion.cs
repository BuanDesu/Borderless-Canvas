using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

/// <summary>A named page or a bounded tiling area. Window assignments live only in this session.</summary>
public sealed record TilingRegion(string Name, FibonacciTiling Layout, RectD? Area = null,
    IReadOnlyDictionary<Guid, string>? ApplicationMatches = null, bool Enabled = true,
    AutomaticTilingStrategy Strategy = AutomaticTilingStrategy.RecursiveHalves,
    Guid? ActiveStackWindow = null, AutomaticTitleStack? TitleStack = null);
