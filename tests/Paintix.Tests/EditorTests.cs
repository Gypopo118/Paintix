using System;
using System.Linq;
using Paintix.Core;
using Xunit;

public class EditorTests
{
    const uint Red = 0xFFFF0000, Blue = 0xFF0000FF, White = 0xFFFFFFFF, Black = 0xFF000000;
    readonly FakeRenderer fake = new FakeRenderer();
    readonly Editor ed;
    public EditorTests() { ed = new Editor(fake); ed.Reset(new DocState { W = 400, H = 300 }); }

    void Drag(double x0, double y0, double x1, double y1, bool shift = false)
    {
        ed.MouseDown(new Pt(x0, y0), shift);
        for (int i = 1; i <= 5; i++) ed.MouseMove(new Pt(x0 + (x1 - x0) * i / 5, y0 + (y1 - y0) * i / 5), shift);
        ed.MouseUp(new Pt(x1, y1), shift);
    }
    void Click(double x, double y) { ed.MouseDown(new Pt(x, y), false); ed.MouseUp(new Pt(x, y), false); }
    uint At(int x, int y) => fake.Flatten(ed.State, new Rc(x, y, 1, 1)).Pixel(0, 0);
    DocObject PutText(string s, double x, double y)
    {
        var t = fake.Measure(new TextObject { Text = s, Size = 20, Place = new Rc(x, y, 10, 10) }, 300);
        ed.CommitText(t); return ed.Selected;
    }

    // ---- вставка и холст ----
    [Fact] public void BigPictureGrowsCanvas()
    { ed.PasteImage(Raster.Solid(900, 200, Red)); Assert.Equal(900, ed.State.W); Assert.Equal(300, ed.State.H); Assert.NotNull(ed.Selected); }

    [Fact] public void SmallPictureLeavesCanvas()
    { ed.PasteImage(Raster.Solid(50, 50, Red)); Assert.Equal((400, 300), (ed.State.W, ed.State.H)); }

    [Fact] public void CropFitsCanvasToPicture()
    {
        ed.PasteImage(Raster.Solid(120, 80, Red)); Drag(60, 40, 160, 140); ed.Crop();
        Assert.Equal((120, 80), (ed.State.W, ed.State.H)); Assert.Equal(Red, At(0, 0)); Assert.Equal(Red, At(119, 79));
        Assert.NotNull(ed.Selected);
    }

    // ---- перемещение ----
    [Fact] public void PictureStopsAtEdges()
    {
        ed.PasteImage(Raster.Solid(100, 100, Red)); Drag(50, 50, 5000, 5000);
        Assert.Equal(new Rc(300, 200, 100, 100), ed.Selected.Bounds);
        Drag(350, 250, -5000, 250); Assert.Equal(0, ed.Selected.Bounds.X); Assert.Equal(200, ed.Selected.Bounds.Y);
    }

    [Fact] public void FullWidthPictureMovesOnlyVertically()
    {
        ed.PasteImage(Raster.Solid(400, 100, Red)); Drag(200, 50, 260, 130);
        Assert.Equal(0, ed.Selected.Bounds.X); Assert.Equal(80, ed.Selected.Bounds.Y);
    }

    [Fact] public void FullCanvasPictureDoesNotMove()
    { ed.PasteImage(Raster.Solid(400, 300, Red)); Drag(200, 150, 100, 60); Assert.Equal(new Rc(0, 0, 400, 300), ed.Selected.Bounds); }

    [Theory] [InlineData(Tool.SelectRect)] [InlineData(Tool.SelectEllipse)]
    public void SelectionToolNeverMoves(Tool t)
    {
        ed.PasteImage(Raster.Solid(200, 200, Red)); var before = ed.State.Objects[0]; ed.Tool = t;
        Drag(50, 50, 100, 120); Assert.Equal(new Rc(50, 50, 50, 70), ed.Marquee.Rect);
        Drag(70, 70, 150, 150); Assert.Equal(new Rc(70, 70, 80, 80), ed.Marquee.Rect);
        Assert.Same(before, ed.State.Objects[0]);
    }

