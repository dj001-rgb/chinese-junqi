using System.Text.Json.Serialization;

namespace JunqiGame.Core;

public sealed class SerializedBoardCell
{
    public int Col { get; set; }
    public int Row { get; set; }
    public Piece Piece { get; set; } = new();
}

public sealed class GameState
{
    [JsonIgnore]
    public Piece?[,] Board { get; set; } = new Piece?[Position.BoardCols, Position.BoardRows];

    /// <summary>
    /// 供 System.Text.Json 持久化棋盘非空格子使用。
    /// </summary>
    public List<SerializedBoardCell> BoardCells
    {
        get
        {
            var list = new List<SerializedBoardCell>();
            for (int c = 0; c < Position.BoardCols; c++)
            {
                for (int r = 0; r < Position.BoardRows; r++)
                {
                    Piece? p = Board[c, r];
                    if (p != null)
                    {
                        list.Add(new SerializedBoardCell { Col = c, Row = r, Piece = p });
                    }
                }
            }
            return list;
        }
        set
        {
            Board = new Piece?[Position.BoardCols, Position.BoardRows];
            if (value == null) return;
            foreach (var cell in value)
            {
                if (cell.Col >= 0 && cell.Col < Position.BoardCols &&
                    cell.Row >= 0 && cell.Row < Position.BoardRows)
                {
                    Board[cell.Col, cell.Row] = cell.Piece;
                }
            }
        }
    }

    public GameMode Mode { get; set; } = GameMode.Open;
    public bool IsDemoMode { get; set; }
    public AiDifficulty Difficulty { get; set; } = AiDifficulty.Major;
    public FormationPreset PlayerFormation { get; set; } = FormationPreset.Balanced;
    public GamePhase Phase { get; set; } = GamePhase.Playing;
    public Side CurrentTurn { get; set; } = Side.Player;
    public Side? Winner { get; set; }
    public string GameOverReason { get; set; } = string.Empty;

    public bool PlayerFlagRevealed { get; set; }
    public bool ComputerFlagRevealed { get; set; }
    public int NoCaptureSteps { get; set; }
    public int TurnCount { get; set; }

    public Position SavedCursor { get; set; } = new(2, 1);
    public List<MoveRecord> History { get; set; } = [];

    public GameState CloneForSearch()
    {
        var copy = new GameState
        {
            Mode = Mode,
            IsDemoMode = IsDemoMode,
            Difficulty = Difficulty,
            PlayerFormation = PlayerFormation,
            Phase = Phase,
            CurrentTurn = CurrentTurn,
            Winner = Winner,
            GameOverReason = GameOverReason,
            PlayerFlagRevealed = PlayerFlagRevealed,
            ComputerFlagRevealed = ComputerFlagRevealed,
            NoCaptureSteps = NoCaptureSteps,
            TurnCount = TurnCount,
            SavedCursor = SavedCursor
        };

        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                copy.Board[c, r] = Board[c, r]?.Clone();
            }
        }

        return copy;
    }

    public GameState CloneFull()
    {
        GameState copy = CloneForSearch();
        copy.History = [..History];
        return copy;
    }
}
