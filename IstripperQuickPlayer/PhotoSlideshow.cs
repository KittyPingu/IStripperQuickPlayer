using System.Diagnostics;
using System.Drawing.Drawing2D;
using IStripperQuickPlayer.DataModel;

namespace IStripperQuickPlayer;

internal sealed class PhotoSlideshow : Form
{
    private const double SlideSeconds = 30;
    private const double WipeSeconds = 1.4;
    private readonly CardPhotos photos;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 33 };
    private readonly Stopwatch clock = new();
    private readonly CancellationTokenSource lifetime = new();
    private Image? current, upcoming;
    private int index, upcomingIndex;
    private double? wipeStarted;
    private bool advanceRequested;
    private string status = "Loading photo…";

    internal PhotoSlideshow(CardPhotos photos, int start, Rectangle screen)
    {
        this.photos = photos;
        index = start;
        Text = "Photo slideshow";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = screen;
        BackColor = Color.Black;
        ForeColor = Color.White;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        timer.Tick += (_, _) => AdvanceFrame();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await LoadSlideAsync(first: true);
    }

    private async Task LoadSlideAsync(bool first)
    {
        int count = photos.getNumberOfPhotos();
        var token = lifetime.Token;
        int candidates = first ? count : count - 1;
        for (int offset = 0; offset < candidates && !token.IsCancellationRequested; offset++)
        {
            int candidate = (index + offset + (first ? 0 : 1)) % count;
            Image? loaded;
            try { loaded = await Task.Run(() => photos.getPhoto(candidate)); }
            catch (Exception ex) { Debug.WriteLine(ex); continue; }
            if (token.IsCancellationRequested)
            {
                loaded?.Dispose();
                return;
            }
            if (loaded == null) continue;
            if (first)
            {
                current = loaded;
                index = candidate;
                clock.Restart();
                timer.Start();
                Invalidate();
                await LoadSlideAsync(first: false);
            }
            else
            {
                upcoming = loaded;
                upcomingIndex = candidate;
            }
            return;
        }
        if (first && !token.IsCancellationRequested)
        {
            status = "No photos could be opened. Press Esc to return.";
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && current != null && wipeStarted == null)
        {
            advanceRequested = true;
            AdvanceFrame();
        }
    }

    private void AdvanceFrame()
    {
        double seconds = clock.Elapsed.TotalSeconds;
        if (upcoming != null && (advanceRequested || seconds >= SlideSeconds - WipeSeconds))
        {
            wipeStarted ??= seconds;
            if (seconds - wipeStarted.Value >= WipeSeconds)
            {
                current?.Dispose();
                current = upcoming;
                index = upcomingIndex;
                upcoming = null;
                wipeStarted = null;
                advanceRequested = false;
                clock.Restart();
                _ = LoadSlideAsync(first: false);
            }
        }
        Invalidate();
    }

    private void DrawPhoto(Graphics g, Image photo, int photoIndex, double seconds)
    {
        // Pan across the cropped area while keeping any letterboxing centered.
        double scale = 1.25 * Math.Min(ClientSize.Width / (double)photo.Width, ClientSize.Height / (double)photo.Height);
        float width = (float)(photo.Width * scale), height = (float)(photo.Height * scale);
        double drift = Math.Sin(Math.PI * seconds / SlideSeconds - Math.PI / 2);
        if ((photoIndex & 1) != 0) drift = -drift;
        float gapX = ClientSize.Width - width, gapY = ClientSize.Height - height;
        float x = (float)(gapX / 2 + drift * Math.Max(0, -gapX / 2));
        float y = (float)(gapY / 2 - drift * Math.Max(0, -gapY / 2));
        g.DrawImage(photo, new RectangleF(x, y, width, height));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (current == null)
        {
            TextRenderer.DrawText(e.Graphics, status, Font, ClientRectangle, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        double seconds = clock.Elapsed.TotalSeconds;
        e.Graphics.InterpolationMode = InterpolationMode.Bilinear;
        DrawPhoto(e.Graphics, current, index, seconds);
        if (upcoming == null || wipeStarted == null) return;
        double progress = Math.Clamp((seconds - wipeStarted.Value) / WipeSeconds, 0, 1);
        progress = progress * progress * (3 - 2 * progress);
        int feather = Math.Max(1, ClientSize.Width / 48);
        int edge = (int)Math.Round((ClientSize.Width + 2 * feather) * progress) - feather;
        var state = e.Graphics.Save();
        e.Graphics.SetClip(new Rectangle(0, 0, Math.Max(0, edge), ClientSize.Height), CombineMode.Intersect);
        e.Graphics.FillRectangle(Brushes.Black, ClientRectangle);
        DrawPhoto(e.Graphics, upcoming, upcomingIndex, 0);
        e.Graphics.Restore(state);
        var band = new Rectangle(edge - feather, 0, feather * 2, ClientSize.Height);
        using var shade = new LinearGradientBrush(band, Color.Transparent, Color.Black, 0f);
        shade.Blend = new Blend { Positions = [0f, .5f, 1f], Factors = [0f, 1f, 0f] };
        e.Graphics.FillRectangle(shade, band);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
        Close();
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            lifetime.Cancel();
            timer.Dispose();
            current?.Dispose();
            upcoming?.Dispose();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
