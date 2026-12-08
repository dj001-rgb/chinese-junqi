using JunqiGame.Core.Rules;

namespace JunqiGame.Core;

public readonly record struct LegalMove(Position From, Position To, bool IsRailMove);

public sealed class MoveExecutionResult
{
    public bool Success { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public MoveRecord? Record { get; init; }
    public bool GameEnded { get; init; }
    public Side? Winner { get; init; }
    public string SpeechReport { get; init; } = string.Empty;
    public string SoundKey { get; init; } = "move_normal";
    public bool EnteredCamp { get; init; }
    public bool FlagRevealedEvent { get; init; }
    public bool AllPiecesFlippedTransition { get; init; }
    public int RemainingUnflippedCount { get; init; }
}

public static class GameEngine
{
    private static readonly IReadOnlyDictionary<GameMode, IGameModeRule> ModeRules =
        new Dictionary<GameMode, IGameModeRule>
        {
            [GameMode.Open] = new OpenModeRule(),
            [GameMode.Dark] = new DarkModeRule(),
            [GameMode.Flip] = new FlipModeRule(GameMode.Flip),
            [GameMode.FlipAllThenPlay] = new FlipModeRule(GameMode.FlipAllThenPlay)
        };

    public static IGameModeRule GetModeRule(GameMode mode) =>
        ModeRules.TryGetValue(mode, out IGameModeRule? rule) ? rule : ModeRules[GameMode.Open];

    public static GameState CreateNewGame(
        GameMode mode,
        AiDifficulty difficulty,
        FormationPreset playerFormation,
        Dictionary<string, PieceType>? customPlayerLayout = null,
        Random? rng = null,
        bool isDemoMode = false)
    {
        rng ??= Random.Shared;
        IGameModeRule rule = GetModeRule(mode);

        if (mode.IsFlipStyle())
        {
            var flipState = new GameState
            {
                Mode = mode,
                IsDemoMode = isDemoMode,
                Difficulty = difficulty,
                PlayerFormation = playerFormation,
                Phase = mode == GameMode.FlipAllThenPlay ? GamePhase.FlippingAll : GamePhase.Playing,
                CurrentTurn = Side.Player,
                SavedCursor = new Position(2, 1)
            };
            DeploymentValidator.PopulateRandomFlipBoard(flipState.Board, rng);
            return flipState;
        }

        var state = new GameState
        {
            Mode = mode,
            IsDemoMode = isDemoMode,
            Difficulty = difficulty,
            PlayerFormation = playerFormation,
            Phase = isDemoMode || playerFormation != FormationPreset.CustomManual
                ? GamePhase.Playing
                : GamePhase.Deploying,
            CurrentTurn = Side.Player,
            SavedCursor = new Position(2, 1) // 初始光标位于己方中路铁路 2，2 -> 3，2
        };

        // 己方布阵
        DeploymentValidator.PopulateSideBoard(
            state.Board,
            Side.Player,
            playerFormation,
            mirrorColumns: false,
            rule.RevealPiecesInitially,
            customPlayerLayout);

        // 高阶关卡（旅长及以上）启用大师级布阵，低中关卡使用经典内置阵型
        bool mirrorComputer = rng.Next(2) == 1;
        if (difficulty >= AiDifficulty.Brigadier)
        {
            int gmIndex = rng.Next(DeploymentValidator.GrandmasterFormationCount);
            DeploymentValidator.PopulateGrandmasterBoard(
                state.Board,
                Side.Computer,
                gmIndex,
                mirrorComputer,
                rule.RevealPiecesInitially);
        }
        else
        {
            FormationPreset[] computerPresets =
            [
                FormationPreset.Balanced,
                FormationPreset.TriangleDefense,
                FormationPreset.TwinWingBlitz
            ];
            FormationPreset aiPreset = computerPresets[rng.Next(computerPresets.Length)];
            DeploymentValidator.PopulateSideBoard(
                state.Board,
                Side.Computer,
                aiPreset,
                mirrorComputer,
                rule.RevealPiecesInitially);
        }

        return state;
    }

