using System.Linq;
using Paintix.Core;
using Xunit;

public class FileLinksTests
{
    const string Exe = @"C:\Мои программы\Paintix.exe";

    [Fact]
    public void Command_quotes_both_the_program_and_the_file()
    {
        Assert.Equal("\"C:\\Мои программы\\Paintix.exe\" \"%1\"", FileLinks.Command(Exe));
        Assert.Equal(2, FileLinks.Entries(Exe).Count(e => e.Key.EndsWith(@"\shell\open\command") && e.Value == FileLinks.Command(Exe)));
    }

    [Theory]
    [InlineData(".png")] [InlineData(".jpg")] [InlineData(".jpeg")] [InlineData(".bmp")] [InlineData(".gif")] [InlineData(".webp")]
    public void Each_picture_type_is_offered(string ext)
    {
        var all = FileLinks.Entries(Exe).ToList();
        Assert.Contains((@"Applications\Paintix.exe\SupportedTypes", ext, ""), all);
        Assert.Contains((ext + @"\OpenWithProgids", "Paintix.Image", ""), all);
    }

    [Fact]
    public void Foreign_keys_get_only_our_own_value_and_the_default_program_is_untouched()
    {
        var foreign = FileLinks.Entries(Exe).Where(e => !FileLinks.OwnKeys.Any(k => e.Key == k || e.Key.StartsWith(k + @"\"))).ToList();
        Assert.Equal(FileLinks.Extensions.Length, foreign.Count);
        Assert.All(foreign, e => { Assert.EndsWith(@"\OpenWithProgids", e.Key); Assert.Equal(FileLinks.ProgId, e.Name); });
    }
}
