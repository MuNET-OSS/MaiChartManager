using MaiChartManager.Services.ChartSplitting;
namespace MaiChartManager.Tests.ChartSplitting;

public class PracticeRangeTests
{
    [Theory]
    [InlineData(123, 8999)]
    [InlineData(10123, 18999)]
    public void LastSlotThenRefuseRatherThanWrap(int source, int last)
    {
        var taken = Enumerable.Range(8000, 999).ToArray();
        Assert.Equal(new[] { last }, ChartSplitExportService.AllocateIds(source, taken, 1));
        Assert.Throws<InvalidDataException>(() => ChartSplitExportService.AllocateIds(source, taken, 2));
    }
}