    public static void ApplyPlayerTemplateDuringDeployment(GameState state, FormationPreset preset)
    {
        if (state.Phase != GamePhase.Deploying)
            return;

        IGameModeRule rule = GetModeRule(state.Mode);
        DeploymentValidator.PopulateSideBoard(
            state.Board,
            Side.Player,
            preset,
            mirrorColumns: false,
            rule.RevealPiecesInitially);
    }

    public static bool TrySwapDeploymentPieces(GameState state, Position p1, Position p2, out string message)
    {
        if (state.Phase != GamePhase.Deploying)
        {
            message = "当前不在布阵阶段";
            return false;
        }

        if (!DeploymentValidator.ValidateSwap(state.Board, Side.Player, p1, p2, out string error))
        {
            message = error;
            return false;
        }

        Piece a = state.Board[p1.Col, p1.Row]!;
        Piece b = state.Board[p2.Col, p2.Row]!;
        state.Board[p1.Col, p1.Row] = b;
        state.Board[p2.Col, p2.Row] = a;

        message = $"已互换 {p1.ToCoordString()} {a.Type.ToChineseName()} 与 {p2.ToCoordString()} {b.Type.ToChineseName()}";
        return true;
    }

    public static bool TryConfirmDeployment(GameState state, out string message)
    {
        if (state.Phase != GamePhase.Deploying)
        {
            message = "对局已经在进行中";
            return false;
        }

        if (!DeploymentValidator.ValidateSideDeployment(state.Board, Side.Player, out string error))
        {
            message = $"布阵未通过校验：{error}";
            return false;
        }

        state.Phase = GamePhase.Playing;
        state.CurrentTurn = Side.Player;
        message = "布阵完成，正式开战！请走棋";
        return true;
    }

