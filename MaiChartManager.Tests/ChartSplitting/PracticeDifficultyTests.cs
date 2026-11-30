using System.Xml;
using MaiChartManager.Services.ChartSplitting;

namespace MaiChartManager.Tests.ChartSplitting;

public class PracticeDifficultyTests
{
    [Fact]
    public void SplitKeepsSourceLevelBadgeAndOnlyZerosTheClonedConstants()
    {
        var src = new XmlDocument();
        var difficulties = string.Concat(Enumerable.Range(0, 6).Select(i => $"<Notes><file><path>source.ma2</path></file><level>{10 + i}</level><levelDecimal>9</levelDecimal><musicLevelID>{17 + i}</musicLevelID><maxNotes>48</maxNotes><isEnable>true</isEnable></Notes>"));
        src.LoadXml($"<MusicData><dataName>original</dataName><name><id>1</id><str>Source</str></name><sortName>SOURCE</sortName><bpm>180</bpm><cueName><id>1</id><str>Source</str></cueName><movieName><id>1</id><str>Source</str></movieName><notesData>{difficulties}</notesData></MusicData>");
        var before = src.OuterXml;
        // A section can start at a fractional MA2 tempo; the song list reads its display BPM as Int32.
        var result = ChartSplitExportService.BuildXml(src, 18000, 1, 3, 12, 57.333);
        Assert.Equal(180, XmlConvert.ToInt32(result.DocumentElement!["bpm"]!.InnerText));
        var notes = result.SelectNodes("/MusicData/notesData/Notes")!.Cast<XmlElement>().ToArray();
        Assert.Equal(6, notes.Length);
        for (int i = 0; i < notes.Length; i++)
        {
            Assert.Equal((17 + i).ToString(), notes[i]["musicLevelID"]!.InnerText);
            Assert.Equal("0", notes[i]["level"]!.InnerText);
            Assert.Equal("0", notes[i]["levelDecimal"]!.InnerText);
            Assert.Equal(i == 3 ? "true" : "false", notes[i]["isEnable"]!.InnerText);
        }
        Assert.Equal(before, src.OuterXml);
    }
}
