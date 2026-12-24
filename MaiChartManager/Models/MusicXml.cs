using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;
using NMeCab.Specialized;

namespace MaiChartManager.Models;

public partial class MusicXml
{
    protected XmlDocument xmlDoc;
    public string FilePath { get; set; }
    [JsonIgnore] public string GamePath { get; }

    public MusicXml(string filePath, string gamePath)
    {
        FilePath = filePath;
        GamePath = gamePath;
        xmlDoc = new XmlDocument();
        xmlDoc.Load(filePath);
        Refresh();
    }

    private MusicXml(string filePath, string gamePath, XmlDocument document)
    {
        FilePath = filePath;
        GamePath = gamePath;
        xmlDoc = document;
        Refresh();
    }

    // 在同一模型上编辑原曲的副本，保留未改动的元数据和难度标识。
    internal MusicXml CopyForEdit(string filePath) => new(filePath, GamePath, (XmlDocument)xmlDoc.Clone());

    internal string DisplayBpmText => RootNode.SelectSingleNode("bpm")?.InnerText ?? "";

    internal void SetNameAndSortKey(string name, string sortKey)
    {
        SetNameReferences(name);
        SelectSingleNodeOrCreate(RootNode, "sortName").InnerText = sortKey;
    }

    internal void SetCategoryReferences(int genreId, int versionId, string genreName, string versionName)
    {
        SetReference("genreName", genreId, genreName);
        SetReference("AddVersion", versionId, versionName);
    }

    private void SetReference(string field, int id, string label)
    {
        Modified = true;
        SelectSingleNodeOrCreate(RootNode, field + "/id").InnerText = id.ToString();
        SelectSingleNodeOrCreate(RootNode, field + "/str").InnerText = label;
    }

    internal void ClearArtworkReferences()
    {
        Modified = true;
        SelectSingleNodeOrCreate(RootNode, "jacketFile").InnerText = "";
        SelectSingleNodeOrCreate(RootNode, "thumbnailName").InnerText = "";
    }

    public virtual void Refresh()
    {
        var notes = xmlDoc.SelectSingleNode("MusicData/notesData")?.ChildNodes;
        for (var i = 0; i < 6; i++)
        {
            Charts[i] = new Chart(notes[i], this);
        }

        foreach (var ext in jacketExtensions)
        {
            var path = Path.Combine(GamePath, "LocalAssets", $"{NonDxId:000000}.{ext}");
            if (File.Exists(path))
            {
                JacketPath = path;
                break;
            }
        }
    }

