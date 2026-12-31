namespace Libert.World;

/// <summary>
/// The two visual representations used by the host. This is presentation policy,
/// not a simulation state: choosing a level never reads or writes an entity store.
/// </summary>
public enum PresentationDetail
{
    Detailed = 0,
    Simple = 1,
}

/// <summary>
/// Distance rules shared by the 2D and 3D views. A missing focus fails open, as
/// <see cref="Interest"/> does, so a broken focus can never freeze the view.
/// </summary>
public static class PresentationDetailRules
{
    /// <summary>Selects detailed or simple presentation for one located entity.</summary>
    public static PresentationDetail For(
        WorldPosition? focus, WorldPosition point, long detailRadiusCells)
        => focus is null || Interest.IsNear(focus.Value, point, detailRadiusCells)
            ? PresentationDetail.Detailed
            : PresentationDetail.Simple;

    /// <summary>
    /// Applies presentation culling without changing the active projection. The
    /// culling radius is deliberately a view argument, not the simulation radius
    /// stored in an entity or archive.
    /// </summary>
    public static bool IsVisible(
        WorldPosition? focus, WorldPosition point, long cullRadiusCells)
        => focus is null || Interest.IsNear(focus.Value, point, cullRadiusCells);
}
