using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using MaiChartManager.Services.ChartSplitting;

namespace MaiChartManager.Tests.Controllers.Charts;

public sealed class ChartSplitInstallTests:IDisposable
{
    private readonly DirectoryInfo temp=Directory.CreateTempSubdirectory("mcm-test-opt-");
    private string Root=>temp.FullName;
    private string Option=>Path.Combine(Root,"option");
    private string Streaming=>Path.Combine(Root,"Sinmai_Data","StreamingAssets");
    private string Marker=>Path.Combine(Streaming,"A000","DataConfig.xml");
    private const string MarkerXml="<DataConfig><version><major>1</major><minor>70</minor><release>0</release></version></DataConfig>";
    public ChartSplitInstallTests(){Directory.CreateDirectory(Path.GetDirectoryName(Marker)!);File.WriteAllText(Marker,MarkerXml);}
    public void Dispose()=>temp.Delete(true);
    private static ChartSplitRequest Req=>new([384],2,2,1,1);
    private ChartSplitPlan Plan(ChartSplitRequest? request=null){var cat=ChartSplitCatalog.Scan(Root,default);var (g,v)=cat.Practice.Resolve();return cat.Plan(10100,"曲",g,v,[new(g,"练习分区")],[new(v,"练习分区")],2,request);}
    private static MemoryStream Pack(ChartSplitPlan plan){var ms=new MemoryStream();using(var z=new ZipArchive(ms,ZipArchiveMode.Create,true))ChartSplitPractice.AddDefinitions(z,plan.OptName,plan.GenreId,plan.VersionId);ms.Position=0;return ms;}
    private void Song(string pkg,int id,int cue,string title) {
        var dir=Directory.CreateDirectory(Path.Combine(pkg,"music",$"music{id:D6}")).FullName;
        var x=new XElement("MusicData",new XElement("name",new XElement("id",id),new XElement("str",title)),new XElement("cueName",new XElement("id",cue)),new XElement("movieName",new XElement("id",cue)));x.Save(Path.Combine(dir,"Music.xml"));
    }
    [Fact]public void OldLibraryAndUnloadedOptionReservePathsIdsTitlesAndLooseBanks(){
        var a=Path.Combine(Streaming,"A999");Song(a,18000,8001,"Already installed");var z=Path.Combine(Option,"A998");Song(z,18002,8111,"ＳＯＮＧ");
        var sound=Directory.CreateDirectory(Path.Combine(z,"SoundData")).FullName;File.WriteAllText(Path.Combine(sound,"music008003.awb"),"stub");
        var jacket=Directory.CreateDirectory(Path.Combine(z,"AssetBundleImages","jacket_s")).FullName;File.WriteAllText(Path.Combine(jacket,"ui_jacket_008004_s.ab"),"stub");
        var p=Plan();Assert.True(p.CanInstall);Assert.Equal("A997",p.OptName);Assert.Equal(new[]{18005,18006},p.Ids);Assert.Equal("Sinmai_Data/StreamingAssets",p.TargetRoot);Assert.Equal(Path.Combine(Streaming,"A997"),p.Destination);
        Assert.Throws<SplitConflict>(()=>Plan(Req with{SegmentTitles=["song","next"]}));
        Assert.Throws<SplitConflict>(()=>Plan(Req with{SegmentTitles=["No.1"," NO.1 "]}));
        Assert.Throws<SplitConflict>(()=>Plan(Req with{OptName="A998"}));
        Assert.Throws<SplitConflict>(()=>Plan(Req with{Ids=[18111,18888]}));
        Assert.Throws<InvalidDataException>(()=>Plan(Req with{OptName="../A012"}));
        Assert.Empty(Directory.GetDirectories(Streaming,".mcm-stage-*"));
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void InstallDoesNotRequireOptionOrFollowSegatoolsVfs(bool hasIni){
        if(hasIni)File.WriteAllText(Path.Combine(Root,"segatools.ini"),"[vfs]\noption=unrelated\n");
        var p=Plan();Assert.True(p.CanInstall);Assert.Equal(Path.Combine(Streaming,"A999"),p.Destination);
        using var zip=Pack(p);ChartSplitPublisher.Publish(p,zip,()=>{},default);
        Assert.True(Directory.Exists(p.Destination));Assert.False(Directory.Exists(Option));Assert.False(Directory.Exists(Path.Combine(Root,"unrelated")));
    }
    [Fact]public void SegatoolsAndLegacyOptionCannotSubstituteForMissingA000DataConfig(){
        File.Delete(Marker);Directory.CreateDirectory(Option);File.WriteAllText(Path.Combine(Root,"segatools.ini"),"[vfs]\noption=option\n");
        var p=Plan();Assert.False(p.CanInstall);
        using var zip=Pack(p);Assert.Throws<SplitConflict>(()=>ChartSplitPublisher.Publish(p,zip,()=>{},default));
        Assert.False(Directory.Exists(p.Destination));Assert.Empty(Directory.GetDirectories(Streaming,".mcm-stage-*"));Assert.Empty(Directory.EnumerateFileSystemEntries(Option));
    }
    [Fact]public void ExistingEmptyTargetCannotBeReplacedEvenAfterSuccessfulFinalCheck(){
        var p=Plan();using var zip=Pack(p);
        Assert.Throws<SplitConflict>(()=>ChartSplitPublisher.Publish(p,zip,()=>Directory.CreateDirectory(p.Destination),default));
        Assert.True(Directory.Exists(p.Destination));Assert.Empty(Directory.EnumerateFileSystemEntries(p.Destination));Assert.Empty(Directory.GetDirectories(Streaming,".mcm-stage-*"));
    }
    [Fact]public void FinalCatalogConflictRollsBackStageWithoutPublishing(){
        var p=Plan();using var zip=Pack(p);var held=Req with{OptName=p.OptName,Ids=p.Ids,SegmentTitles=p.SegmentTitles};
        Assert.Throws<SplitConflict>(()=>ChartSplitPublisher.Publish(p,zip,()=>{Song(Path.Combine(Option,"A010"),p.Ids[0],p.Ids[0]%10000,"Other");Plan(held);},default));
        Assert.False(Directory.Exists(p.Destination));Assert.Empty(Directory.GetDirectories(Streaming,".mcm-stage-*"));Assert.True(Directory.Exists(Path.Combine(Option,"A010")));
    }
    [Fact]public void PracticePackReusesOwnedDefinitionsAndDoesNotDependOnFirstPack(){
        var p=Plan();using(var zip=Pack(p)) ChartSplitPublisher.Publish(p,zip,()=>{},default);
        var q=Plan();Assert.NotEqual(p.Destination,q.Destination);Assert.Equal(p.GenreId,q.GenreId);Assert.Equal(p.VersionId,q.VersionId);using(var zip=Pack(q)) ChartSplitPublisher.Publish(q,zip,()=>{},default);
        foreach(var f in Directory.EnumerateFiles(p.Destination,"*",SearchOption.AllDirectories)){var twin=Path.Combine(q.Destination,Path.GetRelativePath(p.Destination,f));Assert.Equal(File.ReadAllBytes(f),File.ReadAllBytes(twin));}
        Directory.Delete(p.Destination,true);Assert.Equal(q.GenreId,Plan().GenreId);File.WriteAllText(Path.Combine(q.Destination,ChartSplitPractice.Marker),"unrelated");Assert.Throws<SplitConflict>(()=>Plan());
    }
    [Fact]public void CreatesOneStreamingSiblingAndPreservesExistingPackagesAndLegacyOption(){
        var a000=Path.GetDirectoryName(Marker)!;var a001=Directory.CreateDirectory(Path.Combine(Streaming,"A001")).FullName;
        var legacy=Directory.CreateDirectory(Path.Combine(Option,"A123")).FullName;
        foreach(var existing in new[]{a000,a001,legacy})File.WriteAllText(Path.Combine(existing,"sentinel.txt"),existing);
        var p=Plan();using var zip=Pack(p);ChartSplitPublisher.Publish(p,zip,()=>{},default);
        Assert.Equal(new[]{"A000","A001","A999"},Directory.EnumerateFileSystemEntries(Streaming).Select(Path.GetFileName).Order().ToArray());
        Assert.Equal(new[]{legacy},Directory.GetFileSystemEntries(Option));Assert.Equal(MarkerXml,File.ReadAllText(Marker));
        foreach(var existing in new[]{a000,a001,legacy}){Assert.Equal(existing,File.ReadAllText(Path.Combine(existing,"sentinel.txt")));Assert.Empty(Directory.GetDirectories(existing));}
        Assert.True(File.Exists(Path.Combine(Streaming,"A999","Common","Sprites","Tab","Title",ChartSplitPractice.Texture+".png")));
        Assert.Throws<SplitConflict>(()=>Plan(Req with{OptName=p.OptName}));
    }
}
