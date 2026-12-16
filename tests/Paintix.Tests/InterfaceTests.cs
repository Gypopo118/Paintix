using System;
using System.Linq;
using Paintix.Core;
using Xunit;

/// <summary>Доработки по первому отзыву: вкладки, ручки холста, два цвета, квадратный ластик, контуры за холстом.</summary>
public class InterfaceTests
{
    const uint Red = 0xFFFF0000, Blue = 0xFF0000FF, White = 0xFFFFFFFF, Black = 0xFF000000;
    readonly FakeRenderer fake = new FakeRenderer();
    readonly Editor ed;
    public InterfaceTests() { ed = new Editor(fake); ed.Reset(new DocState { W = 400, H = 300 }); }

    void Drag(double x0, double y0, double x1, double y1)
    {
        ed.MouseDown(new Pt(x0, y0), false);
        for (int i = 1; i <= 5; i++) ed.MouseMove(new Pt(x0 + (x1 - x0) * i / 5, y0 + (y1 - y0) * i / 5), false);
        ed.MouseUp(new Pt(x1, y1), false);
    }
    uint At(int x, int y) => fake.Flatten(ed.State, new Rc(x, y, 1, 1)).Pixel(0, 0);

    // ---- ручки холста ----
    [Theory]
    [InlineData(CanvasGrip.NW, 440, 320, 40, 20, CursorKind.SizeNWSE)] [InlineData(CanvasGrip.N, 400, 320, 0, 20, CursorKind.SizeNS)]
    [InlineData(CanvasGrip.NE, 360, 320, 0, 20, CursorKind.SizeNESW)] [InlineData(CanvasGrip.E, 360, 300, 0, 0, CursorKind.SizeWE)]
    [InlineData(CanvasGrip.SE, 360, 280, 0, 0, CursorKind.SizeNWSE)] [InlineData(CanvasGrip.S, 400, 280, 0, 0, CursorKind.SizeNS)]
    [InlineData(CanvasGrip.SW, 440, 280, 40, 0, CursorKind.SizeNESW)] [InlineData(CanvasGrip.W, 440, 300, 40, 0, CursorKind.SizeWE)]
    public void CanvasGripMovesItsOwnSide(CanvasGrip g, int w, int h, int x, int y, CursorKind cursor)
    {
        ed.PasteImage(Raster.Solid(60, 60, Red)); ed.ClearSelection();
        var p = ed.CanvasGripPoint(g); Assert.Equal(cursor, ed.CursorAt(p)); Drag(p.X, p.Y, p.X - 40, p.Y - 20);
        Assert.Equal((w, h), (ed.State.W, ed.State.H)); Assert.Equal(new Rc(x, y, 60, 60), ed.State.Objects[0].Bounds);
        ed.Undo(); Assert.Equal(400, ed.State.W); Assert.Equal(0, ed.State.Objects[0].Bounds.X);
    }

    [Fact] public void LeftTopGripShiftsOpenedPicture()
    {
        var px = Raster.Solid(400, 300, Blue).Erase(new Region(new Rc(0, 0, 50, 50), false), new Rc(0, 0, 400, 300), false);
        ed.Reset(new DocState { W = 400, H = 300, Background = px });
        var p = ed.CanvasGripPoint(CanvasGrip.NW); Drag(p.X, p.Y, p.X + 40, p.Y + 40);
        Assert.Equal((360, 260), (ed.State.W, ed.State.H)); Assert.Equal(White, At(5, 5)); Assert.Equal(Blue, At(15, 15)); Assert.Equal(Blue, At(359, 259));
        p = ed.CanvasGripPoint(CanvasGrip.NW); Drag(p.X, p.Y, p.X - 100, p.Y - 100);
        Assert.Equal(460, ed.State.W); Assert.Equal(White, At(50, 50)); Assert.Equal(Blue, At(120, 120)); Assert.Equal(Blue, At(459, 359));
    }

    [Fact] public void ShiftIsKnownOnlyWhileDragging()
    {
        var p = ed.CanvasGripPoint(CanvasGrip.W); ed.MouseDown(p, false); ed.MouseMove(p + new Pt(-30, 0), false);
        Assert.Equal(-30, ed.CanvasShift.X); ed.MouseUp(p + new Pt(-30, 0), false); Assert.Equal(0, ed.CanvasShift.X); Assert.Equal(430, ed.State.W);
    }

    // ---- то, что осталось за холстом ----
    [Fact] public void ShrunkCanvasReportsHiddenParts()
    {
        ed.Tool = Tool.Rect; Drag(200, 100, 350, 200); ed.Tool = Tool.Line; Drag(10, 250, 400, 250); ed.ClearSelection();
        Assert.DoesNotContain(ed.State.Objects, ed.State.Overflows);       // линия до самого края ещё не «за холстом»
        var p = ed.CanvasGripPoint(CanvasGrip.E); Drag(p.X, p.Y, p.X - 100, p.Y);
        Assert.All(ed.State.Objects, o => Assert.True(ed.State.Overflows(o)));
    }

