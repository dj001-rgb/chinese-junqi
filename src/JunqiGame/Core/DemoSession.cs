using JunqiGame.Ai;

namespace JunqiGame.Core;

public sealed class DemoStepEntry
{
    public GameState StateSnapshot { get; init; } = new();
    public string StepSummary { get; init; } = string.Empty;
    public string SpeechReport { get; init; } = string.Empty;
    public string SoundKey { get; init; } = "move_normal";
    public bool FlagRevealedEvent { get; init; }
    public bool AllPiecesFlippedTransition { get; init; }
    public bool GameEnded { get; init; }
    public Side? Winner { get; init; }
}

/// <summary>
/// 电脑对决（推演演示模式）时间线控制器：
/// 按步保存开局至当前推演最远端的所有快照，支持 Home 上一步回退、End 下一步推进或即时重放。
/// </summary>
public sealed class DemoSession
{
    private readonly List<DemoStepEntry> _entries = [];

    private DemoSession()
    {
    }

    public int CurrentIndex { get; private set; }
    public int TotalComputedSteps => _entries.Count - 1;
    public DemoStepEntry CurrentEntry => _entries[CurrentIndex];
    public GameState CurrentState => _entries[CurrentIndex].StateSnapshot;
    public bool CanStepBackward => CurrentIndex > 0;
    public bool HasComputedNext => CurrentIndex < _entries.Count - 1;
    public bool IsAtGameOverFrontier => !HasComputedNext && CurrentState.Phase == GamePhase.GameOver;
    public IReadOnlyList<DemoStepEntry> Entries => _entries;

    public static DemoSession StartNew(
        GameMode mode,
        AiDifficulty difficulty,
        FormationPreset formation,
        Dictionary<string, PieceType>? customPlayerLayout = null,
        Random? rng = null)
    {
        GameState initialState = GameEngine.CreateNewGame(
            mode,
            difficulty,
            formation,
            customPlayerLayout,
            rng,
            isDemoMode: true);

        var session = new DemoSession();
        session._entries.Add(new DemoStepEntry
        {
            StateSnapshot = initialState,
            StepSummary = "第0步：开局局面",
            SpeechReport = "开局第 0 步",
            SoundKey = "game_start"
        });
        session.CurrentIndex = 0;
        return session;
    }

    public bool TryStepBackward(out DemoStepEntry entry)
    {
        if (CurrentIndex <= 0)
        {
            entry = CurrentEntry;
            return false;
        }

        CurrentIndex--;
        entry = CurrentEntry;
        return true;
    }

    public bool TryStepForwardExisting(out DemoStepEntry entry)
    {
        if (CurrentIndex >= _entries.Count - 1)
        {
            entry = CurrentEntry;
            return false;
        }

        CurrentIndex++;
        entry = CurrentEntry;
        return true;
    }

    public bool TryJumpToStep(int index, out DemoStepEntry entry)
    {
        if (index < 0 || index >= _entries.Count)
        {
            entry = CurrentEntry;
            return false;
        }

        CurrentIndex = index;
        entry = CurrentEntry;
        return true;
    }

    public void UpdateDifficulty(AiDifficulty difficulty)
    {
        CurrentState.Difficulty = difficulty;
        _entries[^1].StateSnapshot.Difficulty = difficulty;
    }

    public static DemoStepEntry? ComputeNextStepFrom(GameState baseState, AiPlayer ai)
    {
        GameState nextState = baseState.CloneFull();
        if (nextState.Phase is not (GamePhase.Playing or GamePhase.FlippingAll))
            return null;

        Side actingSide = nextState.CurrentTurn;
        AiTurnDecision? decision = ai.ChooseTurnAction(nextState, nextState.Difficulty, actingSide);
        if (!decision.HasValue)
        {
            Side winner = actingSide.Opponent();
            nextState.Phase = GamePhase.GameOver;
            nextState.Winner = winner;
            nextState.GameOverReason = $"{actingSide.ToSideLabel(true)}已无子可走，{winner.ToSideLabel(true)}获得胜利！";

            return new DemoStepEntry
            {
                StateSnapshot = nextState,
                StepSummary = $"第{nextState.History.Count}步（终局）：{nextState.GameOverReason}",
                SpeechReport = nextState.GameOverReason,
                SoundKey = winner == Side.Player ? "game_victory" : "game_defeat",
                GameEnded = true,
                Winner = winner
            };
        }

        bool ok = decision.Value.IsFlip
            ? GameEngine.TryFlipPiece(nextState, decision.Value.FlipPos, out MoveExecutionResult res)
            : GameEngine.TryExecuteMove(nextState, decision.Value.Move.From, decision.Value.Move.To, out res);

        if (!ok)
            return null;

        int stepNum = res.Record?.StepNumber ?? nextState.History.Count;
        string summary = res.Record?.Summary ?? $"第{stepNum}步：{res.SpeechReport}";
        return new DemoStepEntry
        {
            StateSnapshot = nextState,
            StepSummary = summary,
            SpeechReport = $"第{stepNum}步，{res.SpeechReport}",
            SoundKey = res.SoundKey,
            FlagRevealedEvent = res.FlagRevealedEvent,
            AllPiecesFlippedTransition = res.AllPiecesFlippedTransition,
            GameEnded = res.GameEnded,
            Winner = res.Winner
        };
    }

    public void AppendAndAdvance(DemoStepEntry entry)
    {
        _entries.Add(entry);
        CurrentIndex = _entries.Count - 1;
    }

    public bool TryApplyOneClickFlipAll(out DemoStepEntry entry, out string message)
    {
        if (CurrentState.Phase != GamePhase.FlippingAll)
        {
            entry = CurrentEntry;
            message = "当前不在先翻后战的翻棋阶段";
            return false;
        }

        GameState nextState = CurrentState.CloneFull();
        if (!GameEngine.TryFlipAllRemainingAndStart(nextState, out message))
        {
            entry = CurrentEntry;
            return false;
        }

        if (CurrentIndex < _entries.Count - 1)
        {
            _entries.RemoveRange(CurrentIndex + 1, _entries.Count - 1 - CurrentIndex);
        }

        entry = new DemoStepEntry
        {
            StateSnapshot = nextState,
            StepSummary = nextState.History[^1].Summary,
            SpeechReport = message,
            SoundKey = "game_start",
            AllPiecesFlippedTransition = true
        };
        _entries.Add(entry);
        CurrentIndex = _entries.Count - 1;
        return true;
    }
}
