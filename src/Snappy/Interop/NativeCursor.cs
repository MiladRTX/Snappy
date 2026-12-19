using Snappy.Geometry;

namespace Snappy.Interop;

internal static class NativeCursor
{
    /// <summary>The cursor position in physical virtual-desktop pixels.</summary>
    public static PhysicalPoint Position =>
        NativeMethods.GetCursorPos(out var point) ? new PhysicalPoint(point.X, point.Y) : default;

    /// <summary>Moves the cursor by a number of physical pixels; the app under it sees a normal mouse move.</summary>
    public static void MoveBy(int dx, int dy)
    {
        var from = Position;
        NativeMethods.SetCursorPos(from.X + dx, from.Y + dy);
    }
}
