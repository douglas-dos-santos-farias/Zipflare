using Turbozip.Gui.Controls;

namespace Turbozip.Gui.Tests;

public class BlockGridTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.42, 236)]
    [InlineData(0.999, 563)]
    [InlineData(1, 564)]
    [InlineData(-1, 0)]
    [InlineData(2, 564)]
    public void FilledCells(double fraction, int expected) => Assert.Equal(expected, BlockGrid.FilledCells(fraction, 564));
}
