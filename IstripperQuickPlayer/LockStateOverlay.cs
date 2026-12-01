using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;

namespace IStripperQuickPlayer;

internal sealed class LockStateOverlay : Form
{
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExLayered = 0x80000;
    private const int WsExNoActivate = 0x08000000;
    private const int DwmExtendedFrameBounds = 9;
    private static LockStateOverlay? current;

    private readonly bool locked;
    private readonly Image? image;
    private readonly string? text;
    private readonly bool statusText;
    private readonly System.Windows.Forms.Timer closeTimer = new() { Interval = 900 };
    private readonly System.Windows.Forms.Timer? imageLayoutTimer;

    private LockStateOverlay(Rectangle bounds, bool locked, Image? image = null,
        string? text = null, bool statusText = false, Func<Rectangle>? getClipBounds = null,
        bool largeImage = false)
    {
        this.locked = locked;
        this.image = image == null ? null : new Bitmap(image);
        this.text = text;
        this.statusText = statusText;
        if (image != null) closeTimer.Interval = 4_000;
        if (statusText) closeTimer.Interval = 5_000;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = image != null ? Color.Black : text != null
            ? Color.FromArgb(45, 45, 45)
            : locked ? Color.FromArgb(145, 25, 40)
            : Color.FromArgb(15, 115, 75);
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.None;
        Opacity = 0;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        if (!bounds.IsEmpty)
            Bounds = bounds;

        if (this.image is Image cover && getClipBounds != null)
        {
            imageLayoutTimer = new() { Interval = 60 };
            imageLayoutTimer.Tick += (_, _) => TryPresentImage();
            Shown += (_, _) =>
            {
                closeTimer.Start();
                imageLayoutTimer.Start();
                TryPresentImage();
            };

            void TryPresentImage()
            {
                Rectangle clip = getClipBounds();
                Rectangle layout = clip.IsEmpty ? Rectangle.Empty :
                    CalculateImageBounds(clip, cover.Size, Screen.FromRectangle(clip).WorkingArea,
                        largeImage);
                if (layout.IsEmpty)
                    return;

                imageLayoutTimer.Stop();
                Bounds = layout;
                ApplyRoundedRegion();
                Opacity = 0.88;
                closeTimer.Stop();
                closeTimer.Start();
            }
        }
        else
        {
            Shown += (_, _) =>
            {
                ApplyRoundedRegion();
                Refresh();
                Opacity = 0.88;
                closeTimer.Start();
            };
        }

        closeTimer.Tick += (_, _) => Close();
        FormClosed += (_, _) =>
        {
            closeTimer.Dispose();
            if (ReferenceEquals(current, this))
                current = null;
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            image?.Dispose();
            imageLayoutTimer?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        if (image != null)
            e.Cancel = true; // Image layout is calculated in physical pixels.
        base.OnDpiChanged(e);
    }

    private void ApplyRoundedRegion()
    {
        using GraphicsPath path = new();
        float corner = Math.Min(ClientSize.Width, ClientSize.Height) * 0.14f;
        path.AddArc(0, 0, corner, corner, 180, 90);
        path.AddArc(ClientSize.Width - corner, 0, corner, corner, 270, 90);
        path.AddArc(ClientSize.Width - corner, ClientSize.Height - corner,
            corner, corner, 0, 90);
        path.AddArc(0, ClientSize.Height - corner, corner, corner, 90, 90);
        path.CloseFigure();
        Region = new Region(path);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= WsExTransparent | WsExToolWindow |
                WsExLayered | WsExNoActivate;
            return parameters;
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x84) // WM_NCHITTEST
        {
            message.Result = new IntPtr(-1); // HTTRANSPARENT
            return;
        }
        base.WndProc(ref message);
    }

    internal static void ShowForProcess(int processId, bool locked)
    {
        if (processId == 0 || !TryGetMovieWindowBounds(processId,
            out Rectangle movieBounds, out int movieDpi))
            return;

        current?.Close();
        current = new LockStateOverlay(CalculateBounds(movieBounds, movieDpi), locked);
        current.Show();
    }

