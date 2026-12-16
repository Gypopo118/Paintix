using System.Linq;
using Paintix.Core;
using Xunit;

/// <summary>Картинка из «Файл → Открыть» ведёт себя так же, как вставленная.</summary>
public class OpenedFileTests
{
    const uint Red = 0xFFFF0000, Blue = 0xFF0000FF, White = 0xFFFFFFFF;
    readonly FakeRenderer fake = new FakeRenderer();
    readonly Editor ed;
    readonly Raster file;

    public OpenedFileTests()
    {
        // Красная картинка с синим правым краем: по нему видно, что ничего не обрезано.
        var px = Raster.Solid(200, 100, Red).ToPixels();
        for (int y = 0; y < 100; y++) for (int x = 180; x < 200; x++) { int i = (y * 200 + x) * 4; px[i] = 255; px[i + 2] = 0; }
        file = Raster.FromPixels(px, 200, 100);
        ed = new Editor(fake); ed.Show(new Document(DocState.FromImage(file)));
    }

    void Drag(Pt a, double dx, double dy)
    {
        var b = a + new Pt(dx, dy); ed.MouseDown(a, false);
        for (int i = 1; i <= 5; i++) ed.MouseMove(a + (b - a) * (i / 5.0), false);
        ed.MouseUp(b, false);
    }
    void Click(double x, double y) { ed.MouseDown(new Pt(x, y), false); ed.MouseUp(new Pt(x, y), false); }
    uint At(int x, int y) => fake.Flatten(ed.State, new Rc(x, y, 1, 1)).Pixel(0, 0);

    [Fact] public void OpensAtItsOwnSizeUnchanged()
    {
        Assert.Equal((200, 100), (ed.State.W, ed.State.H)); Assert.False(ed.State.Transparent); Assert.False(ed.IsDirty); Assert.Null(ed.Selected);
        Assert.Equal(file.ToPixels(), fake.Flatten(ed.State, ed.State.Canvas).ToPixels());
    }

    [Fact] public void ClickSelectsAndCopies()
    {
        Click(50, 50); Assert.NotNull(ed.Selected); Assert.False(ed.IsDirty);
        Assert.Equal(file.ToPixels(), ed.CopyPixels().ToPixels()); Assert.IsType<ImageObject>(ed.CopyObject());
        ed.Delete(); Assert.Equal(White, At(50, 50));
    }

    [Theory] [InlineData(CanvasGrip.E, -120, 0)] [InlineData(CanvasGrip.S, 0, -60)] [InlineData(CanvasGrip.SE, -120, -60)] [InlineData(CanvasGrip.NW, 120, 60)] [InlineData(CanvasGrip.W, 120, 0)]
    public void ShrinkingCanvasHidesButDoesNotCut(CanvasGrip g, double dx, double dy)
    {
        Drag(ed.CanvasGripPoint(g), dx, dy); Assert.True(ed.State.Overflows(ed.State.Objects.Single()));
        Drag(ed.CanvasGripPoint(g), -dx, -dy); Assert.Equal((200, 100), (ed.State.W, ed.State.H));
        Assert.Equal(file.ToPixels(), fake.Flatten(ed.State, ed.State.Canvas).ToPixels());
    }

    [Theory] [InlineData(CanvasGrip.E, -80, 0)] [InlineData(CanvasGrip.S, 0, -40)] [InlineData(CanvasGrip.SE, -80, -40)] [InlineData(CanvasGrip.NW, 80, 40)]
    public void CanvasGripWorksOverSelectedPicture(CanvasGrip g, double dx, double dy)
    {
        Click(50, 50); Drag(ed.CanvasGripPoint(g), dx, dy); Assert.NotNull(ed.Selected);
        Drag(ed.CanvasGripPoint(g), -dx, -dy); Assert.Equal((200, 100), (ed.State.W, ed.State.H)); Assert.Equal(Blue, At(190, 50));
    }

    [Fact] public void MovesAndScalesOnBiggerCanvas()
    {
        Drag(ed.CanvasGripPoint(CanvasGrip.SE), 200, 200); Assert.Equal(White, At(300, 200));
        Drag(new Pt(50, 50), 100, 80); Assert.Equal(new Rc(100, 80, 200, 100), ed.Selected.Bounds); Assert.Equal(White, At(50, 50)); Assert.Equal(Blue, At(290, 100));
        Drag(new Pt(300, 180), -100, -50); Assert.Equal(new Rc(100, 80, 100, 50), ed.Selected.Bounds);
    }

    [Fact] public void TransparentPictureStaysTransparent()
    {
        ed.Show(new Document(DocState.FromImage(Raster.Solid(40, 40, Red).Crop(-10, -10, 60, 60))));
        Assert.True(ed.State.Transparent); Assert.Equal(0u, At(2, 2)); Assert.Equal(Red, At(30, 30)); Click(2, 2); Assert.NotNull(ed.Selected);
    }
}
