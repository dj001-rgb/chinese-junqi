namespace JunqiGame.Core.Rules;

/// <summary>
/// 翻棋 / 先翻后战模式规则：未翻开棋子显示“未翻开棋子”；
/// 一旦翻开（或对局结束）则直接播报所属阵营与军衔名称。
/// </summary>
public sealed class FlipModeRule : IGameModeRule
{
    public GameMode Mode { get; }
    public string DisplayName => Mode.ToChineseName();
    public bool IsImplemented => true;
    public bool RevealPiecesInitially => false;

    public FlipModeRule(GameMode mode)
    {
        Mode = mode;
    }

    public string FormatPieceForPlayer(Piece piece, Position pos, GameState state)
    {
        if (!piece.IsFaceUp && state.Phase != GamePhase.GameOver)
            return "未翻开棋子";

        return $"{piece.Owner.ToSideLabel(state.IsDemoMode)}{piece.Type.ToChineseName()}";
    }
}
