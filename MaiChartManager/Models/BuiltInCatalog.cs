namespace MaiChartManager.Models;

public record BuiltInGenreEntry(
    int Id,
    string GenreName,
    string GenreNameTwoLine,
    int ColorR,
    int ColorG,
    int ColorB,
    string FileName
);

public record BuiltInVersionEntry(
    int Id,
    string GenreName,
    string GenreNameTwoLine,
    int Version,
    int ColorR,
    int ColorG,
    int ColorB,
    string FileName
);

/// <summary>
/// 独立转谱模式下未关联游戏目录时使用的内置官方分类、版本与默认版本号，
/// 数据提取自 SDEZ 1.70 (MAGiCAL) A000。
/// 游戏识别分类/版本时按 genreName 精确匹配，因此保留原始全角符号与换行符。
/// </summary>
public static class BuiltInCatalog
{
    public const int DefaultStandaloneGameVersion = 70;

    /// <summary>
    /// 官方 7 个常规乐曲分类（id 101–107），不含系统虚拟分类。
    /// </summary>
    public static IReadOnlyList<BuiltInGenreEntry> Genres { get; } =
    [
        new(101, "POPS＆アニメ", "POPS＆アニメ", 255, 151, 42, "UI_CMN_TabTitle_PopsAnime"),
        new(102, "niconico＆ボーカロイド", "niconico＆\nボーカロイド", 0, 218, 203, "UI_CMN_TabTitle_Niconico"),
        new(103, "東方Project", "東方Project", 177, 91, 244, "UI_CMN_TabTitle_Toho"),
        new(104, "ゲーム＆バラエティ", "ゲーム＆\nバラエティ", 66, 222, 106, "UI_CMN_TabTitle_Variety"),
        new(105, "maimai", "maimai", 247, 73, 73, "UI_CMN_TabTitle_Original"),
        new(106, "オンゲキ＆CHUNITHM", "オンゲキ＆\nCHUNITHM", 53, 133, 254, "UI_CMN_TabTitle_Chugeki"),
        new(107, "宴会場", "宴会場", 228, 52, 180, "UI_CMN_TabTitle_Utage"),
    ];

    /// <summary>
    /// 官方全部 28 个版本目录（id 0–27，maimai ～ MAGiCAL）。
    /// </summary>
    public static IReadOnlyList<BuiltInVersionEntry> Versions { get; } =
    [
        new(0, "maimai", "maimai", 10000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver100"),
        new(1, "maimai PLUS", "maimai\nPLUS", 11000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver110"),
        new(2, "GreeN", "GreeN", 12000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver120"),
        new(3, "GreeN PLUS", "GreeN\nPLUS", 13000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver130"),
        new(4, "ORANGE", "ORANGE", 14000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver140"),
        new(5, "ORANGE PLUS", "ORANGE\nPLUS", 15000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver150"),
        new(6, "PiNK", "PiNK", 16000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver160"),
        new(7, "PiNK PLUS", "PiNK\nPLUS", 17000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver170"),
        new(8, "MURASAKi", "MURASAKi", 18000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver180"),
        new(9, "MURASAKi PLUS", "MURASAKi\nPLUS", 18500, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver185"),
        new(10, "MiLK", "MiLK", 19000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver190"),
        new(11, "MiLK PLUS", "MiLK\nPLUS", 19500, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver195"),
        new(12, "FiNALE", "FiNALE", 19900, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver199"),
        new(13, "でらっくす", "でらっくす", 20000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver200"),
        new(14, "でらっくす PLUS", "でらっくす\nPLUS", 20500, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver210"),
        new(15, "Splash", "Splash", 21000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver214"),
        new(16, "Splash PLUS", "Splash\nPLUS", 21500, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver215"),
        new(17, "UNiVERSE", "UNiVERSE", 22000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver220"),
        new(18, "UNiVERSE PLUS", "UNiVERSE\nPLUS", 22500, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver225"),
        new(19, "FESTiVAL", "FESTiVAL", 23000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver230"),
        new(20, "FESTiVAL PLUS", "FESTiVAL\nPLUS", 23500, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver235"),
        new(21, "BUDDiES", "BUDDiES", 24000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver240"),
        new(22, "BUDDiES PLUS", "BUDDiES\nPLUS", 24500, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver245"),
        new(23, "PRiSM", "PRiSM", 25000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver250"),
        new(24, "PRiSM PLUS", "PRiSM\nPLUS", 25500, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver255"),
        new(25, "CiRCLE", "CiRCLE", 26000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver260"),
        new(26, "CiRCLE PLUS", "CiRCLE\nPLUS", 26500, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver265"),
        new(27, "MAGiCAL", "MAGiCAL", 27000, 110, 217, 67, "UI_CMN_TabTitle_MaimaiTitle_Ver270"),
    ];
}