    public static List<LegalMove> GetAllLegalMoves(GameState state, Side side)
    {
        var all = new List<LegalMove>(64);
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                Piece? piece = state.Board[c, r];
                if (piece == null || piece.Owner != side || !piece.IsFaceUp)
                    continue;

                var from = new Position(c, r);
                foreach (var (to, isRail) in BoardTopology.GetLegalMovesForPiece(state.Board, from, side, state.Mode))
                {
                    all.Add(new LegalMove(from, to, isRail));
                }
            }
        }
        return all;
    }

    public static List<Position> GetUnflippedPositions(GameState state)
    {
        var list = new List<Position>(50);
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                Piece? piece = state.Board[c, r];
                if (piece != null && !piece.IsFaceUp)
                {
                    list.Add(new Position(c, r));
                }
            }
        }
        return list;
    }

    public static bool TryFlipPiece(GameState state, Position pos, out MoveExecutionResult result)
    {
        bool canFlip = state.Mode.IsFlipStyle() &&
                       (state.Phase == GamePhase.FlippingAll ||
                        (state.Mode == GameMode.Flip && state.Phase == GamePhase.Playing));

        if (!canFlip)
        {
            result = new MoveExecutionResult
            {
                Success = false,
                ErrorMessage = "当前模式或阶段不可翻棋"
            };
            return false;
        }

        if (!pos.IsValid)
        {
            result = new MoveExecutionResult { Success = false, ErrorMessage = "坐标超出棋盘范围" };
            return false;
        }

        Piece? piece = state.Board[pos.Col, pos.Row];
        if (piece == null)
        {
            result = new MoveExecutionResult { Success = false, ErrorMessage = $"{pos.ToCoordString()} 是空位，没有可翻开的棋子" };
            return false;
        }

        if (piece.IsFaceUp)
        {
            result = new MoveExecutionResult { Success = false, ErrorMessage = $"{pos.ToCoordString()} 的棋子已经翻开" };
            return false;
        }

        Side movingSide = state.CurrentTurn;
        piece.IsFaceUp = true;
        piece.IsRevealedToOpponent = true;
        state.NoCaptureSteps = 0;

        int nextStep = state.History.Count + 1;
        string actor = movingSide.ToActorLabel(state.IsDemoMode);
        string revealName = $"{piece.Owner.ToSideLabel(state.IsDemoMode)}{piece.Type.ToChineseName()}";
        string summary = $"第{nextStep}步：{actor}翻开 {pos.ToCoordString()}：{revealName}";

        var record = new MoveRecord
        {
            StepNumber = nextStep,
            MovingSide = movingSide,
            From = pos,
            To = pos,
            AttackerType = piece.Type,
            Outcome = CombatOutcome.PieceFlipped,
            Summary = summary
        };

        state.History.Add(record);
        state.TurnCount++;

        int remainingUnflipped = BoardTopology.CountUnflippedPieces(state.Board);
        bool transitionedToPlay = false;
        bool gameEnded = false;
        Side? winner = null;

        if (state.Phase == GamePhase.FlippingAll)
        {
            if (remainingUnflipped == 0)
            {
                state.Phase = GamePhase.Playing;
                state.CurrentTurn = Side.Player;
                transitionedToPlay = true;

                // 极罕见防御性检查：若开战即无子可走
                if (GetAllLegalMoves(state, Side.Player).Count == 0)
                {
                    gameEnded = true;
                    winner = Side.Computer;
                    state.Phase = GamePhase.GameOver;
                    state.Winner = Side.Computer;
                    state.GameOverReason = state.IsDemoMode
                        ? "蓝方已无子可走，红方获得胜利！"
                        : "己方已无子可走，遗憾战败。";
                }
            }
            else
            {
                state.CurrentTurn = movingSide.Opponent();
            }
        }
        else
        {
            // 经典翻棋模式（边翻边走）：仅当全盘已无未翻开棋子且对手无任何可动走法时判胜
            Side nextSide = movingSide.Opponent();
            if (remainingUnflipped == 0 && GetAllLegalMoves(state, nextSide).Count == 0)
            {
                gameEnded = true;
                winner = movingSide;
                state.Phase = GamePhase.GameOver;
                state.Winner = movingSide;
                state.GameOverReason = state.IsDemoMode
                    ? $"{nextSide.ToSideLabel(true)}已无子可走，{movingSide.ToSideLabel(true)}获得胜利！"
                    : nextSide == Side.Computer
                        ? "敌方已无子可走，己方获得胜利！"
                        : "己方已无子可走，遗憾战败。";
            }
            else
            {
                state.CurrentTurn = nextSide;
            }
        }

        string speechReport = $"{actor}翻开 {pos.ToCoordString()}，{revealName}";
        if (transitionedToPlay && !gameEnded)
        {
            speechReport += state.IsDemoMode
                ? "。全部 50 枚棋子已翻开，正式开战！"
                : "。全部 50 枚棋子已翻开，正式开战！轮到你走棋";
        }
        else if (!state.IsDemoMode && state.Phase == GamePhase.FlippingAll && movingSide == Side.Computer)
        {
            string remainHint = remainingUnflipped is 20 or 10 or 4
                ? $"，还剩 {remainingUnflipped} 枚未翻"
                : "";
            speechReport += $"{remainHint}。请继续翻棋";
        }
        else if (gameEnded)
        {
            speechReport += $"。{state.GameOverReason}";
        }

        result = new MoveExecutionResult
        {
            Success = true,
            Record = record,
            GameEnded = gameEnded,
            Winner = winner,
            SpeechReport = speechReport,
            SoundKey = "piece_flip",
            AllPiecesFlippedTransition = transitionedToPlay,
            RemainingUnflippedCount = remainingUnflipped
        };
        return true;
    }

    public static bool TryFlipAllRemainingAndStart(GameState state, out string message)
    {
        if (state.Mode != GameMode.FlipAllThenPlay || state.Phase != GamePhase.FlippingAll)
        {
            message = "当前不在先翻后战的翻棋阶段";
            return false;
        }

        int flippedNow = 0;
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                Piece? p = state.Board[c, r];
                if (p != null && !p.IsFaceUp)
                {
                    p.IsFaceUp = true;
                    p.IsRevealedToOpponent = true;
                    flippedNow++;
                }
            }
        }

        int step = state.History.Count + 1;
        state.History.Add(new MoveRecord
        {
            StepNumber = step,
            MovingSide = Side.Player,
            Outcome = CombatOutcome.PieceFlipped,
            Summary = $"第{step}步：一键翻开剩余 {flippedNow} 枚棋子，全盘亮明正式开战"
        });

        state.Phase = GamePhase.Playing;
        state.CurrentTurn = Side.Player;
        message = state.IsDemoMode
            ? $"已一键翻开全部剩余 {flippedNow} 枚棋子，正式开战！由蓝方先行"
            : $"已一键翻开全部剩余 {flippedNow} 枚棋子，正式开战！轮到你走棋";
        return true;
    }

    public static bool TryExecuteMove(GameState state, Position from, Position to, out MoveExecutionResult result)
    {
        if (state.Phase != GamePhase.Playing)
        {
            result = new MoveExecutionResult
            {
                Success = false,
                ErrorMessage = state.Phase switch
                {
                    GamePhase.NotStarted => "对局尚未开始，请按 Alt 键打开游戏菜单开始新游戏",
                    GamePhase.Deploying => "请先完成布阵后再开战",
                    GamePhase.FlippingAll => "当前为先翻后战的翻棋阶段，请先翻开所有棋子后再行棋",
                    _ => "当前对局已结束"
                }
            };
            return false;
        }

        Side movingSide = state.CurrentTurn;
        if (!BoardTopology.TryValidateMove(state.Board, from, to, movingSide, out bool isRailMove, out string invalidReason, state.Mode))
        {
            result = new MoveExecutionResult { Success = false, ErrorMessage = invalidReason };
            return false;
        }

        Piece attacker = state.Board[from.Col, from.Row]!;
        Piece? defender = state.Board[to.Col, to.Row];
        int nextStep = state.History.Count + 1;

        attacker.HasMoved = true;
        if (isRailMove && attacker.Type == PieceType.Sapper && BoardTopology.DidRailMoveTurnCorner(from, to))
        {
            attacker.UsedSapperRailTurn = true;
        }

        bool playerFlagJustRevealed = false;
        bool computerFlagJustRevealed = false;
        CombatOutcome outcome;
        string soundKey;
        bool enteredCamp = false;

        if (defender == null)
        {
            // 空位移动
            state.Board[from.Col, from.Row] = null;
            state.Board[to.Col, to.Row] = attacker;
            outcome = CombatOutcome.MovedEmpty;
            state.NoCaptureSteps++;

            enteredCamp = BoardTopology.GetTerrain(to) == TerrainType.Camp;
            soundKey = isRailMove
                ? "move_rail"
                : enteredCamp ? "move_camp" : "move_normal";
        }
        else
        {
            CombatResolution combat = CombatResolver.Resolve(attacker, defender);
            outcome = combat.Outcome;
            state.NoCaptureSteps = 0;

            state.Board[from.Col, from.Row] = null;
            if (combat.AttackerSurvived)
            {
                state.Board[to.Col, to.Row] = attacker;
                if (defender.Type is >= PieceType.Sapper and <= PieceType.Commander)
                {
                    attacker.MinKnownRank = Math.Max(attacker.MinKnownRank, (int)defender.Type + 1);
                }
            }
            else if (combat.DefenderSurvived)
            {
                state.Board[to.Col, to.Row] = defender;
                if (attacker.Type is >= PieceType.Sapper and <= PieceType.Commander)
                {
                    defender.MinKnownRank = Math.Max(defender.MinKnownRank, (int)attacker.Type + 1);
                }
            }
            else
            {
                state.Board[to.Col, to.Row] = null;
            }

            // 在明棋与暗棋模式下，双方司令阵亡触发大本营军旗亮明（翻棋混战无固定大本营亮旗机制）
            if (!state.Mode.IsFlipStyle())
            {
                if (attacker.Type == PieceType.Commander && !combat.AttackerSurvived)
                {
                    MarkFlagRevealed(state, attacker.Owner, ref playerFlagJustRevealed, ref computerFlagJustRevealed);
                }
                if (defender.Type == PieceType.Commander && !combat.DefenderSurvived)
                {
                    MarkFlagRevealed(state, defender.Owner, ref playerFlagJustRevealed, ref computerFlagJustRevealed);
                }
            }

            soundKey = SelectBattleSoundKey(state.Mode, movingSide, outcome, state.IsDemoMode);
        }

        // 构建战报文本（暗棋模式下对敌方未亮明身份严格保密）
        string summary = BuildMoveSummary(
            state,
            nextStep,
            movingSide,
            from,
            to,
            attacker.Type,
            defender?.Type,
            outcome,
            isRailMove,
            playerFlagJustRevealed,
            computerFlagJustRevealed);

        var record = new MoveRecord
        {
            StepNumber = nextStep,
            MovingSide = movingSide,
            From = from,
            To = to,
            AttackerType = attacker.Type,
            DefenderType = defender?.Type,
            Outcome = outcome,
            IsRailMove = isRailMove,
            PlayerFlagJustRevealed = playerFlagJustRevealed,
            ComputerFlagJustRevealed = computerFlagJustRevealed,
            Summary = summary
        };

        state.History.Add(record);
        state.TurnCount++;

        // 胜负判定
        bool gameEnded = false;
        Side? winner = null;
        if (outcome == CombatOutcome.FlagCaptured)
        {
            gameEnded = true;
            winner = movingSide;
            state.Phase = GamePhase.GameOver;
            state.Winner = movingSide;
            state.GameOverReason = state.IsDemoMode
                ? $"{movingSide.ToSideLabel(true)}夺取{movingSide.Opponent().ToSideLabel(true)}军旗，获得胜利！"
                : movingSide == Side.Player ? "己方夺取敌方军旗，获得胜利！" : "敌方夺取己方军旗，遗憾战败。";
        }
        else
        {
            Side nextSide = movingSide.Opponent();
            int unflipped = state.Mode == GameMode.Flip ? BoardTopology.CountUnflippedPieces(state.Board) : 0;
            List<LegalMove> nextMoves = GetAllLegalMoves(state, nextSide);

            if (unflipped == 0 && nextMoves.Count == 0)
            {
                gameEnded = true;
                winner = movingSide;
                state.Phase = GamePhase.GameOver;
                state.Winner = movingSide;
                state.GameOverReason = state.IsDemoMode
                    ? $"{nextSide.ToSideLabel(true)}已无子可走，{movingSide.ToSideLabel(true)}获得胜利！"
                    : nextSide == Side.Computer
                        ? "敌方已无子可走，己方获得胜利！"
                        : "己方已无子可走，遗憾战败。";
            }
            else if (state.NoCaptureSteps >= 120)
            {
                gameEnded = true;
                winner = null;
                state.Phase = GamePhase.GameOver;
                state.Winner = null;
                state.GameOverReason = "连续 60 回合无子力消耗，双方握手言和。";
            }
            else
            {
                state.CurrentTurn = nextSide;
            }
        }

        string speechReport = BuildSpeechReport(record, gameEnded, state.GameOverReason);

        result = new MoveExecutionResult
        {
            Success = true,
            Record = record,
            GameEnded = gameEnded,
            Winner = winner,
            SpeechReport = speechReport,
            SoundKey = soundKey,
            EnteredCamp = enteredCamp,
            FlagRevealedEvent = playerFlagJustRevealed || computerFlagJustRevealed
        };
        return true;
    }

    private static void MarkFlagRevealed(
        GameState state,
        Side fallenCommanderSide,
        ref bool playerFlagJustRevealed,
        ref bool computerFlagJustRevealed)
    {
        if (fallenCommanderSide == Side.Player && !state.PlayerFlagRevealed)
        {
            state.PlayerFlagRevealed = true;
            playerFlagJustRevealed = true;
        }
        else if (fallenCommanderSide == Side.Computer && !state.ComputerFlagRevealed)
        {
            state.ComputerFlagRevealed = true;
            computerFlagJustRevealed = true;
        }
    }

    private static string SelectBattleSoundKey(GameMode mode, Side movingSide, CombatOutcome outcome, bool isDemoMode)
    {
        // 暗棋人机模式下玩家撞敌方暗棋或地雷，统一播放被吃音效，绝不通过爆炸声泄密
        if (!isDemoMode && mode == GameMode.Dark && movingSide == Side.Player && outcome == CombatOutcome.HitMineDied)
            return "battle_lose";

        return outcome switch
        {
            CombatOutcome.FlagCaptured => movingSide == Side.Player ? "battle_win" : "battle_lose",
            CombatOutcome.MineDefused => movingSide == Side.Player ? "mine_defuse" : "battle_lose",
            CombatOutcome.HitMineDied => "mine_explode",
            CombatOutcome.MutualDestruction => "battle_draw",
            CombatOutcome.AttackerWon => movingSide == Side.Player ? "battle_win" : "battle_lose",
            CombatOutcome.DefenderWon => movingSide == Side.Player ? "battle_lose" : "battle_win",
            _ => "move_normal"
        };
    }

    private static string BuildMoveSummary(
        GameState state,
        int stepNumber,
        Side movingSide,
        Position from,
        Position to,
        PieceType attackerType,
        PieceType? defenderType,
        CombatOutcome outcome,
        bool isRailMove,
        bool playerFlagJustRevealed,
        bool computerFlagJustRevealed)
    {
        string core;
        if (state.Mode == GameMode.Dark && !state.IsDemoMode)
        {
            core = BuildDarkModeCoreSummary(movingSide, from, to, attackerType, defenderType, outcome, isRailMove);
        }
        else
        {
            string actor = movingSide.ToActorLabel(state.IsDemoMode);
            string opp = movingSide.Opponent().ToSideLabel(state.IsDemoMode);
            string moveDesc = isRailMove ? "沿铁路" : "移动";

            core = outcome switch
            {
                CombatOutcome.MovedEmpty =>
                    $"{actor}{attackerType.ToChineseName()}从 {from} {moveDesc}至 {to}" +
                    (BoardTopology.GetTerrain(to) == TerrainType.Camp ? "（入营）" : ""),

                CombatOutcome.AttackerWon =>
                    $"{actor}{attackerType.ToChineseName()}从 {from} 攻至 {to}，吃掉{opp}{defenderType!.Value.ToChineseName()}",

                CombatOutcome.DefenderWon =>
                    $"{actor}{attackerType.ToChineseName()}从 {from} 攻至 {to}，不敌{opp}{defenderType!.Value.ToChineseName()}而阵亡",

                CombatOutcome.MutualDestruction =>
                    $"{actor}{attackerType.ToChineseName()}从 {from} 攻至 {to}，与{opp}{defenderType!.Value.ToChineseName()}同归于尽",

                CombatOutcome.MineDefused =>
                    $"{actor}工兵从 {from} 攻至 {to}，成功挖除{opp}地雷",

                CombatOutcome.HitMineDied =>
                    $"{actor}{attackerType.ToChineseName()}从 {from} 攻至 {to}，撞上{opp}地雷阵亡，地雷保留",

                CombatOutcome.FlagCaptured =>
                    $"{actor}{attackerType.ToChineseName()}从 {from} 攻入 {to}，夺取{opp}军旗！",

                _ => $"{actor}从 {from} 走至 {to}"
            };
        }

        string flagNote = string.Empty;
        if (playerFlagJustRevealed)
        {
            Position? pFlag = FindFlagPosition(state, Side.Player);
            string coord = pFlag.HasValue ? $"{pFlag.Value.ToCoordString()} " : "";
            string pLabel = Side.Player.ToSideLabel(state.IsDemoMode);
            flagNote += $"；{pLabel}司令阵亡，{coord}{pLabel}军旗已亮明";
        }
        if (computerFlagJustRevealed)
        {
            Position? cFlag = FindFlagPosition(state, Side.Computer);
            string coord = cFlag.HasValue ? $"{cFlag.Value.ToCoordString()} " : "";
            string cLabel = Side.Computer.ToSideLabel(state.IsDemoMode);
            flagNote += $"；{cLabel}司令阵亡，{coord}{cLabel}军旗已亮明";
        }

        return $"第{stepNumber}步：{core}{flagNote}";
    }

    private static string BuildDarkModeCoreSummary(
        Side movingSide,
        Position from,
        Position to,
        PieceType attackerType,
        PieceType? defenderType,
        CombatOutcome outcome,
        bool isRailMove)
    {
        string moveDesc = isRailMove ? "沿铁路" : "移动";
        if (movingSide == Side.Player)
        {
            string myName = $"己方{attackerType.ToChineseName()}";
            return outcome switch
            {
                CombatOutcome.MovedEmpty =>
                    $"{myName}从 {from} {moveDesc}至 {to}" +
                    (BoardTopology.GetTerrain(to) == TerrainType.Camp ? "（入营）" : ""),
                CombatOutcome.AttackerWon => $"{myName}从 {from} 攻至 {to}，吃掉敌方暗棋",
                CombatOutcome.MineDefused => $"{myName}从 {from} 攻至 {to}，成功挖除敌方地雷",
                CombatOutcome.DefenderWon or CombatOutcome.HitMineDied => $"{myName}从 {from} 攻至 {to}，不敌敌方暗棋而阵亡",
                CombatOutcome.MutualDestruction => $"{myName}从 {from} 攻至 {to}，与敌方暗棋同归于尽",
                CombatOutcome.FlagCaptured => $"{myName}从 {from} 攻入 {to}，夺取敌方军旗！",
                _ => $"{myName}从 {from} 走至 {to}"
            };
        }
        else
        {
            string myDef = $"己方{defenderType?.ToChineseName() ?? ""}";
            return outcome switch
            {
                CombatOutcome.MovedEmpty =>
                    $"电脑暗棋从 {from} {moveDesc}至 {to}" +
                    (BoardTopology.GetTerrain(to) == TerrainType.Camp ? "（入营）" : ""),
                CombatOutcome.AttackerWon => $"电脑暗棋从 {from} 攻至 {to}，吃掉{myDef}",
                CombatOutcome.MineDefused => $"电脑暗棋从 {from} 攻至 {to}，排除己方地雷",
                CombatOutcome.DefenderWon => $"电脑暗棋从 {from} 攻至 {to}，不敌{myDef}而阵亡",
                CombatOutcome.HitMineDied => $"电脑暗棋从 {from} 攻至 {to}，撞上己方地雷阵亡，地雷保留",
                CombatOutcome.MutualDestruction => $"电脑暗棋从 {from} 攻至 {to}，与{myDef}同归于尽",
                CombatOutcome.FlagCaptured => $"电脑暗棋从 {from} 攻入 {to}，夺取己方军旗！",
                _ => $"电脑暗棋从 {from} 走至 {to}"
            };
        }
    }

    public static Position? FindFlagPosition(GameState? state, Side side)
    {
        if (state == null) return null;
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                Piece? p = state.Board[c, r];
                if (p != null && p.Owner == side && p.Type == PieceType.Flag)
                    return new Position(c, r);
            }
        }
        return null;
    }

    private static string BuildSpeechReport(MoveRecord record, bool gameEnded, string gameOverReason)
    {
        int colonIdx = record.Summary.IndexOf('：');
        string text = colonIdx >= 0 ? record.Summary[(colonIdx + 1)..] : record.Summary;

        if (gameEnded && !string.IsNullOrEmpty(gameOverReason))
        {
            text += $"。{gameOverReason}";
        }

        return text;
    }

    public static string FormatCellDescription(GameState state, Position pos, Position? selectedPos = null)
    {
        TerrainType terrain = BoardTopology.GetTerrain(pos);
        Piece? piece = state.Board[pos.Col, pos.Row];
        IGameModeRule rule = GetModeRule(state.Mode);

        string pieceText = piece == null ? "空" : rule.FormatPieceForPlayer(piece, pos, state);
        string selectedSuffix = selectedPos.HasValue && selectedPos.Value == pos ? "，已选中" : string.Empty;

        return $"{pos.ToCoordString()}，{terrain.ToChineseName()}，{pieceText}{selectedSuffix}";
    }

    /// <summary>
    /// 按兵种与阵营查找快捷跳转目标格，严格遵守各模式的迷雾/翻开可见性规则。
    /// 返回按从己方到敌方（1..12 行）、从左到右（1..5 列）排序的位置列表。
    /// </summary>
    public static List<Position> FindJumpTargets(
        GameState state,
        Side targetSide,
        PieceType pieceType,
        out string? unavailableReason)
    {
        unavailableReason = null;
        var results = new List<Position>();

        if (state.Phase == GamePhase.NotStarted)
        {
            unavailableReason = "对局尚未开始，请按 Alt 键打开游戏菜单选择开始新游戏";
            return results;
        }

        if (state.Phase == GamePhase.Deploying)
        {
            if (targetSide == Side.Computer)
            {
                unavailableReason = "布阵阶段仅可定位己方棋子";
                return results;
            }

            for (int r = 0; r <= 5; r++)
            {
                for (int c = 0; c < Position.BoardCols; c++)
                {
                    Piece? piece = state.Board[c, r];
                    if (piece != null && piece.Owner == Side.Player && piece.Type == pieceType)
                    {
                        results.Add(new Position(c, r));
                    }
                }
            }

            if (results.Count == 0)
            {
                unavailableReason = BuildMissingPieceReason(targetSide, pieceType, state.IsDemoMode);
            }

            return results;
        }

        for (int r = 0; r < Position.BoardRows; r++)
        {
            for (int c = 0; c < Position.BoardCols; c++)
            {
                Piece? piece = state.Board[c, r];
                if (piece == null || piece.Owner != targetSide || piece.Type != pieceType)
                    continue;

                if (state.Phase != GamePhase.GameOver)
                {
                    if (state.Mode.IsFlipStyle() && !piece.IsFaceUp)
                        continue;

                    if (state.Mode == GameMode.Dark && !state.IsDemoMode && targetSide == Side.Computer)
                    {
                        bool visibleFlag = piece.Type == PieceType.Flag && state.ComputerFlagRevealed;
                        if (!piece.IsRevealedToOpponent && !visibleFlag)
                            continue;
                    }
                }

                results.Add(new Position(c, r));
            }
        }

        if (results.Count == 0)
        {
            if (state.Phase != GamePhase.GameOver && state.Mode == GameMode.Dark && !state.IsDemoMode && targetSide == Side.Computer)
            {
                if (pieceType == PieceType.Flag)
                {
                    unavailableReason = state.ComputerFlagRevealed
                        ? "敌方军旗已阵亡"
                        : "暗棋模式不可定位未亮明的敌方军旗，需先消灭敌方司令亮旗";
                }
                else
                {
                    unavailableReason = "暗棋模式不可定位敌方暗棋";
                }
            }
            else if (state.Phase != GamePhase.GameOver &&
                     state.Mode.IsFlipStyle() &&
                     BoardTopology.CountUnflippedPieces(state.Board) > 0)
            {
                unavailableReason = $"场上暂无已翻开的{targetSide.ToSideLabel(state.IsDemoMode)}{pieceType.ToChineseName()}";
            }
            else
            {
                unavailableReason = BuildMissingPieceReason(targetSide, pieceType, state.IsDemoMode);
            }
        }

        return results;
    }

    private static string BuildMissingPieceReason(Side side, PieceType pieceType, bool isDemoMode)
    {
        bool isSingleton = pieceType is PieceType.Flag or PieceType.Commander or PieceType.General;
        string suffix = isSingleton ? "已阵亡" : "已全部阵亡";
        return $"{side.ToSideLabel(isDemoMode)}{pieceType.ToChineseName()}{suffix}";
    }
}
