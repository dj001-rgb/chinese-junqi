namespace JunqiGame.Core;

public sealed class MoveRecord
{
    public int StepNumber { get; set; }
    public Side MovingSide { get; set; }
    public Position From { get; set; }
    public Position To { get; set; }
    public PieceType AttackerType { get; set; }
    public PieceType? DefenderType { get; set; }
    public CombatOutcome Outcome { get; set; }
    public bool IsRailMove { get; set; }
    public bool PlayerFlagJustRevealed { get; set; }
    public bool ComputerFlagJustRevealed { get; set; }
    public string Summary { get; set; } = string.Empty;

    public override string ToString() => Summary;
}
