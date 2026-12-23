using System.Linq;
using Paintix.Core;
using Xunit;

public class LayerTests
{
    const uint Red = 0xFFFF0000, Blue = 0xFF0000FF, White = 0xFFFFFFFF;
    readonly FakeRenderer fake = new FakeRenderer();
    readonly Editor ed;
    public LayerTests() { ed = new Editor(fake); ed.Reset(new DocState { W = 400, H = 300 }); }
    uint At(int x, int y) => fake.Flatten(ed.State, new Rc(x, y, 1, 1)).Pixel(0, 0);

    DocObject Put(uint c, double x, double y, int w, int h)
    {
        ed.PasteObject(new ImageObject { Pixels = Raster.Solid(w, h, c), Place = new Rc(x, y, w, h) });
        return ed.Selected;
    }

    [Fact] public void MergeKeepsLookAndMakesOneLayer()
    {
        var a = Put(Red, 10, 10, 100, 100); var b = Put(Blue, 60, 60, 100, 100);
        var before = Enumerable.Range(0, 20).Select(i => At(i * 9, i * 9)).ToArray();
        ed.Merge(new[] { a.Id, b.Id });
        Assert.Single(ed.State.Objects);
        var m = Assert.IsType<ImageObject>(ed.State.Objects[0]);
        Assert.True(m.Merged); Assert.Equal(new Rc(10, 10, 150, 150), m.Place);
        Assert.Equal(m.Id, ed.SelectedId);
        Assert.Equal(before, Enumerable.Range(0, 20).Select(i => At(i * 9, i * 9)).ToArray());
        Assert.Equal(Blue, At(80, 80));                     // верхний слой остался сверху
        Assert.Equal(0u, m.Pixels.Pixel(140, 5) >> 24);     // пустой угол прозрачный
    }

    [Fact] public void MergedLayerTakesPlaceOfTopmost()
    {
        var a = Put(Red, 0, 0, 50, 50); var mid = Put(White, 0, 0, 10, 10); var b = Put(Blue, 100, 100, 50, 50); var top = Put(Red, 300, 0, 20, 20);
        ed.Merge(new[] { b.Id, a.Id });
        var ids = ed.State.Objects.Select(o => o.Id).ToArray();
        Assert.Equal(3, ids.Length);
        Assert.Equal(mid.Id, ids[0]); Assert.Equal(top.Id, ids[2]);
        Assert.True(((ImageObject)ed.State.Objects[1]).Merged);
    }

    [Fact] public void MergeNeedsTwoLayers()
    {
        var a = Put(Red, 0, 0, 50, 50);
        Assert.False(ed.CanMerge(new[] { a.Id }));
        ed.Merge(new[] { a.Id });
        Assert.Same(a, ed.State.Objects.Single());
    }

    [Fact] public void TextBecomesPixelsAndUndoBringsItBack()
    {
        var pic = Put(White, 0, 0, 200, 100);
        var t = fake.Measure(new TextObject { Text = "Привет", Size = 20, Color = Red, Place = new Rc(20, 20, 10, 10) }, 300);
        ed.CommitText(t);
        var before = ed.State;
        ed.Merge(new[] { pic.Id, t.Id });
        Assert.DoesNotContain(ed.State.Objects, o => o is TextObject);
        Assert.Equal(Red, At(25, 25));
        ed.Undo();
        Assert.Same(before, ed.State);
    }

    [Fact] public void MergeKeepsPartsBehindCanvasEdge()
    {
        var a = new ImageObject { Pixels = Raster.Solid(50, 50, Red), Place = new Rc(0, 0, 50, 50) };
        var b = new ImageObject { Pixels = Raster.Solid(50, 50, Blue), Place = new Rc(380, 280, 50, 50) };
        ed.Reset(new DocState { W = 400, H = 300, Objects = new DocObject[] { a, b } });
        ed.Merge(new[] { a.Id, b.Id });
        var m = (ImageObject)ed.State.Objects.Single();
        Assert.Equal(new Rc(0, 0, 430, 330), m.Place);
    }

    [Fact] public void NewObjectGoesOnTop()
    {
        var a = Put(Red, 0, 0, 50, 50); var b = Put(Blue, 0, 0, 50, 50);
        ed.Merge(new[] { a.Id, b.Id });
        ed.PasteText("Подпись");
        Assert.IsType<TextObject>(ed.State.Top);
    }

    [Fact] public void Names()
    {
        Assert.Equal("Картинка", Layers.Name(new ImageObject { Pixels = Raster.Solid(1, 1, Red) }));
        Assert.Equal("Стрелка", Layers.Name(new LineObject { Arrow = true }));
        Assert.Equal("«Привет»", Layers.Name(new TextObject { Text = "Привет" }));
        Assert.Equal("«Привет…»", Layers.Name(new TextObject { Text = "Привет\nмир" }));
        Assert.Equal("«Очень длинная подпись…»", Layers.Name(new TextObject { Text = "Очень длинная подпись к картинке" }));
    }
}

