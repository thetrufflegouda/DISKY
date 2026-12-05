using System.Runtime.InteropServices;

namespace Disky;

internal static class InstrumentSize
{
    public const int Width = 560;
    public const int Height = 575;
    public const int ResizeMessage = 0x0214;

    public static Size AtDpi(int dpi) => new((int)Math.Ceiling(Width * dpi / 96d), (int)Math.Ceiling(Height * dpi / 96d));

    public static Rectangle Fit(Size client)
    {
        double scale = Math.Min(client.Width / (double)Width, client.Height / (double)Height);
        int width = (int)Math.Round(Width * scale);
        int height = (int)Math.Round(Height * scale);
        return new((client.Width - width) / 2, (client.Height - height) / 2, width, height);
    }

    public static bool KeepAspect(nint dragRect, int edge, Size outer, Size client, Size minimumClient)
    {
        if (dragRect == nint.Zero || edge is < 1 or > 8)
            return false;

        var bounds = Marshal.PtrToStructure<DragBounds>(dragRect);
        bounds = Constrain(bounds, edge, outer - client, client, minimumClient);
        Marshal.StructureToPtr(bounds, dragRect, false);
        return true;
    }

    internal static DragBounds Constrain(DragBounds bounds, int edge, Size chrome, Size currentClient, Size minimum)
    {
        int requestedWidth = bounds.Right - bounds.Left - chrome.Width;
        int requestedHeight = bounds.Bottom - bounds.Top - chrome.Height;
        bool verticalEdge = edge is 3 or 6;
        bool horizontalEdge = edge is 1 or 2;
        bool heightDrivesCorner = Math.Abs(requestedHeight - currentClient.Height) * Width >
                                  Math.Abs(requestedWidth - currentClient.Width) * Height;
        bool resizeFromHeight = verticalEdge || (!horizontalEdge && heightDrivesCorner);
        int width = resizeFromHeight ? (int)Math.Round(requestedHeight * Width / (double)Height) : requestedWidth;
        width = Math.Max(Math.Max(width, minimum.Width), (int)Math.Ceiling(minimum.Height * Width / (double)Height));
        int height = Math.Max(minimum.Height, (int)Math.Round(width * Height / (double)Width));
        width += chrome.Width;
        height += chrome.Height;

        if (verticalEdge)
            bounds.Left = (bounds.Left + bounds.Right - width) / 2;
        else if (edge is 1 or 4 or 7)
            bounds.Left = bounds.Right - width;
        bounds.Right = bounds.Left + width;
        if (horizontalEdge)
            bounds.Top = (bounds.Top + bounds.Bottom - height) / 2;
        else if (edge is 3 or 4 or 5)
            bounds.Top = bounds.Bottom - height;
        bounds.Bottom = bounds.Top + height;
        return bounds;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DragBounds
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