    [Fact] public void HiddenPencilSurvivesNewStroke()
    {
        ed.Tool = Tool.Pencil; ed.SetSize(6); Drag(300, 50, 390, 50);
        var p = ed.CanvasGripPoint(CanvasGrip.E); Drag(p.X, p.Y, p.X - 200, p.Y); Drag(20, 100, 80, 100);
        Assert.Equal(2, ed.State.Objects.Count); ed.SetCanvas(400, 300, false); Assert.Equal(Black, At(350, 50)); Assert.Equal(Black, At(50, 100));
    }

    [Fact] public void OutlineFollowsPixels()
    {
        var r = Raster.Empty(300, 300); Assert.Empty(r.Outline(10));
        r = Raster.Solid(40, 20, Red).Crop(-130, -10, 300, 300); var s = r.Outline(10);
        Assert.Equal(4, s.Count); Assert.Contains(s, v => v.SequenceEqual(new[] { 130, 10, 170, 10 })); Assert.Contains(s, v => v.SequenceEqual(new[] { 170, 10, 170, 30 }));
        Assert.Null(r.Outline(3));
    }

    // ---- цвета ----
    [Fact] public void TwoColorsStartBlackAndWhite()
    {
        Assert.Equal((Black, White, 0), (ed.ColorAt(0), ed.ColorAt(1), ed.ActiveColor)); Assert.Equal(Black, ed.Color);
        ed.ActivateColor(1); Assert.Equal(White, ed.Color); ed.SetColor(Red); Assert.Equal((Black, Red), (ed.ColorAt(0), ed.ColorAt(1)));
        ed.Tool = Tool.Rect; Drag(10, 10, 100, 100); Assert.Equal(Red, ((BoxObject)ed.Selected).Color);
        ed.ActivateColor(0); Assert.Equal(Black, ((BoxObject)ed.Selected).Color); Assert.Equal(Black, ed.TextStyle.Color);
        ed.SetColor(Blue); ed.ResetColors(); Assert.Equal((Black, White, 0), (ed.ColorAt(0), ed.ColorAt(1), ed.ActiveColor));
        Assert.Equal(Blue, ((BoxObject)ed.Selected).Color);
    }

    // ---- квадратный ластик ----
    [Fact] public void SquareEraserCutsCornersRoundDoesNot()
    {
        ed.PasteImage(Raster.Solid(200, 200, Red)); ed.Tool = Tool.SquareEraser; ed.SetSize(20); Drag(50, 50, 50, 50);
        Assert.Equal(White, At(40, 40)); Assert.Equal(White, At(59, 59)); Assert.Equal(Red, At(39, 50)); Assert.Equal(Red, At(60, 50));
        ed.Undo(); ed.Tool = Tool.Eraser; Assert.Equal(20, ed.EraserSize); Drag(50, 50, 50, 50);
        Assert.Equal(Red, At(40, 40)); Assert.Equal(White, At(50, 50));
    }

    [Fact] public void SquareEraserLeavesNoGapsOnDiagonal()
    {
        ed.PasteImage(Raster.Solid(200, 200, Red)); ed.Tool = Tool.SquareEraser; ed.SetSize(10); ed.MouseDown(new Pt(20, 20), false); ed.MouseMove(new Pt(150, 110), false); ed.MouseUp(new Pt(150, 110), false);
        for (int i = 0; i <= 50; i++) Assert.Equal(White, At(20 + 130 * i / 50, 20 + 90 * i / 50));
        Assert.Equal(Red, At(150, 60)); Assert.Equal(Red, At(40, 90));
    }

    [Fact] public void SquareEraserReachesWithCorner()
    {
        ed.PasteImage(Raster.Solid(100, 100, Red)); ed.Tool = Tool.SquareEraser; ed.SetSize(40); Drag(115, 115, 115, 115);
        Assert.Equal(White, At(97, 97)); Assert.Equal(Red, At(90, 90));
    }

    // ---- вкладки ----
    [Fact] public void DocumentsKeepTheirOwnHistoryAndSelection()
    {
        var a = ed.Document; ed.PasteImage(Raster.Solid(50, 50, Red)); int picked = ed.SelectedId; Assert.True(a.IsDirty);
        var b = new Document(new DocState { W = 100, H = 80 }); ed.Show(b);
        Assert.Equal(100, ed.State.W); Assert.Empty(ed.State.Objects); Assert.False(ed.CanUndo); Assert.False(b.IsDirty); Assert.Null(ed.Selected);
        ed.PasteImage(Raster.Solid(20, 20, Blue)); ed.MarkSaved(); Assert.False(b.IsDirty); Assert.True(a.IsDirty);
        ed.Show(a); Assert.Equal(picked, ed.SelectedId); Assert.Equal(Red, At(10, 10)); ed.Undo(); Assert.Empty(ed.State.Objects); Assert.False(a.IsDirty);
        ed.Redo(); ed.Show(b); Assert.Single(ed.State.Objects); Assert.True(ed.CanUndo); Assert.False(ed.CanRedo);
    }

    [Fact] public void SwitchingCancelsUnfinishedDrag()
    {
        var a = ed.Document; ed.Tool = Tool.Rect; ed.MouseDown(new Pt(10, 10), false); ed.MouseMove(new Pt(90, 90), false);
        ed.Show(new Document(new DocState())); Assert.False(ed.Busy); Assert.Empty(a.State.Objects);
    }
}