    internal static void ShowForWindow(Form window, bool locked)
    {
        if (!window.IsHandleCreated || window.Bounds.IsEmpty)
            return;
        current?.Close();
        current = new LockStateOverlay(CalculateBounds(window.Bounds,
            (int)GetDpiForWindow(window.Handle)), locked);
        current.Show();
    }

    internal static void ShowImage(Image image, Func<Rectangle> getClipBounds, bool large = false)
    {
        current?.Close();
        current = new LockStateOverlay(Rectangle.Empty, false, image,
            getClipBounds: getClipBounds, largeImage: large);
        current.Show();
    }

    internal static Rectangle GetMovieClipBounds(int processId, IntPtr preferred,
        ref IntPtr lastWindow)
    {
        if (processId == 0)
            return Rectangle.Empty;
        if (TryGetClipBounds(preferred, out Rectangle bounds))
        {
            lastWindow = preferred;
            return bounds;
        }
        if (lastWindow != preferred && TryGetClipBounds(lastWindow, out bounds))
            return bounds;
        lastWindow = FindMovieWindow(processId, visibleOnly: true);
        return TryGetClipBounds(lastWindow, out bounds) ? bounds : Rectangle.Empty;
    }

    private static bool TryGetClipBounds(IntPtr window, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        if (window == IntPtr.Zero || !IsWindowVisible(window))
            return false;

        if (DwmGetWindowAttribute(window, DwmExtendedFrameBounds,
            out NativeRectangle frame, Marshal.SizeOf<NativeRectangle>()) == 0)
            bounds = Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            TryGetWindowBounds(window, out bounds);
        return bounds.Width > 15 && bounds.Height > 15;
    }

    internal static void ShowTextForProcess(int processId, string text)
    {
        if (processId == 0 || !TryGetMovieWindowBounds(processId,
            out Rectangle movieBounds, out int movieDpi))
            return;

        current?.Close();
        current = new LockStateOverlay(
            CalculateTextBounds(movieBounds, movieDpi), false, text: text);
        current.Show();
    }

    internal static void ShowTextForWindow(Form window, string text)
    {
        if (!window.IsHandleCreated || window.Bounds.IsEmpty)
            return;
        current?.Close();
        current = new LockStateOverlay(CalculateTextBounds(window.Bounds,
            (int)GetDpiForWindow(window.Handle)), false, text: text);
        current.Show();
    }

    internal static void ShowStatusForWindow(Form window, string text)
    {
        if (!window.IsHandleCreated || window.Bounds.IsEmpty)
            return;
        current?.Close();
        current = new LockStateOverlay(CalculateStatusBounds(window.Bounds,
            (int)GetDpiForWindow(window.Handle)), false, text: text,
            statusText: true);
        current.Show(window);
    }

    internal static IntPtr HideMovieWindowForProcess(int processId)
    {
        IntPtr window = FindMovieWindow(processId, visibleOnly: true);
        if (window != IntPtr.Zero)
            ShowWindowAsync(window, 0);
        return window;
    }