    [Theory] [InlineData(Tool.SelectRect)] [InlineData(Tool.SelectEllipse)]
    public void MarqueeGripsResizeOnlyTheArea(Tool t)
    {
        ed.PasteImage(Raster.Solid(200, 200, Red)); var before = ed.State.Objects[0]; ed.Tool = t;
        Drag(50, 50, 100, 120);
        Assert.Equal(Grip.SE, ed.HitMarquee(new Pt(100, 120)));
        Drag(100, 120, 150, 160); Assert.Equal(new Rc(50, 50, 100, 110), ed.Marquee.Rect);
        Drag(50, 105, 20, 105); Assert.Equal(new Rc(20, 50, 130, 110), ed.Marquee.Rect);
        Drag(85, 50, 85, 10); Assert.Equal(new Rc(20, 10, 130, 150), ed.Marquee.Rect);
        Assert.Equal(t == Tool.SelectEllipse, ed.Marquee.Ellipse);
        Assert.Same(before, ed.State.Objects[0]);
    }

    [Fact] public void MarqueeGripStaysOnCanvas()
    {
        ed.Tool = Tool.SelectRect; Drag(50, 50, 100, 100);
        Drag(100, 100, 5000, 5000); Assert.Equal(new Rc(50, 50, 350, 250), ed.Marquee.Rect);
        Drag(50, 50, -500, -500); Assert.Equal(new Rc(0, 0, 400, 300), ed.Marquee.Rect);
    }

    [Fact] public void EscapeRestoresMarqueeWhileDragging()
    {
        ed.Tool = Tool.SelectRect; Drag(50, 50, 100, 100);
        ed.MouseDown(new Pt(100, 100), false); ed.MouseMove(new Pt(200, 200), false);
        Assert.Equal(new Rc(50, 50, 150, 150), ed.Marquee.Rect);
        ed.Escape(); Assert.Equal(new Rc(50, 50, 50, 50), ed.Marquee.Rect);
    }

    [Fact] public void MarqueeGripCopiesNewArea()
    {
        ed.PasteImage(Raster.Solid(100, 100, Red)); ed.Tool = Tool.SelectRect; Drag(0, 0, 40, 40);
        Drag(40, 40, 60, 80); Assert.Equal((60, 80), (ed.CopyPixels().Width, ed.CopyPixels().Height));
    }

    // ---- пропорции ----
    [Fact] public void PictureNeverDeforms()
    {
        ed.Reset(new DocState { W = 2000, H = 2000 });
        ed.PasteImage(Raster.Solid(300, 200, Red)); ed.Select(ed.SelectedId); Drag(150, 100, 800, 800);
        var rnd = new Random(1);
        foreach (var g in new[] { Grip.E, Grip.S, Grip.SE, Grip.N, Grip.W, Grip.NW, Grip.NE, Grip.SW })
            for (int i = 0; i < 20; i++)
            {
                var h = Rules.HasGrip(ed.Selected.Bounds, g) ? g : Grip.SE; var p = Rules.GripPoint(ed.Selected.Bounds, h); Drag(p.X, p.Y, p.X + rnd.Next(-150, 250), p.Y + rnd.Next(-150, 250));
                var b = ed.Selected.Bounds;
                Assert.True(Math.Abs(b.H - b.W / 1.5) <= 1, $"{g}: {b}");
                Assert.True(b.X >= 0 && b.Y >= 0 && b.Right <= 2000 && b.Bottom <= 2000, b.ToString());
            }
    }

    [Fact] public void EdgeHandleResizesFromCorner()
    { ed.PasteImage(Raster.Solid(100, 50, Red)); Drag(100, 25, 200, 25); Assert.Equal(new Rc(0, 0, 200, 100), ed.Selected.Bounds); }

    [Fact] public void ShrinkThenGrowKeepsPixels()
    {
        var r = Raster.Solid(200, 100, Red); ed.PasteImage(r); ed.Resize(10, 5); ed.Resize(200, 100);
        Assert.Same(r, ((ImageObject)ed.Selected).Pixels); Assert.Equal(200, ed.Selected.Bounds.W);
    }

    // ---- маленькие фрагменты ----
    [Theory] [InlineData(1, 1)] [InlineData(5, 5)] [InlineData(14, 9)] [InlineData(30, 3)] [InlineData(60, 60)] [InlineData(39, 200)]
    public void CenterAlwaysMoves(int w, int h)
    {
        foreach (var scale in new[] { 0.25, 0.5, 1, 1.5, 4 })
        {
            ed.Reset(new DocState { W = 400, H = 300 }); ed.ViewScale = scale; ed.ViewOrigin = new Pt(100, 50);
            ed.PasteImage(Raster.Solid(w, h, Red)); var c = ed.Selected.Bounds.Center;
            for (double dx = -7; dx <= 7; dx += 3.5) for (double dy = -7; dy <= 7; dy += 3.5)
                Assert.Equal(CursorKind.Move, ed.CursorAt(c + new Pt(dx / scale, dy / scale)));
            Drag(c.X, c.Y, c.X + 20, c.Y + 10);
            Assert.Equal(120, ed.Selected.Bounds.X); Assert.Equal(60, ed.Selected.Bounds.Y);
        }
    }