    public static MusicXml CreateNew(int dxId, string gamePath, string assetDir)
    {
        var id = dxId % 10000;
        // var isDx = dxId % 100000 >= 10000;
        // var isUtage = dxId >= 100000;
        var data = $"""
                    <?xml version="1.0" encoding="utf-8"?>
                    <MusicData xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
                      <dataName>music{dxId:000000}</dataName>
                      <netOpenName>
                        <id>230922</id>
                        <str>Net230922</str>
                      </netOpenName>
                      <releaseTagName>
                        <id>4001</id>
                        <str>Ver1.40.00</str>
                      </releaseTagName>
                      <disable>false</disable>
                      <name>
                        <id>{dxId}</id>
                        <str></str>
                      </name>
                      <rightsInfoName>
                        <id>0</id>
                        <str />
                      </rightsInfoName>
                      <sortName></sortName>
                      <artistName>
                        <id>{id}</id>
                        <str></str>
                      </artistName>
                      <genreName>
                        <id>101</id>
                        <str>POPSアニメ</str>
                      </genreName>
                      <bpm>0</bpm>
                      <version>22001</version>
                      <AddVersion>
                        <id>22</id>
                        <str>test</str>
                      </AddVersion>
                      <movieName>
                        <id>{id}</id>
                        <str></str>
                      </movieName>
                      <cueName>
                        <id>{id}</id>
                        <str></str>
                      </cueName>
                      <dresscode>false</dresscode>
                      <eventName>
                        <id>1</id>
                        <str>無期限常時解放</str>
                      </eventName>
                      <eventName2>
                        <id>0</id>
                        <str>解放なし</str>
                      </eventName2>
                      <subEventName>
                        <id>1</id>
                        <str>解放なし</str>
                      </subEventName>
                      <lockType>0</lockType>
                      <subLockType>0</subLockType>
                      <dotNetListView>true</dotNetListView>
                      <notesData>
                        <Notes>
                          <file>
                            <path>{dxId:000000}_00.ma2</path>
                          </file>
                          <level>0</level>
                          <levelDecimal>0</levelDecimal>
                          <notesDesigner>
                            <id>999</id>
                            <str/>
                          </notesDesigner>
                          <notesType>0</notesType>
                          <musicLevelID>0</musicLevelID>
                          <maxNotes>0</maxNotes>
                          <isEnable>false</isEnable>
                        </Notes>
                        <Notes>
                          <file>
                            <path>{dxId:000000}_01.ma2</path>
                          </file>
                    <level>0</level>
                    <levelDecimal>0</levelDecimal>
                    <notesDesigner>
                      <id>999</id>
                      <str/>
                    </notesDesigner>
                    <notesType>0</notesType>
                    <musicLevelID>0</musicLevelID>
                    <maxNotes>0</maxNotes>
                    <isEnable>false</isEnable>
                        </Notes>
                        <Notes>
                          <file>
                            <path>{dxId:000000}_02.ma2</path>
                          </file>
                    <level>0</level>
                    <levelDecimal>0</levelDecimal>
                    <notesDesigner>
                      <id>999</id>
                      <str/>
                    </notesDesigner>
                    <notesType>0</notesType>
                    <musicLevelID>0</musicLevelID>
                    <maxNotes>0</maxNotes>
                    <isEnable>false</isEnable>
                        </Notes>
                        <Notes>
                          <file>
                            <path>{dxId:000000}_03.ma2</path>
                          </file>
                    <level>0</level>
                    <levelDecimal>0</levelDecimal>
                    <notesDesigner>
                      <id>999</id>
                      <str/>
                    </notesDesigner>
                    <notesType>0</notesType>
                    <musicLevelID>0</musicLevelID>
                    <maxNotes>0</maxNotes>
                    <isEnable>false</isEnable>
                        </Notes>
                         <Notes>
                          <file>
                            <path>{dxId:000000}_04.ma2</path>
                          </file>
                    <level>0</level>
                    <levelDecimal>0</levelDecimal>
                    <notesDesigner>
                      <id>999</id>
                      <str/>
                    </notesDesigner>
                    <notesType>0</notesType>
                    <musicLevelID>0</musicLevelID>
                    <maxNotes>0</maxNotes>
                    <isEnable>false</isEnable>
                        </Notes>
                        <Notes>
                          <file>
                            <path>{dxId:000000}_05.ma2</path>
                          </file>
                    <level>0</level>
                    <levelDecimal>0</levelDecimal>
                    <notesDesigner>
                      <id>999</id>
                      <str/>
                    </notesDesigner>
                    <notesType>0</notesType>
                    <musicLevelID>0</musicLevelID>
                    <maxNotes>0</maxNotes>
                    <isEnable>false</isEnable>
                        </Notes>
                     </notesData>
                      <utageKanjiName />
                      <comment />
                      <utagePlayStyle>0</utagePlayStyle>
                      <jacketFile />
                      <thumbnailName />
                      <rightFile />
                      <priority>0</priority>
                    </MusicData>
                    """;
        var path = Path.Combine(gamePath, "Sinmai_Data", "StreamingAssets", assetDir, "music", $"music{dxId:000000}");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "Music.xml"), data);
        return new MusicXml(Path.Combine(path, "Music.xml"), gamePath);
    }

    protected XmlNode RootNode => xmlDoc.SelectSingleNode("/MusicData");

    public int Id
    {
        get => int.Parse(RootNode.SelectSingleNode("name/id")?.InnerText);
        set
        {
            var nonDxId = value % 10000;
            Modified = true;
            RootNode.SelectSingleNode("name/id").InnerText = value.ToString();
            RootNode.SelectSingleNode("movieName/id").InnerText = nonDxId.ToString();
            RootNode.SelectSingleNode("cueName/id").InnerText = nonDxId.ToString();
            RootNode.SelectSingleNode("dataName").InnerText = $"music{value:000000}";
        }
    }

    public int NonDxId => Id % 10000;

    public bool Modified { get; protected set; }

    // netOpenName 和 releaseTagName 游戏里看起来没有用到

    public string Name
    {
        get => RootNode.SelectSingleNode("name/str")?.InnerText;
        set
        {
            SetNameReferences(value);
            SortName = value;
        }
    }

    private void SetNameReferences(string value)
    {
        Modified = true;
        RootNode.SelectSingleNode("name/str").InnerText = value;
        RootNode.SelectSingleNode("movieName/str").InnerText = value;
        RootNode.SelectSingleNode("cueName/str").InnerText = value;
    }

    public string SortName
    {
        get => RootNode.SelectSingleNode("sortName")?.InnerText ?? "";
        set
        {
            Modified = true;
            RootNode.SelectSingleNode("sortName").InnerText = ConvertSortName(value);
        }
    }

    [GeneratedRegex(@"^\[.*?\]")]
    private static partial Regex UtageKanjiRegex();

    // sortname只应包含数字、大写英文、片假名
    private string ConvertSortName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var result = new StringBuilder();

        var cleanedName = UtageKanjiRegex().Replace(name, "");

        try
        {
            using var tagger = MeCabIpaDicTagger.Create();
            var nodes = tagger.Parse(cleanedName);

            foreach (var node in nodes)
            {
                var surface = node.Surface;

                if (!string.IsNullOrEmpty(surface))
                {
                    var katakanaReading = node.Reading;

                    // 检查是否包含汉字
                    bool hasKanji = surface.Any(c => c >= 0x4E00 && c <= 0x9FFF);

                    if (hasKanji && !string.IsNullOrEmpty(katakanaReading))
                    {
                        // 如果有汉字且有读音，使用读音
                        result.Append(katakanaReading);
                    }
                    else
                    {
                        // 否则逐字符处理
                        foreach (char c in surface)
                        {
                            // 数字直接保留
                            if (char.IsDigit(c))
                            {
                                result.Append(c);
                            }
                            // 英文字母转大写
                            else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                            {
                                result.Append(char.ToUpper(c));
                            }
                            // 平假名转片假名
                            else if (c >= 0x3041 && c <= 0x3096)
                            {
                                result.Append((char)(c + 0x60));
                            }
                            // 片假名保持
                            else if (c >= 0x30A0 && c <= 0x30FF)
                            {
                                result.Append(c);
                            }
                            // 其他字符（符号、空格等）忽略
                        }
                    }
                }
            }
        }
        catch (Exception)
        {
            // 如果 MeCab 解析失败，退化到简单的字符转换
            foreach (char c in cleanedName)
            {
                if (char.IsDigit(c))
                {
                    result.Append(c);
                }
                else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                {
                    result.Append(char.ToUpper(c));
                }
                else if (c >= 0x3041 && c <= 0x3096)
                {
                    result.Append((char)(c + 0x60));
                }
                else if (c >= 0x30A0 && c <= 0x30FF)
                {
                    result.Append(c);
                }
            }
        }

        return result.ToString();
    }

    public int GenreId
    {
        get => int.TryParse(RootNode.SelectSingleNode("genreName/id")?.InnerText ?? "0", out var result) ? result : 0;
        set
        {
            Modified = true;
            RootNode.SelectSingleNode("genreName/id").InnerText = value.ToString();
            RootNode.SelectSingleNode("genreName/str").InnerText = "";
        }
    }

    public int AddVersionId
    {
        get => int.TryParse(RootNode.SelectSingleNode("AddVersion/id")?.InnerText ?? "0", out var result) ? result : 0;
        set
        {
            Modified = true;
            RootNode.SelectSingleNode("AddVersion/id").InnerText = value.ToString();
            RootNode.SelectSingleNode("AddVersion/str").InnerText = "";
        }
    }

    public string Artist
    {
        get => RootNode.SelectSingleNode("artistName/str")?.InnerText;
        set
        {
            Modified = true;
            RootNode.SelectSingleNode("artistName/str").InnerText = value;
            RootNode.SelectSingleNode("artistName/id").InnerText = "999";
        }
    }

    private const string utageKanjiNode = "utageKanjiName";

    public string UtageKanji
    {
        get => RootNode.SelectSingleNode(utageKanjiNode)?.InnerText;
        set
        {
            Modified = true;
            SelectSingleNodeOrCreate(RootNode, utageKanjiNode).InnerText = value;
        }
    }

    private const string commentNode = "comment";

    public string Comment
    {
        get => RootNode.SelectSingleNode(commentNode)?.InnerText;
        set
        {
            Modified = true;
            SelectSingleNodeOrCreate(RootNode, commentNode).InnerText = value;
        }
    }

    private const string utagePlayStyleNode = "utagePlayStyle";

    public int UtagePlayStyle
    {
        get => int.TryParse(RootNode.SelectSingleNode(utagePlayStyleNode)?.InnerText ?? "0", out var result) ? result : 0;
        set
        {
            Modified = true;
            SelectSingleNodeOrCreate(RootNode, utagePlayStyleNode).InnerText = value.ToString();
        }
    }

    public int Version
    {
        get => int.TryParse(RootNode.SelectSingleNode("version")?.InnerText ?? "0", out var result) ? result : 0;
        set
        {
            Modified = true;
            RootNode.SelectSingleNode("version").InnerText = value.ToString();
        }
    }

    public float Bpm
    {
        get => float.TryParse(RootNode.SelectSingleNode("bpm")?.InnerText ?? "0", out var result) ? result : 0;
        set
        {
            Modified = true;
            RootNode.SelectSingleNode("bpm").InnerText = ((int)value).ToString();
        }
    }

    public int SubLockType
    {
        get => int.TryParse(RootNode.SelectSingleNode("subLockType")?.InnerText ?? "0", out var result) ? result : 0;
        set
        {
            Modified = true;
            RootNode.SelectSingleNode("subLockType").InnerText = (value).ToString();
        }
    }

    public bool Disable
    {
        get => bool.TryParse(RootNode.SelectSingleNode("disable")?.InnerText ?? "false", out var result) && result;
        set
        {
            Modified = true;
            RootNode.SelectSingleNode("disable").InnerText = value ? "true" : "false";
        }
    }

    public bool LongMusic
    {
        get => RootNode.SelectSingleNode("longMusic")?.InnerText == "1";
        set
        {
            Modified = true;
            var node = RootNode.SelectSingleNode("longMusic");
            if (node == null)
            {
                node = RootNode.OwnerDocument.CreateElement("longMusic");
                RootNode.AppendChild(node);
            }
            node.InnerText = value ? "1" : "0";
        }
    }
    
    // 以下是游戏本体不会使用、而是由MCM使用的扩展字段，统一放到"X-MCM"下。
    
    public string ShiftMethod
    {
        get => RootNode.SelectSingleNode("X-MCM/shiftMethod")?.InnerText;
        set
        {
            Modified = true;
            SelectSingleNodeOrCreate(RootNode, "X-MCM/shiftMethod").InnerText = value;
        }
    }

    /// <summary>
    /// 切到宴会场之前的乐曲 ID。宴会场 ID 是「序号 * 10000 + 原曲后四位」，不含 STD/DX 信息，
    /// 所以切回普通流派时只靠 ID 无法还原成原来那一条，这里记下来供还原用。
    /// 置 null 会删掉这个节点。
    /// </summary>
    public int? UtageBaseId
    {
        get => int.TryParse(RootNode.SelectSingleNode("X-MCM/utageBaseId")?.InnerText, out var result) ? result : null;
        set
        {
            Modified = true;
            if (value is null)
            {
                var node = RootNode.SelectSingleNode("X-MCM/utageBaseId");
                node?.ParentNode?.RemoveChild(node);
                return;
            }

            SelectSingleNodeOrCreate(RootNode, "X-MCM/utageBaseId").InnerText = value.Value.ToString();
        }
    }

    public class Chart
    {
        private readonly XmlNode _node;
        private readonly MusicXml _parent;

        public Chart(XmlNode node, MusicXml parent)
        {
            _node = node;
            _parent = parent;

            var musicDir = System.IO.Path.GetDirectoryName(_parent.FilePath);
            var baseFileExists = File.Exists(System.IO.Path.Combine(musicDir, Path));
            var leftFileExists = File.Exists(System.IO.Path.Combine(musicDir, Path.Replace(".ma2", "_L.ma2")));
            var rightFileExists = File.Exists(System.IO.Path.Combine(musicDir, Path.Replace(".ma2", "_R.ma2")));
            if (_parent.UtagePlayStyle == 1 ? !leftFileExists || !rightFileExists : !baseFileExists)
            {
                Problems.Add(Locale.ChartFileNotFound);
            }
        }

        public string Path
        {
            get => _node.SelectSingleNode("file/path")?.InnerText;
            set
            {
                _parent.Modified = true;
                _node.SelectSingleNode("file/path").InnerText = value;
            }
        }

        public int Level
        {
            get => int.TryParse(_node.SelectSingleNode("level")?.InnerText ?? "0", out var result) ? result : 0;
            set
            {
                _parent.Modified = true;
                _node.SelectSingleNode("level").InnerText = value.ToString();
            }
        }

        public int LevelDecimal
        {
            get => int.TryParse(_node.SelectSingleNode("levelDecimal")?.InnerText ?? "0", out var result) ? result : 0;
            set
            {
                _parent.Modified = true;
                _node.SelectSingleNode("levelDecimal").InnerText = value.ToString();
            }
        }

        public int LevelId
        {
            get => int.TryParse(_node.SelectSingleNode("musicLevelID")?.InnerText ?? "0", out var result) ? result : 0;
            set
            {
                _parent.Modified = true;
                _node.SelectSingleNode("musicLevelID").InnerText = value.ToString();
            }
        }

        public int MaxNotes
        {
            get => int.TryParse(_node.SelectSingleNode("maxNotes")?.InnerText ?? "0", out var result) ? result : 0;
            set
            {
                _parent.Modified = true;
                _node.SelectSingleNode("maxNotes").InnerText = value.ToString();
            }
        }

        public bool Enable
        {
            get => bool.TryParse(_node.SelectSingleNode("isEnable")?.InnerText ?? "false", out var result) && result;
            set
            {
                _parent.Modified = true;
                _node.SelectSingleNode("isEnable").InnerText = value ? "true" : "false";
            }
        }

        public string Designer
        {
            get => _node.SelectSingleNode("notesDesigner/str")?.InnerText;
            set
            {
                _parent.Modified = true;
                _node.SelectSingleNode("notesDesigner/str").InnerText = value;
                _node.SelectSingleNode("notesDesigner/id").InnerText = "999";
            }
        }

        public List<string> Problems { get; private set; } = [];
    }

    public Chart[] Charts { get; } = new Chart[6];

    public static readonly string[] jacketExtensions = ["jpg", "png", "jpeg"];

    [JsonIgnore] public string? JacketPath { get; set; }

    public bool HasJacket => JacketPath is not null;

    public void Save()
    {
        Modified = false;
        xmlDoc.Save(FilePath);
    }

    private XmlNode SelectSingleNodeOrCreate(XmlNode parent, string xpath)
    {
        var node = parent.SelectSingleNode(xpath);
        if (node is not null) return node;
        // 由于xmlDoc.CreateNode不支持xpath，因此当xpath有多层时，必须对每一层依次分别创建
        foreach (var s in xpath.Split('/'))
        {
            node = parent.SelectSingleNode(s);
            if (node is null)
            {
                node = xmlDoc.CreateNode(XmlNodeType.Element, s, null);
                parent.AppendChild(node);
            }
            parent = node; // 继续下一层的处理
        }
        return node;
    }
}
