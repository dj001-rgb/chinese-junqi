namespace JunqiGame.Core.Rules;

public sealed class OpenModeRule : IGameModeRule
{
    public GameMode Mode => GameMode.Open;
    public string DisplayName => "明棋模式";
    public bool IsImplemented => true;
    public bool RevealPiecesInitially => true;

    public string FormatPieceForPlayer(Piece piece, Position pos, GameState state)
    {
        return $"{piece.Owner.ToSideLabel(state.IsDemoMode)}{piece.Type.ToChineseName()}";
    }
}
