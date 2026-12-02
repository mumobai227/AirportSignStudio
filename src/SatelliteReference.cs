using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace AirportSignStudio
{
    internal sealed class SatelliteReference : IDisposable
    {
        readonly Bitmap image;
        PointF center = new PointF(.5f, .5f);
        float zoom = 1;
        public const int DefaultOpacity = 70;
        public readonly string Name;
        public readonly Size SourceSize;

        SatelliteReference(Bitmap image, string name, Size sourceSize)
        { this.image = image; Name = name; SourceSize = sourceSize; }

        public static SatelliteReference Load(string path)
        {
            using FileStream stream = File.OpenRead(path);
            using Image source = Image.FromStream(stream);
            if (source.RawFormat.Guid != ImageFormat.Tiff.Guid) throw new ArgumentException("请选择 TIFF 影像。");
            float scale = Math.Min(1f, 4096f / Math.Max(source.Width, source.Height));
            Bitmap image = new Bitmap(Math.Max(1, (int)Math.Round(source.Width * scale)),
                Math.Max(1, (int)Math.Round(source.Height * scale)), PixelFormat.Format32bppPArgb);
            try
            {
                using Graphics g = Graphics.FromImage(image);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(source, new Rectangle(0, 0, image.Width, image.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
                return new SatelliteReference(image, Path.GetFileName(path), source.Size);
            }
            catch { image.Dispose(); throw; }
        }

        public RectangleF Bounds(RectangleF page)
        {
            float scale = Math.Min(page.Width / image.Width, page.Height / image.Height) * zoom;
            float width = image.Width * scale, height = image.Height * scale;
            return new RectangleF(page.X + page.Width * center.X - width / 2, page.Y + page.Height * center.Y - height / 2, width, height);
        }

        public void Move(RectangleF page, float dx, float dy)
        {
            if (page.Width <= 0 || page.Height <= 0) return;
            center = new PointF(center.X + dx / page.Width, center.Y + dy / page.Height);
        }

        public void ZoomAt(RectangleF page, float factor, PointF anchor)
        {
            if (page.Width <= 0 || page.Height <= 0) return;
            float next = Math.Clamp(zoom * factor, .02f, 512f);
            float shift = next / zoom - 1;
            Move(page, (page.X + page.Width * center.X - anchor.X) * shift,
                (page.Y + page.Height * center.Y - anchor.Y) * shift);
            zoom = next;
        }

        public void Reset() { zoom = 1; center = new PointF(.5f, .5f); }

        public void Draw(Graphics g, RectangleF page, int opacity)
        {
            if (opacity == 0) return;
            RectangleF destination = Bounds(page);
            RectangleF visible = RectangleF.Intersect(RectangleF.Intersect(destination, page), g.VisibleClipBounds);
            if (visible.Width <= 0 || visible.Height <= 0) return;
            float sx = image.Width / destination.Width, sy = image.Height / destination.Height;
            RectangleF source = new RectangleF((visible.X - destination.X) * sx, (visible.Y - destination.Y) * sy, visible.Width * sx, visible.Height * sy);
            using ImageAttributes blend = new ImageAttributes();
            blend.SetColorMatrix(new ColorMatrix { Matrix33 = opacity / 100f });
            blend.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(image, new[] { visible.Location, new PointF(visible.Right, visible.Top), new PointF(visible.Left, visible.Bottom) },
                source, GraphicsUnit.Pixel, blend);
        }

        public void Dispose() => image.Dispose();
    }

    public sealed partial class AtlasForm
    {
        readonly FlowLayoutPanel referenceTools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, WrapContents = false, Visible = false };
        readonly CheckBox adjustReference = new CheckBox { Text = "对齐底图", AutoSize = true, Margin = new Padding(12, 8, 0, 0) };
        readonly NumericUpDown referenceOpacity = new NumericUpDown { Width = 125, Minimum = 0, Maximum = 100,
            Value = SatelliteReference.DefaultOpacity, AccessibleName = "底图不透明度百分比" };

        void BuildReferenceTools()
        {
            Label opacity = new Label { Text = "底图不透明度 %", AutoSize = true, Margin = new Padding(0, 8, 6, 0) };
            Button resetReference = new StudioButton { Text = "复位底图", Quiet = true, Size = new Size(88, 34) };
            referenceTools.Controls.AddRange(new Control[] { opacity, StudioTheme.FrameInput(referenceOpacity, 34), adjustReference, resetReference });
            referenceOpacity.ValueChanged += delegate { preview.ReferenceOpacity = (int)referenceOpacity.Value; preview.Invalidate(); };
            adjustReference.CheckedChanged += delegate { preview.SetReferenceAlignment(adjustReference.Checked); };
            resetReference.Click += delegate { preview.ActiveReference?.Reset(); preview.Invalidate(); };
        }

        void OpenSatelliteReference()
        {
            using OpenFileDialog open = new OpenFileDialog { Filter = "TIFF 卫星图|*.tif;*.tiff", Title = "导入卫星参考底图" };
            if (open.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                UseWaitCursor = true;
                SatelliteReference image = SatelliteReference.Load(open.FileName);
                preview.SetReference(image);
                referenceOpacity.Value = SatelliteReference.DefaultOpacity;
                adjustReference.Checked = true;
                SyncReferenceTools();
                preview.Focus();
                status.Text = image.Name + " · " + image.SourceSize.Width + " × " + image.SourceSize.Height + " px · 拖动、滚轮对齐底图";
            }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message, "TIFF 底图读取失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { UseWaitCursor = false; }
        }

        void RemoveSatelliteReference()
        {
            preview.SetReference(null);
            adjustReference.Checked = false;
            SyncReferenceTools();
            status.Text = "已移除卫星底图";
        }

        void SyncReferenceTools() { referenceTools.Visible = preview.ActiveReference != null; }
    }
}