    internal static void HideRtxHdrWindowForProcess(int processId)
    {
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out int ownerProcessId);
            if (ownerProcessId != processId) return true;
            StringBuilder className = new(128);
            if (GetClassName(window, className, className.Capacity) != 0 &&
                className.ToString() == "IStripperQuickPlayerRtxHdrOverlay")
                ShowWindowAsync(window, 0);
            return true;
        }, IntPtr.Zero);
    }

    internal static void ShowMovieWindow(IntPtr window)
    {
        if (window != IntPtr.Zero && IsWindow(window))
            ShowWindowAsync(window, 4);
    }

    internal static IntPtr ResolveMovieWindowForProcess(int processId,
        IntPtr preferred)
    {
        IntPtr visible = FindMovieWindow(processId, visibleOnly: true);
        if (visible != IntPtr.Zero) return visible;
        if (preferred != IntPtr.Zero && IsWindow(preferred)) return preferred;
        return FindMovieWindow(processId, visibleOnly: false);
    }

    internal static bool TryGetWindowBounds(IntPtr window, out Rectangle bounds)
    {
        if (window != IntPtr.Zero && IsWindow(window) &&
            GetWindowRect(window, out NativeRectangle rectangle))
        {
            bounds = Rectangle.FromLTRB(rectangle.Left, rectangle.Top,
                rectangle.Right, rectangle.Bottom);
            return bounds.Width > 0 && bounds.Height > 0;
        }
        bounds = Rectangle.Empty;
        return false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        if (image != null)
        {
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(image, ClientRectangle);
            return;
        }

        if (text != null)
        {
            float badgeSize = Math.Min(ClientSize.Width, ClientSize.Height);
            float fontSize = statusText ? badgeSize * 0.24f : badgeSize * 0.26f;
            using SolidBrush textBrush = new(Color.White);
            using StringFormat centered = new()
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = statusText ? 0 : StringFormatFlags.NoWrap,
                Trimming = StringTrimming.None
            };
            using (Font measureFont = new(FontFamily.GenericSansSerif,
                fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                SizeF measured = e.Graphics.MeasureString(text, measureFont,
                    int.MaxValue, centered);
                float availableWidth = ClientSize.Width * 0.84f;
                if (measured.Width > availableWidth)
                    fontSize *= availableWidth / measured.Width;
            }
            using Font font = new(FontFamily.GenericSansSerif,
                Math.Max(8, fontSize), FontStyle.Bold, GraphicsUnit.Pixel);
            e.Graphics.DrawString(text, font, textBrush, ClientRectangle, centered);
            return;
        }

        float size = Math.Min(ClientSize.Width, ClientSize.Height);
        float verticalOffset = size * 0.06f;
        float bodyTop = size * 0.45f + verticalOffset;
        RectangleF body = new(size * 0.18f, bodyTop,
            size * 0.64f, size * 0.38f);
        using SolidBrush white = new(Color.White);
        FillRoundedRectangle(e.Graphics, white, body, size * 0.07f);

        using Pen shackle = new(Color.White, size * 0.09f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        RectangleF arc = locked
            ? new(size * 0.30f, size * 0.10f + verticalOffset, size * 0.40f, size * 0.48f)
            : new(size * 0.30f, size * 0.08f + verticalOffset, size * 0.40f, size * 0.42f);
        e.Graphics.DrawArc(shackle, arc, 180, 180);
        e.Graphics.DrawLine(shackle, arc.Left, arc.Top + arc.Height / 2,
            arc.Left, bodyTop);
        if (locked)
        {
            e.Graphics.DrawLine(shackle, arc.Right, arc.Top + arc.Height / 2,
                arc.Right, bodyTop);
        }

        using SolidBrush keyhole = new(BackColor);
        e.Graphics.FillEllipse(keyhole, size * 0.45f, size * 0.56f + verticalOffset,
            size * 0.10f, size * 0.10f);
        e.Graphics.FillRectangle(keyhole, size * 0.48f, size * 0.63f + verticalOffset,
            size * 0.04f, size * 0.10f);
    }

    private static Rectangle CalculateBounds(Rectangle movieBounds, int movieDpi)
    {
        int available = Math.Min(movieBounds.Width, movieBounds.Height);
        int size = available * 3 * movieDpi / (10 * (int)GetDpiForSystem());
        return new Rectangle(
            movieBounds.Left + (movieBounds.Width - size) / 2,
            movieBounds.Top + (movieBounds.Height - size) / 2,
            size, size);
    }

    private static Rectangle CalculateImageBounds(Rectangle movieBounds,
        Size imageSize, Rectangle workingArea, bool large = false)
    {
        Rectangle visibleClip = Rectangle.Intersect(movieBounds, workingArea);
        if (visibleClip.Width <= 0 || visibleClip.Height <= 0)
            return Rectangle.Empty;

        // Both rectangles use physical pixels. Size the card consistently across clips and DPI settings.
        double fraction = large ? 0.50 : 0.30;
        double scale = Math.Min(workingArea.Height * fraction / imageSize.Height,
            workingArea.Width * fraction / imageSize.Width);
        int width = Math.Max(1, (int)Math.Round(imageSize.Width * scale));
        int height = Math.Max(1, (int)Math.Round(imageSize.Height * scale));
        int left = Math.Clamp(visibleClip.Left + (visibleClip.Width - width) / 2,
            workingArea.Left, workingArea.Right - width);
        int top = Math.Clamp(visibleClip.Top + (visibleClip.Height - height) / 2,
            workingArea.Top, workingArea.Bottom - height);
        return new Rectangle(left, top, width, height);
    }

    internal static bool VerifyImageSizing()
    {
        Size image = new(100, 150);
        Rectangle monitor = new(0, 0, 1920, 1080);
        Rectangle compactClip = new(760, 340, 400, 400);
        Rectangle expandedClip = new(360, 140, 1200, 800);
        Rectangle card = CalculateImageBounds(compactClip, image, monitor);
        Rectangle largeCard = CalculateImageBounds(compactClip, image, monitor, large: true);
        Rectangle expandedCard = CalculateImageBounds(expandedClip, image, monitor);

        Rectangle secondaryMonitor = new(-3840, 0, 3840, 2160);
        Rectangle lowerClip = new(-2300, 1640, 760, 680);
        Rectangle lowerCard = CalculateImageBounds(lowerClip, image, secondaryMonitor);
        Rectangle largeLowerCard = CalculateImageBounds(lowerClip, image, secondaryMonitor, large: true);
        Rectangle centeredCard = CalculateImageBounds(
            new Rectangle(-2320, 720, 800, 720), image, secondaryMonitor);
        Rectangle coveredTaskbar = CalculateImageBounds(
            lowerClip, image, new Rectangle(-3840, 0, 3840, 2080));

        Rectangle paddedClip = new(100, 100, 1200, 900);
        Rectangle foreground = GetAlphaContentBounds(
            [0, 0, 0, 0, 255, 0, 0, 0, 0, 0, 0, 0], new Size(4, 3), paddedClip);
        return foreground == new Rectangle(100, 400, 300, 300) &&
            CalculateImageBounds(foreground, image, monitor) == new Rectangle(142, 388, 216, 324) &&
            MapContentBounds(foreground, paddedClip,
                new Rectangle(-1200, 100, 600, 450)) == new Rectangle(-1200, 250, 150, 150) &&
            GetAlphaContentBounds([0], new Size(1, 1), paddedClip).IsEmpty &&
            card == new Rectangle(852, 378, 216, 324) &&
            largeCard == new Rectangle(780, 270, 360, 540) &&
            expandedCard == card &&
            centeredCard == new Rectangle(-2136, 756, 432, 648) &&
            lowerCard == new Rectangle(-2136, 1512, 432, 648) &&
            largeLowerCard == new Rectangle(-2280, 1080, 720, 1080) &&
            coveredTaskbar.Bottom == 2080 &&
            CalculateImageBounds(new Rectangle(-2400, -300, 600, 400), image, monitor).IsEmpty;
    }

    internal static Rectangle GetAlphaContentBounds(ReadOnlySpan<byte> pixels,
        Size mask, Rectangle frame)
    {
        int left = mask.Width, right = 0, top = mask.Height, bottom = 0;
        for (int y = 0; y < mask.Height; y++)
        {
            for (int x = 0; x < mask.Width; x++)
            {
                if (pixels[y * mask.Width + x] < 128)
                    continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x + 1);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y + 1);
            }
        }
        if (right == 0)
            return Rectangle.Empty;
        return MapContentBounds(Rectangle.FromLTRB(left, top, right, bottom),
            new Rectangle(Point.Empty, mask), frame);
    }

    internal static Rectangle MapContentBounds(Rectangle content, Rectangle source, Rectangle target)
    {
        Rectangle clipped = Rectangle.Intersect(content, source);
        if (clipped.Width <= 0 || clipped.Height <= 0 || target.Width <= 0 || target.Height <= 0)
            return Rectangle.Empty;
        return Rectangle.FromLTRB(
            target.Left + (int)((long)(clipped.Left - source.Left) * target.Width / source.Width),
            target.Top + (int)((long)(clipped.Top - source.Top) * target.Height / source.Height),
            target.Left + (int)(((long)(clipped.Right - source.Left) * target.Width + source.Width - 1) / source.Width),
            target.Top + (int)(((long)(clipped.Bottom - source.Top) * target.Height + source.Height - 1) / source.Height));
    }

    private static Rectangle CalculateTextBounds(Rectangle movieBounds, int movieDpi)
    {
        Rectangle lockBounds = CalculateBounds(movieBounds, movieDpi);
        int size = lockBounds.Width / 2;
        return new Rectangle(
            movieBounds.Left + (movieBounds.Width - size) / 2,
            movieBounds.Top + (movieBounds.Height - size) / 2,
            size, size);
    }

    private static Rectangle CalculateStatusBounds(Rectangle movieBounds,
        int movieDpi)
    {
        float scale = movieDpi / (float)GetDpiForSystem();
        int margin = Math.Max(6, (int)Math.Round(10 * scale));
        int width = Math.Min(movieBounds.Width - margin * 2,
            Math.Max((int)Math.Round(300 * scale), movieBounds.Width * 3 / 4));
        int height = Math.Min(movieBounds.Height - margin * 2,
            Math.Max((int)Math.Round(58 * scale), movieBounds.Height / 9));
        return new Rectangle(movieBounds.Left + (movieBounds.Width - width) / 2,
            movieBounds.Top + margin, Math.Max(1, width), Math.Max(1, height));
    }

    private static void FillRoundedRectangle(Graphics graphics, Brush brush,
        RectangleF rectangle, float radius)
    {
        float diameter = radius * 2;
        graphics.FillRectangle(brush, rectangle.Left + radius, rectangle.Top,
            rectangle.Width - diameter, rectangle.Height);
        graphics.FillRectangle(brush, rectangle.Left, rectangle.Top + radius,
            rectangle.Width, rectangle.Height - diameter);
        graphics.FillEllipse(brush, rectangle.Left, rectangle.Top, diameter, diameter);
        graphics.FillEllipse(brush, rectangle.Right - diameter, rectangle.Top, diameter, diameter);
        graphics.FillEllipse(brush, rectangle.Left, rectangle.Bottom - diameter, diameter, diameter);
        graphics.FillEllipse(brush, rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter);
    }

    private static bool TryGetMovieWindowBounds(int processId, out Rectangle bounds,
        out int dpi)
    {
        IntPtr movieWindow = FindMovieWindow(processId, visibleOnly: true);
        if (movieWindow != IntPtr.Zero &&
            GetWindowRect(movieWindow, out NativeRectangle rectangle))
        {
            bounds = Rectangle.FromLTRB(rectangle.Left, rectangle.Top,
                rectangle.Right, rectangle.Bottom);
            dpi = (int)GetDpiForWindow(movieWindow);
            return bounds.Width > 0 && bounds.Height > 0;
        }
        bounds = Rectangle.Empty;
        dpi = 96;
        return false;
    }

    private static IntPtr FindMovieWindow(int processId, bool visibleOnly)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out int ownerProcessId);
            if (ownerProcessId != processId ||
                visibleOnly && !IsWindowVisible(window))
                return true;

            StringBuilder className = new(128);
            if (GetClassName(window, className, className.Capacity) == 0 ||
                !IsMovieWindowCandidate(className.ToString(),
                    GetWindowLongPtr(window, -20).ToInt64(),
                    GetWindow(window, 4) != IntPtr.Zero))
                return true;

            found = window;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    internal static bool IsMovieWindowCandidate(string className,
        long extendedStyle, bool hasOwner) =>
        className.Contains("QWindowToolSaveBits",
            StringComparison.Ordinal) &&
        (extendedStyle & WsExLayered) != 0 &&
        !hasOwner;

#if DEBUG
    static LockStateOverlay()
    {
        Rectangle bounds = CalculateBounds(new Rectangle(100, 200, 300, 600),
            (int)GetDpiForSystem());
        Debug.Assert(bounds == new Rectangle(205, 455, 90, 90));
        Rectangle imageBounds = CalculateImageBounds(
            new Rectangle(100, 200, 300, 600), new Size(100, 150),
            new Rectangle(0, 0, 1920, 1080));
        Debug.Assert(imageBounds == new Rectangle(142, 338, 216, 324));
        Rectangle textBounds = CalculateTextBounds(
            new Rectangle(100, 200, 300, 600), (int)GetDpiForSystem());
        Debug.Assert(textBounds == new Rectangle(227, 477, 45, 45));
    }
#endif

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr window, int command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maximumCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRectangle rectangle);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute,
        out NativeRectangle value, int size);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
}