    [Fact] public void SmallFragmentCanStillBeResized()
    {
        ed.ViewOrigin = new Pt(100, 100); ed.PasteImage(Raster.Solid(5, 5, Red));
        var p = Rules.GripPoint(ed.Selected.Bounds, Grip.SE); Assert.Equal(CursorKind.SizeNWSE, ed.CursorAt(p));
        Drag(p.X, p.Y, p.X + 20, p.Y + 20); Assert.Equal(25, ed.Selected.Bounds.W);
    }

    // ---- память об объектах ----
    [Fact] public void PictureRemembersAfterDeselect()
    {
        ed.PasteImage(Raster.Solid(50, 50, Red)); int id = ed.SelectedId; Click(300, 200); Assert.Null(ed.Selected);
        ed.MarkSaved(); Click(25, 25); Assert.Equal(id, ed.SelectedId); Drag(25, 25, 125, 125); Assert.Equal(100, ed.Selected.Bounds.X);
    }

    [Fact] public void TextOverPictureStaysEditable()
    {
        ed.PasteImage(Raster.Solid(400, 300, Blue)); int pic = ed.SelectedId;
        var t = PutText("Привет", 100, 100); Click(350, 250); Assert.Equal(pic, ed.SelectedId);
        TextObject asked = null; ed.EditText += (x, isNew) => asked = x;
        Click(110, 110); Assert.Equal(t.Id, ed.SelectedId); Assert.Null(asked);      // первый клик выбирает
        Drag(110, 110, 160, 150); Assert.Equal(150, ed.Selected.Bounds.X);            // тянем — двигается
        Click(160, 150); Assert.Equal(t.Id, asked.Id); Assert.Equal("Привет", asked.Text); // клик по выбранному — правка
    }

    [Fact] public void TextKeepsStyleAndMovesIndependently()
    {
        ed.PasteImage(Raster.Solid(100, 100, Blue)); PutText("abc", 10, 10); ed.SetTextStyle(x => x with { Bold = true, Font = "Arial" });
        var t = (TextObject)ed.Selected; Assert.True(t.Bold); Assert.Equal("Arial", t.Font); ed.SetColor(Red); Assert.Equal(Red, ((TextObject)ed.Selected).Color);
        Assert.Equal(0, ed.State.Objects[0].Bounds.X);
    }

    [Fact] public void EmptyTextIsRemoved()
    { var t = (TextObject)PutText("abc", 10, 10); ed.CommitText(t with { Text = "  " }); Assert.Empty(ed.State.Objects); ed.Undo(); Assert.Single(ed.State.Objects); }

    [Fact] public void LowTextHasWidthHandles()
    {
        var t = PutText("Привет мир", 50, 50); var p = new Pt(t.Bounds.Right, t.Bounds.Center.Y); Assert.Equal(CursorKind.SizeWE, ed.CursorAt(p));
        Drag(p.X, p.Y, p.X - 40, p.Y); var n = (TextObject)ed.Selected; Assert.False(n.AutoWidth); Assert.Equal(t.Bounds.W - 40, n.Bounds.W); Assert.True(n.Bounds.H > t.Bounds.H); Assert.Equal(20, n.Size);
    }

    // ---- ластик ----
    [Fact] public void EraserShowsPictureBelow()
    {
        ed.PasteImage(Raster.Solid(200, 200, Blue)); ed.PasteImage(Raster.Solid(100, 100, Red)); Assert.Equal(Red, At(50, 50));
        ed.Tool = Tool.Eraser; ed.SetSize(20); Drag(30, 50, 70, 50); Assert.Equal(Blue, At(50, 50)); Assert.Equal(Red, At(50, 80));
        Drag(30, 50, 70, 50); Assert.Equal(White, At(50, 50));                         // второй проход — следующий слой
        ed.Undo(); Assert.Equal(Blue, At(50, 50)); ed.Undo(); Assert.Equal(Red, At(50, 50));
    }

