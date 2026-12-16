using Paintix.Core;
using Xunit;

/// <summary>Запуск в прежнем окне и с прежним размером листа.</summary>
public class PlacementTests
{
    static readonly Rc Area = new Rc(0, 0, 1920, 1040);
    static Rc? Window(Rc r) => Placement.Window(r, Area, 800, 500);

    [Fact] public void Window_returns_exactly_where_it_was() => Assert.Equal(new Rc(100, 50, 1200, 800), Window(new Rc(100, 50, 1200, 800)));
    [Fact] public void Half_screen_keeps_its_invisible_border() => Assert.Equal(new Rc(-7, 0, 974, 1047), Window(new Rc(-7, 0, 974, 1047)));
    [Fact] public void Window_larger_than_a_new_screen_is_cut() => Assert.Equal(new Rc(0, 0, 1952, 1072), Window(new Rc(0, 0, 3000, 2000)));
    [Theory]
    [InlineData(1900, 100)] [InlineData(-1180, 100)] [InlineData(100, 1035)] [InlineData(100, -700)] [InlineData(5000, 5000)]
    public void Window_that_cannot_be_grabbed_is_centred(double x, double y) => Assert.Null(Window(new Rc(x, y, 1200, 800)));
    [Fact] public void Broken_settings_are_ignored() => Assert.Null(Window(new Rc(0, 0, 0, 0)));

    [Fact] public void Sheet_fills_the_view_except_the_gap() => Assert.Equal(new Pt(1160, 560), Placement.Sheet(1200.4, 600.9, 20));
    [Fact] public void Sheet_has_a_sane_size_without_a_view() => Assert.Equal(new Pt(1280, 720), Placement.Sheet(0, 0, 20));

    // ---- какой размер холста запоминать ----
    readonly Editor ed = new Editor(new FakeRenderer()); int told;
    public PlacementTests() { ed.Reset(new DocState { W = 400, H = 300 }); ed.CanvasSized += () => told++; }

    void Drag(Pt a, double dx, double dy)
    { ed.MouseDown(a, false); ed.MouseMove(new Pt(a.X + dx, a.Y + dy), false); Assert.Equal(0, told); ed.MouseUp(new Pt(a.X + dx, a.Y + dy), false); }

    [Fact] public void Stretching_the_canvas_is_reported_once_with_the_final_size()
    { (int, int) seen = default; ed.CanvasSized += () => seen = (ed.State.W, ed.State.H); Drag(ed.CanvasGripPoint(CanvasGrip.SE), 100, 50); Assert.Equal(1, told); Assert.Equal((500, 350), seen); }
    [Fact] public void Exact_size_is_reported() { ed.SetCanvas(640, 480, false); Assert.Equal(1, told); ed.SetCanvas(640, 480, true); Assert.Equal(1, told); }
    [Fact] public void Resizing_an_empty_sheet_is_reported() { ed.Resize(800, 600); Assert.Equal(1, told); }
    [Fact] public void Growth_crop_and_scaling_of_a_drawing_are_not_reported()
    {
        ed.PasteImage(Raster.Solid(700, 500, 0xFFFF0000)); Assert.Equal(700, ed.State.W);
        ed.Resize(350, 250); ed.ClearSelection(); ed.Resize(350, 250); ed.SelectAll(); ed.Crop(); Assert.Equal(0, told);
    }
}
