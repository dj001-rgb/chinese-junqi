namespace JunqiGame.Core;

public sealed class Piece
{
    public PieceType Type { get; set; }
    public Side Owner { get; set; }

    /// <summary>
    /// 供暗棋/翻棋模式区分该棋子当前是否已向对家亮明身份。
    /// </summary>
    public bool IsRevealedToOpponent { get; set; } = true;

    /// <summary>
    /// 供翻棋/先翻后战模式记录该棋子是否已翻开。
    /// </summary>
    public bool IsFaceUp { get; set; } = true;

    /// <summary>
    /// 供暗棋 AI 信念推理使用：是否移动过（移动过则绝不是地雷或军旗）。
    /// </summary>
    public bool HasMoved { get; set; }

    /// <summary>
    /// 供暗棋 AI 信念推理使用：是否曾沿铁路拐弯（若是则必定为工兵）。
    /// </summary>
    public bool UsedSapperRailTurn { get; set; }

    /// <summary>
    /// 供暗棋 AI 信念推理使用：战斗中曾暴露出的最低军衔下界（0 表示未暴露）。
    /// </summary>
    public int MinKnownRank { get; set; }

    public Piece() { }

    public Piece(
        PieceType type,
        Side owner,
        bool isRevealedToOpponent = true,
        bool isFaceUp = true,
        bool hasMoved = false,
        bool usedSapperRailTurn = false,
        int minKnownRank = 0)
    {
        Type = type;
        Owner = owner;
        IsRevealedToOpponent = isRevealedToOpponent;
        IsFaceUp = isFaceUp;
        HasMoved = hasMoved;
        UsedSapperRailTurn = usedSapperRailTurn;
        MinKnownRank = minKnownRank;
    }

    public Piece Clone() => new(Type, Owner, IsRevealedToOpponent, IsFaceUp, HasMoved, UsedSapperRailTurn, MinKnownRank);
}
