namespace JunqiGame.Core;

public enum Side
{
    Player = 0,
    Computer = 1
}

public enum PieceType
{
    Flag = 0,          // 军旗
    Sapper = 1,        // 工兵
    Lieutenant = 2,    // 排长
    Captain = 3,       // 连长
    Major = 4,         // 营长
    Colonel = 5,       // 团长
    Brigadier = 6,     // 旅长
    MajorGeneral = 7,  // 师长
    General = 8,       // 军长
    Commander = 9,     // 司令
    Bomb = 10,         // 炸弹
    Mine = 11          // 地雷
}

public enum TerrainType
{
    Station = 0,       // 普通兵站
    Rail = 1,          // 铁路
    Camp = 2,          // 行营
    Headquarters = 3   // 大本营
}

public enum GameMode
{
    Open = 0,            // 明棋模式
    Dark = 1,            // 暗棋模式
    Flip = 2,            // 翻棋模式（边翻边走）
    FlipAllThenPlay = 3  // 先翻后战模式（全翻完再开战）
}

public enum AiDifficulty
{
    Sapper = 0,        // 第1关：工兵
    Lieutenant = 1,    // 第2关：排长
    Captain = 2,       // 第3关：连长
    Major = 3,         // 第4关：营长（默认）
    Colonel = 4,       // 第5关：团长
    Brigadier = 5,     // 第6关：旅长
    MajorGeneral = 6,  // 第7关：师长
    General = 7,       // 第8关：军长
    Commander = 8      // 第9关：司令
}

public enum FormationPreset
{
    Balanced = 0,         // 经典均衡阵
    TriangleDefense = 1,  // 铁桶三角雷阵
    TwinWingBlitz = 2,    // 双翼闪电阵
    CustomManual = 3      // 自己手动布阵
}

public enum GamePhase
{
    Deploying = 0,     // 手动布阵调整阶段
    Playing = 1,       // 对战进行中
    GameOver = 2,      // 对局结束
    NotStarted = 3,    // 启动待机（尚未开局）
    FlippingAll = 4    // 先翻后战模式的轮流翻棋阶段
}

public enum CombatOutcome
{
    MovedEmpty = 0,        // 移动至空位
    AttackerWon = 1,       // 进攻方吃掉防守方
    DefenderWon = 2,       // 进攻方撞大棋阵亡
    MutualDestruction = 3, // 同归于尽
    MineDefused = 4,       // 工兵挖掉地雷
    HitMineDied = 5,       // 非工兵/炸弹撞地雷阵亡（持久雷保留）
    FlagCaptured = 6,      // 夺取军旗获胜
    PieceFlipped = 7       // 翻开未翻棋子
}

public static class EnumExtensions
{
    public static Side Opponent(this Side side) =>
        side == Side.Player ? Side.Computer : Side.Player;

    public static string ToSideLabel(this Side side, bool isDemoMode = false) => isDemoMode
        ? (side == Side.Player ? "蓝方" : "红方")
        : (side == Side.Player ? "己方" : "敌方");

    public static string ToActorLabel(this Side side, bool isDemoMode = false) => isDemoMode
        ? (side == Side.Player ? "蓝方" : "红方")
        : (side == Side.Player ? "己方" : "电脑");

    public static string ToChineseName(this PieceType type) => type switch
    {
        PieceType.Flag => "军旗",
        PieceType.Sapper => "工兵",
        PieceType.Lieutenant => "排长",
        PieceType.Captain => "连长",
        PieceType.Major => "营长",
        PieceType.Colonel => "团长",
        PieceType.Brigadier => "旅长",
        PieceType.MajorGeneral => "师长",
        PieceType.General => "军长",
        PieceType.Commander => "司令",
        PieceType.Bomb => "炸弹",
        PieceType.Mine => "地雷",
        _ => "未知"
    };

    public static string ToShortCode(this PieceType type) => type switch
    {
        PieceType.Flag => "旗",
        PieceType.Sapper => "兵",
        PieceType.Lieutenant => "排",
        PieceType.Captain => "连",
        PieceType.Major => "营",
        PieceType.Colonel => "团",
        PieceType.Brigadier => "旅",
        PieceType.MajorGeneral => "师",
        PieceType.General => "军",
        PieceType.Commander => "司",
        PieceType.Bomb => "炸",
        PieceType.Mine => "雷",
        _ => "?"
    };

    public static bool CanEverMove(this PieceType type) =>
        type != PieceType.Flag && type != PieceType.Mine;

    public static int GetBaseValue(this PieceType type) => type switch
    {
        PieceType.Flag => 100000,
        PieceType.Commander => 1000,
        PieceType.General => 800,
        PieceType.MajorGeneral => 600,
        PieceType.Brigadier => 420,
        PieceType.Colonel => 290,
        PieceType.Major => 200,
        PieceType.Captain => 130,
        PieceType.Lieutenant => 85,
        PieceType.Sapper => 260, // 工兵具备排雷与铁路拐弯战略价值
        PieceType.Bomb => 520,
        PieceType.Mine => 220,
        _ => 0
    };

    public static string ToChineseName(this TerrainType terrain) => terrain switch
    {
        TerrainType.Station => "兵站",
        TerrainType.Rail => "铁路",
        TerrainType.Camp => "行营",
        TerrainType.Headquarters => "大本营",
        _ => "未知"
    };

    public static string ToChineseName(this AiDifficulty difficulty) => difficulty switch
    {
        AiDifficulty.Sapper => "工兵",
        AiDifficulty.Lieutenant => "排长",
        AiDifficulty.Captain => "连长",
        AiDifficulty.Major => "营长",
        AiDifficulty.Colonel => "团长",
        AiDifficulty.Brigadier => "旅长",
        AiDifficulty.MajorGeneral => "师长",
        AiDifficulty.General => "军长",
        AiDifficulty.Commander => "司令",
        _ => "营长"
    };

    public static string ToLevelDisplayText(this AiDifficulty difficulty) =>
        $"第 {(int)difficulty + 1} 关：{difficulty.ToChineseName()}";

    public static string ToChineseName(this FormationPreset preset) => preset switch
    {
        FormationPreset.Balanced => "经典均衡阵",
        FormationPreset.TriangleDefense => "铁桶三角雷阵",
        FormationPreset.TwinWingBlitz => "双翼闪电阵",
        FormationPreset.CustomManual => "自己手动布阵",
        _ => "经典均衡阵"
    };

    public static bool IsFlipStyle(this GameMode mode) =>
        mode is GameMode.Flip or GameMode.FlipAllThenPlay;

    public static string ToChineseName(this GameMode mode) => mode switch
    {
        GameMode.Open => "明棋模式",
        GameMode.Dark => "暗棋模式",
        GameMode.Flip => "翻棋模式",
        GameMode.FlipAllThenPlay => "先翻后战模式",
        _ => "明棋模式"
    };
}
