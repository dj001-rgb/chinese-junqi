namespace JunqiGame.Core.Rules;

/// <summary>
/// 军棋玩法模式策略接口：用于统一明棋、暗棋、翻棋的显隐规则与扩展点。
/// </summary>
public interface IGameModeRule
{
    GameMode Mode { get; }
    string DisplayName { get; }
    bool IsImplemented { get; }
    bool RevealPiecesInitially { get; }
    string FormatPieceForPlayer(Piece piece, Position pos, GameState state);
}