    [Fact] public void EraserStartedOutsidePictureWorks()
    { ed.ViewOrigin = new Pt(100, 100); ed.PasteImage(Raster.Solid(100, 100, Red)); ed.Tool = Tool.Eraser; ed.SetSize(10); Drag(20, 150, 180, 150); Assert.Equal(White, At(120, 150)); Assert.Equal(Red, At(195, 150)); }

    [Fact] public void HoleMovesWithPicture()
    {
        ed.PasteImage(Raster.Solid(100, 100, Red)); ed.Tool = Tool.Eraser; ed.SetSize(20); Drag(50, 50, 52, 50);
        ed.Tool = Tool.Cursor; Click(10, 10); Drag(10, 10, 110, 10); Assert.Equal(White, At(150, 50)); Assert.Equal(Red, At(110, 10));
    }

    [Fact] public void ErasedCompletelyDisappears()
    { ed.PasteImage(Raster.Solid(20, 20, Red)); ed.Tool = Tool.Eraser; ed.SetSize(100); Drag(10, 10, 12, 10); Assert.Empty(ed.State.Objects); }

    [Fact] public void EraserOnTextKeepsItText()
    {
        PutText("Привет мир", 20, 20); ed.Tool = Tool.Eraser; ed.SetSize(10); Drag(30, 30, 32, 30);
        var t = Assert.IsType<TextObject>(ed.State.Objects[0]); Assert.Equal("Привет мир", t.Text); Assert.Equal(White, At(30, 30)); Assert.Equal(Black, At(60, 30));
    }

    [Fact] public void EraserOnPencilSparesPicture()
    {
        ed.PasteImage(Raster.Solid(200, 200, Blue)); ed.Tool = Tool.Pencil; ed.SetColor(Red); ed.SetSize(6); Drag(20, 50, 180, 50); Drag(20, 90, 180, 90);
        Assert.Equal(2, ed.State.Objects.Count); Assert.Equal(Red, At(100, 50));
        ed.Tool = Tool.Eraser; ed.SetSize(60); Drag(100, 30, 100, 120); Assert.Equal(Blue, At(100, 50)); Assert.Equal(Blue, At(100, 90)); Assert.Equal(Red, At(30, 50));
    }

    // ---- выделение ----
    [Fact] public void CopyTakesWhatIsVisible()
    {
        ed.PasteImage(Raster.Solid(100, 100, Red)); ed.Tool = Tool.SelectRect; Drag(90, 0, 110, 10); var r = ed.CopyPixels();
        Assert.Equal((20, 10), (r.Width, r.Height)); Assert.Equal(Red, r.Pixel(0, 0)); Assert.Equal(White, r.Pixel(15, 0));
    }

    [Fact] public void EllipseCopyHasClearCorners()
    { ed.PasteImage(Raster.Solid(100, 100, Red)); ed.Tool = Tool.SelectEllipse; Drag(0, 0, 100, 100); var r = ed.CopyPixels(); Assert.Equal(0u, r.Pixel(0, 0)); Assert.Equal(Red, r.Pixel(50, 50)); }

    [Fact] public void DeleteRegionLeavesWhite()
    { ed.PasteImage(Raster.Solid(100, 100, Red)); ed.Tool = Tool.SelectRect; Drag(10, 10, 50, 50); ed.Delete(); Assert.Equal(White, At(20, 20)); Assert.Equal(Red, At(60, 60)); }

    [Fact] public void CropKeepsTextAlive()
    {
        ed.PasteImage(Raster.Solid(300, 200, Blue)); PutText("abc", 100, 100); ed.Tool = Tool.SelectRect; Drag(80, 80, 180, 160); ed.Crop();
        Assert.Equal((100, 80), (ed.State.W, ed.State.H)); var t = ed.State.Objects.OfType<TextObject>().Single(); Assert.Equal(20, t.Bounds.X);
    }

    [Fact] public void EllipseCropMakesTransparentCorners()
    {
        ed.PasteImage(Raster.Solid(50, 50, Red)); ed.Tool = Tool.SelectEllipse; Drag(0, 0, 200, 200); ed.Crop();
        Assert.True(ed.State.Transparent); Assert.Equal(0u, At(0, 0)); Assert.Equal(White, At(100, 100)); Assert.Equal(Red, At(45, 45));
    }

    [Fact] public void CropNeedsSelection() { Assert.False(ed.CanCrop); ed.SelectAll(); Assert.True(ed.CanCrop); }

