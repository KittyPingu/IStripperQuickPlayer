using Cyotek.Windows.Forms;
using IStripperQuickPlayer.DataModel;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace IStripperQuickPlayer
{
    public partial class ImageView : Form
    {
        private readonly PhotoSurface viewer = new() { Dock = DockStyle.Fill };
        private readonly Button previous = new() { Text = "❮", AccessibleName = "Previous photo", Visible = false };
        private readonly Button next = new() { Text = "❯", AccessibleName = "Next photo", Visible = false };
        private readonly CardPhotos? photos;
        private int photoIndex;
        private bool loading;

        public ImageView()
        {
            InitializeComponent();
            viewer.ContextMenuStrip = contextMenuStrip1;
            viewer.AccessibleDescription = "View the card image; right-click to copy or save it.";
            Controls.Add(viewer);
            foreach (var button in new[] { previous, next })
            {
                Controls.Add(button);
                button.BringToFront();
                button.Cursor = Cursors.Hand;
                button.MouseLeave += (_, _) => UpdateButtons();
            }
            previous.Click += (_, _) => Navigate(-1);
            next.Click += (_, _) => Navigate(1);
            viewer.MouseMove += (_, e) => UpdateButtons(PointToClient(viewer.PointToScreen(e.Location)));
            viewer.MouseLeave += (_, _) => UpdateButtons();
            viewer.Resize += (_, _) => UpdateButtons();
            viewer.Swiped += Navigate;
            SetSkin();
            _ = TooltipManager.Attach(this, components, Properties.Settings.Default.TooltipInitialDelay);
        }

        internal ImageView(CardPhotos photos, int index) : this()
        {
            this.photos = photos;
            photoIndex = index;
            viewer.EnableSwipe = photos.getNumberOfPhotos() > 1;
            Shown += async (_, _) => await ShowPhotoAsync(index);
        }

        private void UpdateButtons(Point? location = null)
        {
            if (photos == null || IsDisposed || Disposing) return;
            var bounds = viewer.Bounds;
            var cursor = location ?? PointToClient(Cursor.Position);
            int zone = Math.Min(bounds.Width / 2, LogicalToDeviceUnits(88));
            int margin = LogicalToDeviceUnits(8);
            var size = LogicalToDeviceUnits(new System.Drawing.Size(42, 54));
            int y = bounds.Top + (bounds.Height - size.Height) / 2;
            previous.SetBounds(bounds.Left + margin, y, size.Width, size.Height);
            next.SetBounds(bounds.Right - margin - size.Width, y, size.Width, size.Height);
            bool hovering = !loading && bounds.Contains(cursor) && MouseButtons == MouseButtons.None;
            previous.Visible = hovering && photoIndex > 0 && cursor.X < bounds.Left + zone;
            next.Visible = hovering && photoIndex + 1 < photos.getNumberOfPhotos() && cursor.X >= bounds.Right - zone;
        }

        private async void Navigate(int direction)
        {
            int target = photoIndex + direction;
            if (!loading && photos != null && target >= 0 && target < photos.getNumberOfPhotos())
                await ShowPhotoAsync(target);
        }

        private async Task ShowPhotoAsync(int index)
        {
            if (photos == null) return;
            photoIndex = index;
            loading = true;
            string title = $"Photo {index + 1} of {photos.getNumberOfPhotos()}";
            Text = title + " — Loading…";
            UpdateButtons();
            Image? image = null;
            try
            {
                image = await Task.Run(() => photos.getPhoto(index));
                if (IsDisposed || Disposing) return;
                ReplaceImage(image);
                image = null;
                if (viewer.Image is { } displayed &&
                    (displayed.Width > viewer.ClientSize.Width || displayed.Height > viewer.ClientSize.Height))
                    viewer.ZoomToFit();
                Text = viewer.Image == null ? title + " — Unable to load photo" : title;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                if (!IsDisposed && !Disposing)
                {
                    ReplaceImage(null);
                    Text = title + " — Unable to load photo";
                }
            }
            finally
            {
                image?.Dispose();
                loading = false;
                UpdateButtons();
            }
        }

        internal void LoadImage(Image? image)
        {
            if (image != null) ReplaceImage(new Bitmap(image));
        }

        private void ReplaceImage(Image? image)
        {
            var old = viewer.Image;
            viewer.Image = image;
            viewer.Zoom = 100;
            old?.Dispose();
        }

        private sealed class PhotoSurface : ImageBox
        {
            internal bool EnableSwipe;
            internal event Action<int>? Swiped;
            private Point? mouseStart;
            private Point touchStart;
            private int touchId = -1;

            // Keep the normal ImageBox drag-to-pan behavior when zoomed in.
            private bool CanSwipe => EnableSwipe && !HorizontalScroll.Visible && !VerticalScroll.Visible;

            private void FinishSwipe(Point start, Point end)
            {
                int dx = end.X - start.X;
                if (Math.Abs(dx) >= LogicalToDeviceUnits(52) && Math.Abs(dx) > 2 * Math.Abs(end.Y - start.Y))
                    Swiped?.Invoke(dx < 0 ? 1 : -1);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                mouseStart = e.Button == MouseButtons.Left && CanSwipe ? e.Location : null;
                base.OnMouseDown(e);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                var start = mouseStart;
                mouseStart = null;
                base.OnMouseUp(e);
                if (e.Button == MouseButtons.Left && start.HasValue)
                    FinishSwipe(start.Value, e.Location);
            }

            [DllImport("user32.dll")]
            private static extern bool GetPointerType(uint pointerId, out uint pointerType);

            protected override void WndProc(ref Message m)
            {
                const int pointerDown = 0x0246, pointerUp = 0x0247, pointerUpdate = 0x0245, captureChanged = 0x024C;
                int id = (int)(m.WParam.ToInt64() & 0xffff);
                if (m.Msg == pointerDown && CanSwipe && touchId == -1 &&
                    GetPointerType((uint)id, out uint type) && type == 2) // PT_TOUCH
                {
                    touchId = id;
                    touchStart = new Point(unchecked((int)m.LParam.ToInt64()));
                    return;
                }
                if (id == touchId && m.Msg is pointerUp or pointerUpdate or captureChanged)
                {
                    bool canceled = (m.WParam.ToInt64() & 0x80000000L) != 0;
                    if (m.Msg != pointerUpdate || canceled)
                    {
                        touchId = -1;
                        if (m.Msg == pointerUp && !canceled)
                            FinishSwipe(touchStart, new Point(unchecked((int)m.LParam.ToInt64())));
                    }
                    return;
                }
                base.WndProc(ref m);
            }
        }

        private void SetSkin()
        {
            AppTheme.Apply(this);
            contextMenuStrip1.ShowImageMargin = false;
            contextMenuStrip1.BackColor = Properties.Settings.Default.DarkMode
                ? Color.FromArgb(48, 48, 48)
                : SystemColors.Menu;
            contextMenuStrip1.ForeColor =
                Properties.Settings.Default.DarkMode
                    ? Color.White : SystemColors.MenuText;
            foreach (ToolStripItem item in contextMenuStrip1.Items)
                item.ForeColor = contextMenuStrip1.ForeColor;
        }
        // To Copy to Clipboard
        private void copyToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (viewer?.Image != null)
            {
                Clipboard.SetImage(viewer.Image);
            }
        }

        // To Save to File
        private void saveAsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (viewer?.Image != null)
            {
                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Filter = "PNG Image|*.png|JPEG Image|*.jpg|Bitmap Image|*.bmp";
                    if (sfd.ShowDialog() == DialogResult.OK)
                    {
                        viewer.Image.Save(sfd.FileName);
                    }
                }
            }
        }

        private void contextMenuStrip1_Opening(object sender, CancelEventArgs e)
        {

        }
    }
}
