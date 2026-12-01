using IStripperQuickPlayer.DataModel;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IStripperQuickPlayer
{
    public partial class PhotoViewer : Form
    {
        private readonly ToolStripButton startSlideshow = new("Slideshow") { Enabled = false, ToolTipText = "Start full-screen slideshow (Esc to exit)" };
        private CardPhotos? photos;
        private Bitmap[] thumbs = Array.Empty<Bitmap>();

        private void SetSkin()
        {
            AppTheme.Apply(this);
        }


        public PhotoViewer()
        {
            InitializeComponent();
            var toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top };
            toolbar.Items.Add(startSlideshow);
            Controls.Add(toolbar);
            startSlideshow.Click += (_, _) =>
            {
                if (photos == null) return;
                int start = listView1.SelectedIndices.Count == 0 ? 0 : listView1.SelectedIndices[0];
                using var slideshow = new PhotoSlideshow(photos, start, Screen.FromControl(this).Bounds);
                slideshow.ShowDialog(this);
            };
            SetSkin();
            FormClosed += (_, _) =>
            {
                foreach (Bitmap thumbnail in thumbs) thumbnail.Dispose();
                thumbs = [];
            };
            _ = TooltipManager.Attach(this, components,
                Properties.Settings.Default.TooltipInitialDelay);
        }

        internal PhotoViewer(CardPhotos photos) : this()
        {
            this.photos = photos;
            startSlideshow.Enabled = photos.getNumberOfPhotos() > 0;
        }

        internal async Task PopulateAsync()
        {
            if (photos == null) return;
            Text = "Photos — Loading thumbnails...";
            listView1.BeginUpdate();
            imageList1.Images.Add(new Bitmap(256,256,System.Drawing.Imaging.PixelFormat.Format24bppRgb));

            Bitmap[] loaded = await photos.getThumbnails();
            if (IsDisposed || Disposing)
            {
                foreach (Bitmap thumbnail in loaded) thumbnail.Dispose();
                return;
            }
            thumbs = loaded;
            for (int i = 0; i < thumbs.Length; i++)
            {
                listView1.Items.Add(new ListViewItem(i.ToString(), i));
            }
            //listView1.Items.Add(new ListViewItem(i.ToString(),i));
            
            listView1.EndUpdate();
            Text = $"Photos ({thumbs.Length})";
        }

        private void listView1_DrawItem(object sender, DrawListViewItemEventArgs e)
        {
            e.Graphics.DrawRectangle(new Pen(Color.Black,2), e.Bounds);
            if (e.Item.Selected)
            {                   
                //e.DrawFocusRectangle();
                e.Graphics.FillRectangle(Brushes.PaleGreen, e.Bounds);
            }
            int maxdim = Math.Max(thumbs[e.ItemIndex].Width, thumbs[e.ItemIndex].Height);
            double scale = 1.0f;
            
            scale = 256.0/maxdim;
            Rectangle imgrect = new Rectangle(0,0,1,1);
            if (thumbs[e.ItemIndex].Width > thumbs[e.ItemIndex].Height)
            {
                imgrect = new Rectangle(e.Bounds.Left + (int)((e.Bounds.Width-256)/2.0),
                e.Bounds.Top + (int)(256 - (thumbs[e.ItemIndex].Height * scale))/2 + (int)((e.Bounds.Height-256)/2.0),
                (int)(thumbs[e.ItemIndex].Width*scale),
                (int)(thumbs[e.ItemIndex].Height*scale));
            }
            else
            {
                imgrect = new Rectangle(e.Bounds.Left + (int)(256 - (thumbs[e.ItemIndex].Width * scale))/2 + (int)((e.Bounds.Width-256)/2.0),
                e.Bounds.Top + (int)((e.Bounds.Height-256)/2.0),
                (int)(thumbs[e.ItemIndex].Width*scale),
                (int)(thumbs[e.ItemIndex].Height*scale));
            }
            
            e.Graphics.DrawImage(thumbs[e.ItemIndex], imgrect);
        }

        private void listView1_DoubleClick(object sender, EventArgs e)
        {
            if (photos == null || listView1.SelectedItems.Count == 0) return;
            ImageView img = new ImageView(photos, listView1.SelectedItems[0].Index);
            img.Show();
        }
    }
}