    // ---- поворот, отражение, размер ----
    [Fact] public void RotateWholeDocument()
    {
        ed.PasteImage(Raster.Solid(100, 50, Red)); ed.ClearSelection(); ed.Rotate(1); Assert.Equal((300, 400), (ed.State.W, ed.State.H));
        Assert.Equal(new Rc(250, 0, 50, 100), ed.State.Objects[0].Bounds); ed.Rotate(3); Assert.Equal(new Rc(0, 0, 100, 50), ed.State.Objects[0].Bounds);
    }

    [Fact] public void RotateObjectGrowsCanvasIfNeeded()
    { ed.PasteImage(Raster.Solid(400, 100, Red)); ed.Rotate(1); Assert.Equal((100d, 400d), (ed.Selected.Bounds.W, ed.Selected.Bounds.H)); Assert.Equal(400, ed.State.H); }

    [Fact] public void RotateMarqueeIsOneUndoStep()
    { ed.PasteImage(Raster.Solid(100, 100, Red)); ed.Tool = Tool.SelectRect; Drag(0, 0, 40, 20); ed.Rotate(1); Assert.Equal(2, ed.State.Objects.Count); ed.Undo(); Assert.Single(ed.State.Objects); Assert.Equal(Red, At(5, 5)); }

    [Fact] public void FourTurnsAndTwoFlipsAreIdentity()
    {
        var t = (TextObject)PutText("abc", 100, 100);
        DocObject o = t; for (int i = 0; i < 4; i++) o = o.RotateInPlace(1);
        Assert.Equal(t.Turn, ((TextObject)o).Turn); Assert.Equal(t.Bounds.W, o.Bounds.W);
        o = t.RotateInPlace(1).FlipInPlace(true).FlipInPlace(true); Assert.Equal(1, ((TextObject)o).Turn); Assert.False(((TextObject)o).FlipH);
    }

    [Fact] public void ScaleDocumentScalesObjects()
    { ed.PasteImage(Raster.Solid(100, 50, Red)); ed.ClearSelection(); ed.Resize(200, 150); Assert.Equal((200, 150), (ed.State.W, ed.State.H)); Assert.Equal(new Rc(0, 0, 50, 25), ed.State.Objects[0].Bounds); }

    [Fact] public void CanvasDragKeepsContentSize()
    {
        ed.PasteImage(Raster.Solid(400, 300, Red)); var g = ed.CanvasGripPoint(CanvasGrip.SE); Assert.Equal(CursorKind.SizeNWSE, ed.CursorAt(g));
        Drag(g.X, g.Y, g.X + 100, g.Y + 50); Assert.Equal((500, 350), (ed.State.W, ed.State.H)); Assert.Equal(400, ed.State.Objects[0].Bounds.W);
    }

    // ---- фигуры ----
    [Fact] public void ArrowAnyDirectionStaysActive()
    {
        ed.Tool = Tool.Arrow; Drag(300, 200, 120, 77); var l = (LineObject)ed.Selected; Assert.True(l.Arrow); Assert.Equal(new Pt(300, 200), l.A); Assert.Equal(new Pt(120, 77), l.B);
        ed.SetColor(Red); Assert.Equal(Red, ((LineObject)ed.Selected).Color); Assert.Equal(Tool.Arrow, ed.Tool);
        Drag(120, 77, 50, 50); Assert.Single(ed.State.Objects); Assert.Equal(new Pt(50, 50), ((LineObject)ed.Selected).B);
        Drag(10, 250, 90, 250); Assert.Equal(2, ed.State.Objects.Count);
    }

    [Fact] public void ArrowWidensTowardsHead()
    {
        var p = ArrowShape.Outline(new Pt(0, 0), new Pt(200, 0), 10); double W(int i) => Math.Abs(p[i].Y) * 2;
        Assert.True(W(0) < 4); Assert.True(W(14) > 9); for (int i = 1; i <= 14; i++) Assert.True(W(i) >= W(i - 1)); Assert.Equal(200, p.Max(q => q.X), 3);
    }

    [Fact] public void NewShapeCanStartInsidePrevious()
    { ed.Tool = Tool.Rect; Drag(50, 50, 250, 250); Drag(150, 150, 200, 200); Assert.Equal(2, ed.State.Objects.Count); }

    [Fact] public void TextInsideFrameIsReachable()
    { var t = PutText("abc", 150, 150); ed.Tool = Tool.Rect; Drag(100, 100, 300, 250); ed.Tool = Tool.Cursor; Click(100, 170); Assert.IsType<BoxObject>(ed.Selected); Click(160, 160); Assert.Equal(t.Id, ed.SelectedId); }

