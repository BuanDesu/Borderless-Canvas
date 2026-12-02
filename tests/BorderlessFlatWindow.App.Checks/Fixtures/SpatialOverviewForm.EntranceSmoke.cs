using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Presentation;

namespace BorderlessFlatWindow.App;

internal sealed partial class SpatialOverviewForm
{
    internal void SetSmokeEntrance(double progress)
    {
        if (!showWithoutActivation) throw new InvalidOperationException("Synthetic rendering only.");
        if (!sceneReady) PrepareSceneEntrance();
        entering = true;
        entranceProgress = OverviewMotion.Ease(progress);
        scene?.Seek(entranceProgress);
        AnimateScenePreviews();
    }

    internal void EndSmokeEntrance() => CompleteEntrance();
}
