using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using AirportSignStudio;

static partial class Verify
{
    static void VerifySatelliteReference(string directory)
    {
        string path = Path.Combine(directory, "satellite-fixture.tif");
        using (Bitmap fixture = new Bitmap(120, 60))
        {
            using (Graphics fill = Graphics.FromImage(fixture)) fill.Clear(Color.FromArgb(240, 80, 32));
            fixture.Save(path, ImageFormat.Tiff);
        }
        using SatelliteReference reference = SatelliteReference.Load(path);
        using (FileStream detached = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert(detached.Length > 0, "TIFF reference releases the source file");
        Assert(reference.SourceSize == new Size(120, 60), "TIFF reference preserves the source size");
        RectangleF page = new RectangleF(20, 20, 200, 150);
        RectangleF initial = reference.Bounds(page);
        Near(initial.Width, 200, "TIFF fits the page");
        Near(initial.Height, 100, "TIFF fit preserves aspect ratio");
        reference.Move(page, 25, -15);
        RectangleF moved = reference.Bounds(page);
        Near(moved.Left, initial.Left + 25, "Reference translates independently X");
        Near(moved.Top, initial.Top - 15, "Reference translates independently Y");
        PointF anchor = new PointF(90, 70);
        reference.ZoomAt(page, 2, anchor);
        RectangleF zoomed = reference.Bounds(page);
        Near(zoomed.Width, moved.Width * 2, "Reference zoom changes only its scale");
        Near((anchor.X - zoomed.Left) / zoomed.Width, (anchor.X - moved.Left) / moved.Width, "Reference zoom holds pointer X");
        Near((anchor.Y - zoomed.Top) / zoomed.Height, (anchor.Y - moved.Top) / moved.Height, "Reference zoom holds pointer Y");
        reference.Reset();
        Assert(reference.Bounds(page) == initial, "Reference reset restores original fit");

        using Bitmap result = new Bitmap(240, 190);
        using Graphics g = Graphics.FromImage(result);
        g.Clear(Color.Black);
        reference.Draw(g, page, 0);
        Assert(result.GetPixel(120, 95).ToArgb() == Color.Black.ToArgb(), "0% opacity hides the reference");
        reference.Draw(g, page, 50);
        Color half = result.GetPixel(120, 95);
        Assert(Math.Abs(half.R - 120) <= 1 && Math.Abs(half.G - 40) <= 1 && Math.Abs(half.B - 16) <= 1, "50% reference opacity blends correctly");
        reference.ZoomAt(page, 512, new PointF(120, 95));
        reference.Draw(g, page, 100);
        Assert(result.GetPixel(120, 95).ToArgb() == Color.FromArgb(240, 80, 32).ToArgb(), "Zoomed TIFF is drawn at full opacity");
        Assert(result.GetPixel(10, 95).ToArgb() == Color.Black.ToArgb(), "Reference clipped to the page");
        g.FillRectangle(Brushes.White, 110, 90, 20, 10);
        Assert(result.GetPixel(120, 95).ToArgb() == Color.White.ToArgb(), "Artwork drawn over the reference");
        Console.WriteLine("PASS satellite reference: TIFF, fit, movement, anchored zoom, opacity and rendering order.");
    }

    static void VerifyViewportAndMode(SignEngine engine, string directory)
    {
        PreviewViewport view = new PreviewViewport();
        view.Resize(new Size(1000, 700), new Size(2048, 2048), 26);
        Assert(view.IsFit, "Preview begins fitted"); Near(view.Scale, 648f / 2048, "Fit scale respects vertical inset");
        Near(view.Bounds.Left, 176, "Fitted image is horizontally centered"); Near(view.Bounds.Top, 26, "Fitted image respects inset");
        PointF anchor = new PointF(600, 400), pixel = view.ImagePoint(anchor);
        view.ZoomAt(0.8f, anchor); PointF after = view.ImagePoint(anchor);
        Near(after.X, pixel.X, "Zoom keeps pointer's image X"); Near(after.Y, pixel.Y, "Zoom keeps pointer's image Y");
        Assert(!view.IsFit, "Explicit zoom leaves fit mode");
        RectangleF beforePan = view.Bounds; view.Move(80, -45);
        Near(view.Bounds.X, beforePan.X + 80, "Pan moves display X"); Near(view.Bounds.Y, beforePan.Y - 45, "Pan moves display Y");
        PointF origin = view.ImagePoint(new PointF(view.Bounds.Left, view.Bounds.Top)); Near(origin.X, 0, "Panned origin hit test X"); Near(origin.Y, 0, "Panned origin hit test Y");
        view.Move(100000, 100000); Near(view.Bounds.Left, 26, "Pan is clamped at image left edge"); Near(view.Bounds.Top, 26, "Pan is clamped at image top edge");
        view.Move(-1000000, -1000000); Near(view.Bounds.Right, 974, "Pan reaches image right edge"); Near(view.Bounds.Bottom, 674, "Pan reaches image bottom edge");
        view.ZoomAt(0.001f, anchor); Assert(view.Scale == PreviewViewport.MinimumZoom, "Manual zoom has exact minimum");
        Near(view.Bounds.Left + view.Bounds.Width / 2, 500, "Small image remains centered horizontally");
        Near(view.Bounds.Top + view.Bounds.Height / 2, 350, "Small image remains centered vertically");
        view.ZoomAt(10000, anchor); Assert(view.Scale == PreviewViewport.MaximumZoom, "Manual zoom has exact maximum");
        RectangleF valid = view.Bounds; view.ZoomAt(float.NaN, anchor); view.ZoomAt(float.PositiveInfinity, anchor);
        Assert(view.Bounds == valid, "Nonfinite zoom cannot damage viewport");
        view.ZoomAt(1, new PointF(500, 350)); view.Resize(new Size(1200, 900), new Size(2048, 2048), 26);
        Near(view.Scale, 1, "Manual 100 percent survives window resize");
        view.Fit(); Near(view.Scale, 848f / 2048, "Fit recomputes after resize");
        view.Resize(new Size(100, 40), new Size(8192, 8192), 26); Assert(view.Bounds.IsEmpty, "Tiny viewport is safe");
        view.Resize(new Size(1000, 700), new Size(4096, 2048), 26); Near(view.Bounds.Width / view.Bounds.Height, 2, "Wide texture aspect preserved");

        AtlasStripGeometry strip = new AtlasStripGeometry(new[] { new Size(2048, 1024), new Size(2048, 1024), new Size(1024, 2048) });
        view.Fit();
        view.Resize(new Size(1000, 700), strip.Extent, 26, strip.FitReference);
        view.Move(0, 100000);
        RectangleF firstPage = strip.Bounds(0, view.Bounds, view.Scale), secondPage = strip.Bounds(1, view.Bounds, view.Scale);
        Near(firstPage.Top, 26, "Strip begins at first page inset");
        Assert(secondPage.Top > firstPage.Bottom && secondPage.Top < 700, "Adjacent pages can be visible together with a gap");
        float midGap = (firstPage.Bottom + secondPage.Top) / 2;
        Assert(strip.Hit(new PointF(500, midGap), view.Bounds, view.Scale) == -1 &&
            strip.Hit(new PointF(500, secondPage.Top + 1), view.Bounds, view.Scale) == 1, "Page hit test preserves boundaries");
        view.Move(0, -100000);
        Near(strip.Bounds(2, view.Bounds, view.Scale).Bottom, 674, "Fitted view scrolls to final page");

        AtlasWorkspace workspace = new AtlasWorkspace(); workspace.Slots[0] = new Settings(); workspace.Slots[1] = new Settings { Text = "B2" };
        Assert(!workspace.XPlane, "New project defaults to PNG only");
        workspace.PolPrefix = "PersistedSigns"; workspace.PolLayer = "airports"; workspace.PolOffset = -2; workspace.PolBleed = 5; workspace.PolBoundary = PolBoundaryMode.Cell;
        workspace.Merge(new[] { 0, 1 });
        string pngProject = ProjectStore.Encode(workspace);
        AtlasHistory history = new AtlasHistory(workspace);
        workspace.XPlane = true; history.Record(new[] { 0 });
        string xplaneProject = ProjectStore.Encode(workspace);
        Assert(history.Undo() && ProjectStore.Encode(workspace) == pngProject, "Mode toggle participates in undo");
        Assert(history.Redo() && ProjectStore.Encode(workspace) == xplaneProject, "Mode toggle participates in redo");
        foreach (bool enabled in new[] { false, true })
        {
            workspace.XPlane = enabled; string encoded = ProjectStore.Encode(workspace);
            AtlasWorkspace loaded = ProjectStore.Decode(encoded);
            Assert(loaded.XPlane == enabled && ProjectStore.Encode(loaded) == encoded, "Both modes survive project round trip");
            AtlasWorkspace target = new AtlasWorkspace(); ProjectStore.Apply(target, loaded);
            Assert(target.XPlane == enabled && target.PolPrefix == "PersistedSigns" && target.PolLayer == "airports" && target.PolOffset == -2 && target.PolBleed == 5 && target.PolBoundary == PolBoundaryMode.Cell, "Mode switching/loading keeps all POL settings");
            Assert(target.Regions[0].Children.Length == 2 && target.Slots[1].Text == "B2", "Mode preserves merged and hidden sign content");
        }
        XDocument legacy = XDocument.Parse(xplaneProject); legacy.Root.Element("XPlane").Remove();
        AtlasWorkspace migrated = ProjectStore.Decode(legacy.ToString());
        Assert(migrated.XPlane && ProjectStore.Encode(migrated) == xplaneProject, "Old project restores previous X-Plane workflow without changing settings");
        workspace.XPlane = false;
        using (AtlasLayout pngLayout = AtlasLayout.Build(engine, workspace))
        {
            string artwork = Exporter.Svg(pngLayout.Document, true), pol = PolExporter.Text(workspace, pngLayout.Slots.Where(s => s.Visible && s.Occupied).ToArray());
            workspace.XPlane = true;
            using (AtlasLayout polLayout = AtlasLayout.Build(engine, workspace))
            {
                Assert(artwork == Exporter.Svg(polLayout.Document, true), "Export mode does not change artwork geometry or colors");
                Assert(pol == PolExporter.Text(workspace, polLayout.Slots.Where(s => s.Visible && s.Occupied).ToArray()), "Re-enabling X-Plane preserves POL UVs and settings");
            }
        }
        string beforeView = ProjectStore.Encode(workspace);
        using (AtlasLayout layout = AtlasLayout.Build(engine, workspace))
        {
            foreach (float zoom in new[] { 0.01f, 0.1f, 0.5f, 1, 2, 8 })
            {
                view.Resize(new Size(1100, 700), new Size(workspace.Width, workspace.Height), 26); view.ZoomAt(zoom, new PointF(550, 350)); view.Move(-150, 100);
                foreach (AtlasSlotInfo slot in layout.Slots.Where(s => s.Visible))
                {
                    PointF image = new PointF(slot.Cell.Left + slot.Cell.Width / 2, slot.Cell.Top + slot.Cell.Height / 2);
                    PointF screen = new PointF(view.Bounds.Left + image.X * view.Scale, view.Bounds.Top + image.Y * view.Scale);
                    Assert(layout.HitTest(view.ImagePoint(screen)) == slot.Index, "Zoom and pan preserve merged-cell hit testing at " + zoom);
                }
            }
        }
        Assert(ProjectStore.Encode(workspace) == beforeView, "Zoom/pan never enter project serialization");
        File.WriteAllText(Path.Combine(directory, "viewport-mode-results.txt"), "PASS: viewport fit/zoom/anchor/pan/clamps/resize/hit tests; PNG/X-Plane defaults, persistence, undo, legacy compatibility, unchanged artwork and POL. Pure geometry/data tests; no windows created.\n");
        Console.WriteLine("PASS viewport and X-Plane mode: geometry, persistence, old projects, undo and export stability; no UI automation.");
    }
}