public class LayerOrderTests
{
    readonly FakeRenderer fake = new FakeRenderer();
    readonly Editor ed;
    public LayerOrderTests() { ed = new Editor(fake); ed.Reset(new DocState { W = 400, H = 300 }); }
    DocObject Put(uint c) { ed.PasteObject(new ImageObject { Pixels = Raster.Solid(20, 20, c), Place = new Rc(0, 0, 20, 20) }); return ed.Selected; }
    int[] Ids => ed.State.Objects.Select(o => o.Id).ToArray();

    [Fact] public void MoveLayerUpAndDownAndUndo()
    {
        var a = Put(0xFFFF0000); var b = Put(0xFF00FF00); var c = Put(0xFF0000FF);
        ed.MoveLayer(a.Id, 2);
        Assert.Equal(new[] { b.Id, c.Id, a.Id }, Ids);
        Assert.Equal(0xFFFF0000, fake.Flatten(ed.State, new Rc(5, 5, 1, 1)).Pixel(0, 0));
        ed.MoveLayer(a.Id, 0);
        Assert.Equal(new[] { a.Id, b.Id, c.Id }, Ids);
        ed.Undo();
        Assert.Equal(new[] { b.Id, c.Id, a.Id }, Ids);
    }

    [Fact] public void MoveToSamePlaceAddsNoUndoStep()
    {
        var a = Put(0xFFFF0000); var b = Put(0xFF00FF00);
        var s = ed.State; ed.MoveLayer(b.Id, 1);
        Assert.Same(s, ed.State);
    }

    [Fact] public void RemoveLayerClearsSelectionAndUndoes()
    {
        var a = Put(0xFFFF0000); var b = Put(0xFF00FF00);
        ed.RemoveLayer(b.Id);
        Assert.Equal(new[] { a.Id }, Ids); Assert.Null(ed.Selected);
        ed.Undo();
        Assert.Equal(new[] { a.Id, b.Id }, Ids);
    }
}

public class HiddenLayerTests
{
    const uint Red = 0xFFFF0000, Blue = 0xFF0000FF, White = 0xFFFFFFFF;
    readonly FakeRenderer fake = new FakeRenderer();
    readonly Editor ed;
    public HiddenLayerTests() { ed = new Editor(fake); ed.Reset(new DocState { W = 400, H = 300 }); }
    DocObject Put(uint c, double x = 0) { ed.PasteObject(new ImageObject { Pixels = Raster.Solid(50, 50, c), Place = new Rc(x, 0, 50, 50) }); return ed.Selected; }
    uint At(int x, int y) => fake.Flatten(ed.State, new Rc(x, y, 1, 1)).Pixel(0, 0);

    [Fact] public void HiddenLayerIsNotDrawnNorHitAndUndoShowsIt()
    {
        var a = Put(Red); var b = Put(Blue);
        ed.SetHidden(b.Id, true);
        Assert.Null(ed.Selected);
        Assert.Equal(Red, At(10, 10));
        Assert.Equal(a.Id, ed.HitObject(new Pt(10, 10)).Id);
        ed.Select(b.Id); Assert.Null(ed.Selected);
        ed.Undo();
        Assert.False(ed.State.Find(b.Id).Hidden);
        Assert.Equal(Blue, At(10, 10));
    }

    [Fact] public void HiddenLayerStaysOutOfMerge()
    {
        var a = Put(Red); var b = Put(Blue, 100); var c = Put(White, 200);
        ed.SetHidden(b.Id, true);
        Assert.False(ed.CanMerge(new[] { a.Id, b.Id }));
        ed.Merge(new[] { a.Id, b.Id, c.Id });
        Assert.Equal(2, ed.State.Objects.Count);
        Assert.Contains(ed.State.Objects, o => o.Id == b.Id && o.Hidden);
    }

    [Fact] public void HiddenLayerCanBeMovedAndRemoved()
    {
        var a = Put(Red); var b = Put(Blue);
        ed.SetHidden(b.Id, true);
        ed.MoveLayer(b.Id, 0);
        Assert.Equal(b.Id, ed.State.Objects[0].Id);
        ed.RemoveLayer(b.Id);
        Assert.Single(ed.State.Objects);
    }

    [Fact] public void EraserAndDeleteSkipHiddenLayer()
    {
        var a = Put(Red); var b = Put(Blue);
        ed.SetHidden(b.Id, true);
        ed.Tool = Tool.SelectRect;
        ed.MouseDown(new Pt(0, 0), false); ed.MouseMove(new Pt(30, 30), false); ed.MouseUp(new Pt(30, 30), false);
        ed.Delete();
        var hb = (ImageObject)ed.State.Find(b.Id);
        Assert.Same(((ImageObject)b).Pixels, hb.Pixels);
        Assert.NotSame(((ImageObject)a).Pixels, ((ImageObject)ed.State.Find(a.Id)).Pixels);
    }
}