    // ---- прочее ----
    [Fact] public void PickerReturnsToTool()
    { ed.PasteImage(Raster.Solid(100, 100, Blue)); ed.Tool = Tool.Pencil; ed.Tool = Tool.Picker; Click(50, 50); Assert.Equal(Blue, ed.Color); Assert.Equal(Tool.Pencil, ed.Tool); }

    [Fact] public void SliderIsOneUndoStep()
    { ed.Tool = Tool.Line; Drag(10, 10, 200, 100); for (int i = 1; i < 30; i++) ed.SetSize(i); ed.Undo(); Assert.Equal(5, ((LineObject)ed.State.Objects[0]).Thickness); ed.Undo(); Assert.Empty(ed.State.Objects); Assert.False(ed.IsDirty); }

    [Fact] public void OrderCommands()
    { ed.PasteImage(Raster.Solid(50, 50, Red)); int a = ed.SelectedId; ed.PasteImage(Raster.Solid(50, 50, Blue)); Assert.Equal(Blue, At(5, 5)); ed.ToBack(); Assert.Equal(Red, At(5, 5)); ed.ToFront(); Assert.Equal(Blue, At(5, 5)); }

    [Fact] public void EscapeCancelsDrag()
    { ed.PasteImage(Raster.Solid(50, 50, Red)); ed.MouseDown(new Pt(25, 25), false); ed.MouseMove(new Pt(90, 90), false); ed.Escape(); Assert.Equal(0, ed.Selected.Bounds.X); ed.MouseUp(new Pt(90, 90), false); Assert.Equal(0, ed.Selected.Bounds.X); }
}

public class RasterTests
{
    static Raster Noise(int w, int h)
    {
        var px = new byte[w * h * 4]; new Random(5).NextBytes(px);
        for (int i = 0; i < px.Length; i += 4) { byte a = px[i + 3]; for (int k = 0; k < 3; k++) px[i + k] = (byte)(px[i + k] * a / 255); }
        return Raster.FromPixels(px, w, h);
    }
    static void Same(Raster a, Raster b) { Assert.Equal((a.Width, a.Height), (b.Width, b.Height)); Assert.True(a.ToPixels().AsSpan().SequenceEqual(b.ToPixels())); }

    [Fact] public void RoundTrip() { var r = Noise(301, 257); Same(r, Raster.FromPixels(r.ToPixels(), 301, 257)); }
    [Fact] public void Rotations() { var r = Noise(150, 131); Same(r, r.Rotate(1).Rotate(3)); Same(r.Rotate(2), r.Rotate(1).Rotate(1)); Assert.Equal(r.Pixel(0, 130), r.Rotate(1).Pixel(0, 0)); }
    [Fact] public void Flips() { var r = Noise(150, 131); Same(r, r.Flip(true).Flip(true)); Same(r.Flip(true).Flip(false), r.Rotate(2)); }
    [Fact] public void CropOutside() { var r = Noise(150, 131); var c = r.Crop(-10, -5, 200, 180); Assert.Equal(0u, c.Pixel(0, 0)); Assert.Equal(r.Pixel(3, 4), c.Pixel(13, 9)); }
    [Fact] public void ResizeKeepsFlatColor() { var r = Raster.Solid(300, 200, 0xFF336699).Resize(77, 51); for (int i = 0; i < 77; i += 7) Assert.Equal(0xFF336699, r.Pixel(i, 25)); }
    [Fact] public void StrokeTouchesFewTiles()
    { var r = Raster.Solid(2000, 2000, 0xFFFF0000); var s = new StrokeSession(r, 5, true, 0); s.Segment(new Pt(50, 50), new Pt(60, 60)); int n = 0; for (int i = 0; i < r.TileCount; i++) if (!ReferenceEquals(r.Tile(i), s.Current.Tile(i))) n++; Assert.Equal(1, n); }
    [Fact] public void StrokeHasNoJoints()
    { var a = new StrokeSession(Raster.Empty(200, 40), 3, false, 0xFF000000); a.Segment(new Pt(10, 20.5), new Pt(190, 20.5)); var b = new StrokeSession(Raster.Empty(200, 40), 3, false, 0xFF000000); for (int x = 10; x < 190; x += 10) b.Segment(new Pt(x, 20.5), new Pt(x + 10, 20.5)); Same(a.Current, b.Current); }
}
