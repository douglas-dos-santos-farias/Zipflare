using Zipflare.Gui.Controls;

namespace Zipflare.Gui.Tests;

public class BlockGridTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(564)]
    public void Blocks_AreAllEmptyAtTheStart_AndAllFullAtTheEnd(int cells)
    {
        for (var i = 0; i < cells; i++)
        {
            Assert.Equal(0, BlockGrid.Level((double)i / cells, 0, cells));
            Assert.Equal(1, BlockGrid.Level((double)i / cells, 1, cells));
        }
    }

    [Fact]
    public void Blocks_FillInOrder_AndNeverGoBack()
    {
        for (var fraction = 0.0; fraction <= 1; fraction += 0.05)
        {
            Assert.True(BlockGrid.Level(0.2, fraction, 100) >= BlockGrid.Level(0.6, fraction, 100));
            Assert.True(BlockGrid.Level(0.6, fraction + 0.05, 100) >= BlockGrid.Level(0.6, fraction, 100));
        }
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(2, 1)]
    public void OutOfRange_IsClamped(double fraction, double expected) =>
        Assert.Equal(expected, BlockGrid.Level(0.5, fraction, 100));
}
