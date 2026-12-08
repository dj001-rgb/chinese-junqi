namespace JunqiGame.Core.Rules;

/// <summary>
/// 暗棋模式规则：己方棋子透明可见；敌方棋子未亮明时统一称作“敌方暗棋”；
/// 司令阵亡后亮明敌方军旗；终局后公开全盘暗棋便于复盘。
/// </summary>
public sealed class DarkModeRule : IGameModeRule
{
    public GameMode Mode => GameMode.Dark;
    public string DisplayName => "暗棋模式";
    public bool IsImplemented => true;
    public bool RevealPiecesInitially => false;

    public string FormatPieceForPlayer(Piece piece, Position pos, GameState state)
    {
        if (state.Phase == GamePhase.GameOver || state.IsDemoMode)
            return $"{piece.Owner.ToSideLabel(state.IsDemoMode)}{piece.Type.ToChineseName()}";

        if (piece.Owner == Side.Player || piece.IsRevealedToOpponent)
            return $"{piece.Owner.ToSideLabel()}{piece.Type.ToChineseName()}";

        if (piece.Type == PieceType.Flag && state.ComputerFlagRevealed)
            return "敌方军旗（已亮明）";

        return "敌方暗棋";
    }
}
