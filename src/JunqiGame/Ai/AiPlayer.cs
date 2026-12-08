using System.Diagnostics;
using JunqiGame.Core;

namespace JunqiGame.Ai;

public readonly record struct AiTurnDecision(bool IsFlip, Position FlipPos, LegalMove Move);

public sealed class AiPlayer
{
    private const int FlagCaptureBaseScore = 1_500_000;
    private const int InfinityScore = 2_000_000;
    private const int TtSize = 1 << 19; // 524,288 槽位复用置换表
    private const int TtMask = TtSize - 1;
    private const int MaxSearchPly = 96;
    private const int BoardSquares = Position.BoardCols * Position.BoardRows; // 60 格

    private readonly record struct FastMove(byte From, byte To, bool IsRailMove)
    {
        public LegalMove ToLegalMove() => new(SqToPos[From], SqToPos[To], IsRailMove);
    }

    private struct FastUndo
    {
        public byte From;
        public byte To;
        public byte AttackerCell;
        public byte DefenderCell;
        public ulong OldHash;
        public int OldPlayerMines;
        public int OldComputerMines;
    }

    private struct FastBoard
    {
        public byte[] Cells;
        public ulong Hash;
        public int PlayerMines;
        public int ComputerMines;
        public GameMode Mode;
        public bool IsFlipStyle;

        public static FastBoard FromGameState(GameState state)
        {
            var b = new FastBoard
            {
                Cells = new byte[BoardSquares],
                Hash = 0,
                PlayerMines = 0,
                ComputerMines = 0,
                Mode = state.Mode,
                IsFlipStyle = state.Mode.IsFlipStyle()
            };

            for (int r = 0; r < Position.BoardRows; r++)
            {
                for (int c = 0; c < Position.BoardCols; c++)
                {
                    Piece? p = state.Board[c, r];
                    if (p == null) continue;

                    int sq = r * Position.BoardCols + c;
                    byte cell = EncodeCell(p.Type, p.Owner, p.IsFaceUp);
                    b.Cells[sq] = cell;
                    b.Hash ^= ZobristCell[sq, cell];

                    if (p.Type == PieceType.Mine)
                    {
                        if (p.Owner == Side.Player) b.PlayerMines++;
                        else b.ComputerMines++;
                    }
                }
            }

            if (state.CurrentTurn == Side.Computer)
                b.Hash ^= ZobristComputerTurn;

            return b;
        }
    }

    private readonly record struct DifficultyProfile(
        int SearchDepth,
        int QuiescenceDepth,
        int TimeBudgetMs,
        int NoiseRange,
        int TopPool,
        bool UseTt,
        bool UseAdvancedEval,
        bool UsePvs,
        bool UsePruning,
        int DarkSamples,
        int DarkDepth,
        int DarkSampleMs,
        int FlipDepth,
        int FlipBudgetMs);

    private enum TtFlag : byte
    {
        Empty = 0,
        Exact = 1,
        LowerBound = 2,
        UpperBound = 3
    }

    private struct TtEntry
    {
        public ulong Key;
        public int Score;
        public byte Depth;
        public TtFlag Flag;
        public byte Gen;
        public bool HasMove;
        public byte MoveFrom;
        public byte MoveTo;
        public bool MoveIsRail;
    }

    private sealed class SearchContext
    {
        public required Stopwatch Sw { get; init; }
        public required int TimeBudgetMs { get; init; }
        public required int QuiescenceMaxDepth { get; init; }
        public required bool UseAdvancedEval { get; init; }
        public required bool UsePvs { get; init; }
        public required bool UsePruning { get; init; }
        public required TtEntry[]? Tt { get; init; }
        public required byte TtGen { get; init; }
        public FastMove[,] Killers { get; } = new FastMove[MaxSearchPly + 2, 2];
        public bool[,] HasKiller { get; } = new bool[MaxSearchPly + 2, 2];
        public FastMove[,] CounterMoves { get; } = new FastMove[BoardSquares, BoardSquares];
        public bool[,] HasCounter { get; } = new bool[BoardSquares, BoardSquares];
        public int[,] History { get; } = new int[BoardSquares, BoardSquares];
        public ulong[] PathHashes { get; } = new ulong[MaxSearchPly + 4];
        public bool AllowAbort { get; set; }
        public bool Aborted { get; set; }
        public int Nodes { get; set; }
    }

    // 预计算 60 格棋盘拓扑与 Zobrist 哈希表（零堆分配热路径检索）
    private static readonly Position[] SqToPos = new Position[BoardSquares];
    private static readonly int[] SqCol = new int[BoardSquares];
    private static readonly int[] SqRow = new int[BoardSquares];
    private static readonly TerrainType[] SqTerrain = new TerrainType[BoardSquares];
    private static readonly byte[][] AdjNeighbors = new byte[BoardSquares][];
    private static readonly bool[,] IsAdjRail = new bool[BoardSquares, BoardSquares];
    private static readonly byte[][] RailOrthNeighbors = new byte[BoardSquares][];
    private static readonly byte[][][] StraightRailRays = new byte[BoardSquares][][];
    private static readonly bool[] IsFrontlineRow = new bool[BoardSquares];
    private static readonly bool[] IsThroatCampSq = new bool[BoardSquares];
    private static readonly ulong[,] ZobristCell = new ulong[BoardSquares, 256];
    private static readonly ulong ZobristComputerTurn;

    private readonly TtEntry[] _tt = new TtEntry[TtSize];
    private byte _ttGen;
    private readonly Random _rng = new();

    static AiPlayer()
    {
        for (int r = 0; r < Position.BoardRows; r++)
        {
            for (int c = 0; c < Position.BoardCols; c++)
            {
                int sq = r * Position.BoardCols + c;
                var pos = new Position(c, r);
                SqToPos[sq] = pos;
                SqCol[sq] = c;
                SqRow[sq] = r;
                SqTerrain[sq] = BoardTopology.GetTerrain(pos);
                IsFrontlineRow[sq] = r is 5 or 6;
                IsThroatCampSq[sq] = SqTerrain[sq] == TerrainType.Camp && (r is 2 or 9);
            }
        }

        ReadOnlySpan<(int dc, int dr)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];

        for (int fromSq = 0; fromSq < BoardSquares; fromSq++)
        {
            Position fromPos = SqToPos[fromSq];
            var adjList = new List<byte>(8);
            for (int dc = -1; dc <= 1; dc++)
            {
                for (int dr = -1; dr <= 1; dr++)
                {
                    if (dc == 0 && dr == 0) continue;
                    var toPos = new Position(fromPos.Col + dc, fromPos.Row + dr);
                    if (!BoardTopology.AreAdjacentOnBoard(fromPos, toPos)) continue;
                    byte toSq = (byte)(toPos.Row * Position.BoardCols + toPos.Col);
                    adjList.Add(toSq);
                    IsAdjRail[fromSq, toSq] = BoardTopology.AreRailConnected(fromPos, toPos);
                }
            }
            AdjNeighbors[fromSq] = adjList.ToArray();

            var railOrth = new List<byte>(4);
            var rays = new List<byte[]>(4);
            if (SqTerrain[fromSq] == TerrainType.Rail)
            {
                foreach (var (dc, dr) in dirs)
                {
                    var orthPos = new Position(fromPos.Col + dc, fromPos.Row + dr);
                    if (BoardTopology.AreRailConnected(fromPos, orthPos))
                    {
                        railOrth.Add((byte)(orthPos.Row * Position.BoardCols + orthPos.Col));
                    }

                    var ray = new List<byte>(10);
                    Position prev = fromPos;
                    while (true)
                    {
                        var next = new Position(prev.Col + dc, prev.Row + dr);
                        if (!BoardTopology.AreRailConnected(prev, next))
                            break;
                        ray.Add((byte)(next.Row * Position.BoardCols + next.Col));
                        prev = next;
                    }
                    if (ray.Count > 0)
                        rays.Add(ray.ToArray());
                }
            }
            RailOrthNeighbors[fromSq] = railOrth.ToArray();
            StraightRailRays[fromSq] = rays.ToArray();
        }

        var rng = new Random(20261204);
        Span<byte> buf = stackalloc byte[8];
        for (int sq = 0; sq < BoardSquares; sq++)
        {
            for (int cell = 1; cell < 256; cell++)
            {
                rng.NextBytes(buf);
                ZobristCell[sq, cell] = BitConverter.ToUInt64(buf);
            }
        }
        rng.NextBytes(buf);
        ZobristComputerTurn = BitConverter.ToUInt64(buf);
    }

    private static byte EncodeCell(PieceType type, Side owner, bool isFaceUp) =>
        (byte)(0x80 | ((int)type & 0x0F) | (((int)owner & 1) << 4) | (isFaceUp ? 0x20 : 0));

    private static PieceType CellPieceType(byte cell) => (PieceType)(cell & 0x0F);
    private static Side CellOwner(byte cell) => (Side)((cell >> 4) & 1);
    private static bool CellIsFaceUp(byte cell) => (cell & 0x20) != 0;

    private static bool PieceCanEverMove(PieceType type) =>
        type != PieceType.Flag && type != PieceType.Mine;

    private static DifficultyProfile GetProfile(AiDifficulty difficulty) => difficulty switch
    {
        AiDifficulty.Sapper => new DifficultyProfile(
            SearchDepth: 1, QuiescenceDepth: 0, TimeBudgetMs: 20, NoiseRange: 450, TopPool: 5,
            UseTt: false, UseAdvancedEval: false, UsePvs: false, UsePruning: false,
            DarkSamples: 1, DarkDepth: 1, DarkSampleMs: 20, FlipDepth: 1, FlipBudgetMs: 20),

        AiDifficulty.Lieutenant => new DifficultyProfile(
            SearchDepth: 1, QuiescenceDepth: 0, TimeBudgetMs: 30, NoiseRange: 240, TopPool: 3,
            UseTt: false, UseAdvancedEval: false, UsePvs: false, UsePruning: false,
            DarkSamples: 1, DarkDepth: 1, DarkSampleMs: 25, FlipDepth: 1, FlipBudgetMs: 25),

        AiDifficulty.Captain => new DifficultyProfile(
            SearchDepth: 2, QuiescenceDepth: 2, TimeBudgetMs: 60, NoiseRange: 95, TopPool: 1,
            UseTt: false, UseAdvancedEval: false, UsePvs: false, UsePruning: false,
            DarkSamples: 2, DarkDepth: 2, DarkSampleMs: 30, FlipDepth: 2, FlipBudgetMs: 60),

        AiDifficulty.Major => new DifficultyProfile(
            SearchDepth: 3, QuiescenceDepth: 3, TimeBudgetMs: 120, NoiseRange: 25, TopPool: 1,
            UseTt: true, UseAdvancedEval: false, UsePvs: false, UsePruning: false,
            DarkSamples: 3, DarkDepth: 3, DarkSampleMs: 40, FlipDepth: 3, FlipBudgetMs: 100),

        AiDifficulty.Colonel => new DifficultyProfile(
            SearchDepth: 5, QuiescenceDepth: 4, TimeBudgetMs: 240, NoiseRange: 0, TopPool: 1,
            UseTt: true, UseAdvancedEval: true, UsePvs: false, UsePruning: false,
            DarkSamples: 5, DarkDepth: 3, DarkSampleMs: 45, FlipDepth: 4, FlipBudgetMs: 180),

        AiDifficulty.Brigadier => new DifficultyProfile(
            SearchDepth: 6, QuiescenceDepth: 6, TimeBudgetMs: 400, NoiseRange: 0, TopPool: 1,
            UseTt: true, UseAdvancedEval: true, UsePvs: true, UsePruning: false,
            DarkSamples: 7, DarkDepth: 4, DarkSampleMs: 55, FlipDepth: 5, FlipBudgetMs: 280),

        AiDifficulty.MajorGeneral => new DifficultyProfile(
            SearchDepth: 8, QuiescenceDepth: 7, TimeBudgetMs: 650, NoiseRange: 0, TopPool: 1,
            UseTt: true, UseAdvancedEval: true, UsePvs: true, UsePruning: true,
            DarkSamples: 10, DarkDepth: 4, DarkSampleMs: 60, FlipDepth: 6, FlipBudgetMs: 420),

        AiDifficulty.General => new DifficultyProfile(
            SearchDepth: 10, QuiescenceDepth: 8, TimeBudgetMs: 1050, NoiseRange: 0, TopPool: 1,
            UseTt: true, UseAdvancedEval: true, UsePvs: true, UsePruning: true,
            DarkSamples: 14, DarkDepth: 5, DarkSampleMs: 65, FlipDepth: 7, FlipBudgetMs: 650),

        AiDifficulty.Commander => new DifficultyProfile(
            SearchDepth: 14, QuiescenceDepth: 10, TimeBudgetMs: 1600, NoiseRange: 0, TopPool: 1,
            UseTt: true, UseAdvancedEval: true, UsePvs: true, UsePruning: true,
            DarkSamples: 20, DarkDepth: 6, DarkSampleMs: 65, FlipDepth: 8, FlipBudgetMs: 950),

        _ => new DifficultyProfile(
            SearchDepth: 3, QuiescenceDepth: 3, TimeBudgetMs: 120, NoiseRange: 25, TopPool: 1,
            UseTt: true, UseAdvancedEval: false, UsePvs: false, UsePruning: false,
            DarkSamples: 3, DarkDepth: 3, DarkSampleMs: 40, FlipDepth: 3, FlipBudgetMs: 100)
    };

    public LegalMove? ChooseMove(GameState state, AiDifficulty difficulty, Side actingSide = Side.Computer)
    {
        AiTurnDecision? decision = ChooseTurnAction(state, difficulty, actingSide);
        if (decision == null || decision.Value.IsFlip)
            return null;
        return decision.Value.Move;
    }

    public AiTurnDecision? ChooseTurnAction(GameState state, AiDifficulty difficulty, Side actingSide = Side.Computer)
    {
        DifficultyProfile profile = GetProfile(difficulty);

        // 1. 先翻后战模式：轮流翻棋阶段只翻不走
        if (state.Phase == GamePhase.FlippingAll)
        {
            List<Position> unflipped = GameEngine.GetUnflippedPositions(state);
            if (unflipped.Count == 0)
                return null;
            Position flipPick = PickFlipPosition(state, unflipped, profile, actingSide);
            return new AiTurnDecision(IsFlip: true, FlipPos: flipPick, Move: default);
        }

        FastBoard fastBoard = FastBoard.FromGameState(state);
        Span<FastMove> moveBuf = stackalloc FastMove[256];
        int moveCount = GenerateAllFastMoves(ref fastBoard, actingSide, moveBuf);

        // 2. 经典翻棋模式（边翻边走）：结合真实深度搜索收益权衡走子或翻开新棋
        if (state.Mode == GameMode.Flip)
        {
            List<Position> unflipped = GameEngine.GetUnflippedPositions(state);
            if (moveCount == 0 && unflipped.Count == 0)
                return null;

            if (moveCount == 0)
                return new AiTurnDecision(true, PickFlipPosition(state, unflipped, profile, actingSide), default);

            (LegalMove bestMove, int bestSearchScore, int staticScore) =
                EvaluateFlipModeMoves(state, ref fastBoard, moveBuf[..moveCount], profile, actingSide);

            if (unflipped.Count == 0 || bestSearchScore >= 900_000)
                return new AiTurnDecision(false, default, bestMove);

            int tacticalGain = bestSearchScore - staticScore;
            if (profile.SearchDepth <= 1)
            {
                if (tacticalGain < 120 || (unflipped.Count > 14 && tacticalGain < 350 && _rng.Next(100) < 55))
                    return new AiTurnDecision(true, PickFlipPosition(state, unflipped, profile, actingSide), default);
                return new AiTurnDecision(false, default, bestMove);
            }

            int flipThreshold = profile.UseAdvancedEval
                ? (unflipped.Count > 24 ? 110 : 45)
                : 130;

            if (tacticalGain < flipThreshold)
                return new AiTurnDecision(true, PickFlipPosition(state, unflipped, profile, actingSide), default);

            return new AiTurnDecision(false, default, bestMove);
        }

        if (moveCount == 0)
            return null;
        if (moveCount == 1)
            return new AiTurnDecision(false, default, moveBuf[0].ToLegalMove());

        // 3. 暗棋模式：严格仅根据公开信息与公共历史战果做 PIMC 信念采样搜索
        if (state.Mode == GameMode.Dark)
        {
            LegalMove darkMove = ChooseDarkModeMove(state, moveBuf[..moveCount], profile, actingSide);
            return new AiTurnDecision(false, default, darkMove);
        }

        // 4. 明棋模式 & 先翻后战全明混战阶段
        if (profile.SearchDepth <= 1)
            return new AiTurnDecision(false, default, ChooseNoisyOnePlyMove(state, ref fastBoard, moveBuf[..moveCount], actingSide, profile));

        LegalMove openMove = ChooseSearchMove(
            state,
            ref fastBoard,
            moveBuf[..moveCount],
            profile,
            actingSide,
            out _);

        return new AiTurnDecision(false, default, openMove);
    }

    public static List<LegalMove> GenerateFastLegalMovesForTest(GameState state, Side actingSide)
    {
        FastBoard fb = FastBoard.FromGameState(state);
        Span<FastMove> buf = stackalloc FastMove[256];
        int count = GenerateAllFastMoves(ref fb, actingSide, buf);
        var list = new List<LegalMove>(count);
        for (int i = 0; i < count; i++)
            list.Add(buf[i].ToLegalMove());
        return list;
    }

    private Position PickFlipPosition(GameState state, List<Position> unflipped, DifficultyProfile profile, Side actingSide)
    {
        if (profile.SearchDepth <= 1 || state.Phase == GamePhase.FlippingAll)
            return unflipped[_rng.Next(unflipped.Count)];

        Position bestPos = unflipped[0];
        int bestScore = int.MinValue;

        foreach (Position pos in unflipped)
        {
            int score = _rng.Next(0, profile.UseAdvancedEval ? 14 : 36);
            TerrainType t = BoardTopology.GetTerrain(pos);
            if (t == TerrainType.Rail) score += 28;
            if (t == TerrainType.Headquarters) score += 16;

            int sq = pos.Row * Position.BoardCols + pos.Col;
            foreach (byte nbSq in AdjNeighbors[sq])
            {
                Piece? p = state.Board[SqCol[nbSq], SqRow[nbSq]];
                if (p == null || !p.IsFaceUp) continue;

                if (p.Owner == actingSide)
                {
                    if (p.Type is >= PieceType.Brigadier and <= PieceType.Commander)
                        score -= 55;
                    else if (profile.UseAdvancedEval && p.Type is PieceType.Bomb or PieceType.Sapper)
                        score += 22;
                }
                else
                {
                    if (profile.UseAdvancedEval && p.Type is PieceType.Flag or PieceType.Mine)
                        score += 26;
                    else if (profile.UseAdvancedEval && p.Type is >= PieceType.Sapper and <= PieceType.Major)
                        score += 18;
                    else if (profile.UseAdvancedEval && p.Type is PieceType.Commander or PieceType.General)
                        score -= 12;
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestPos = pos;
            }
        }

        return bestPos;
    }

    private (LegalMove Move, int BestScore, int StaticScore) EvaluateFlipModeMoves(
        GameState state,
        ref FastBoard fastBoard,
        ReadOnlySpan<FastMove> moves,
        DifficultyProfile profile,
        Side actingSide)
    {
        int staticScore = EvaluateFastBoard(ref fastBoard, actingSide, profile.UseAdvancedEval);
        if (profile.SearchDepth <= 1)
        {
            LegalMove m = ChooseNoisyOnePlyMove(state, ref fastBoard, moves, actingSide, profile);
            FastMove fm = new((byte)(m.From.Row * Position.BoardCols + m.From.Col), (byte)(m.To.Row * Position.BoardCols + m.To.Col), m.IsRailMove);
            FastUndo undo = MakeMove(ref fastBoard, fm, out CombatOutcome outcome);
            int nextScore = outcome == CombatOutcome.FlagCaptured
                ? FlagCaptureBaseScore
                : EvaluateFastBoard(ref fastBoard, actingSide, useAdvancedEval: false);
            UnmakeMove(ref fastBoard, undo);
            return (m, nextScore, staticScore);
        }

        LegalMove chosen = ChooseSearchMove(
            state,
            ref fastBoard,
            moves,
            profile,
            actingSide,
            out int bestScore,
            depthOverride: profile.FlipDepth,
            budgetOverride: profile.FlipBudgetMs);

        return (chosen, bestScore, staticScore);
    }

    private byte NextTtGeneration()
    {
        _ttGen++;
        if (_ttGen == 0)
        {
            Array.Clear(_tt);
            _ttGen = 1;
        }
        return _ttGen;
    }

    private LegalMove ChooseDarkModeMove(
        GameState realState,
        ReadOnlySpan<FastMove> legalMoves,
        DifficultyProfile profile,
        Side actingSide)
    {
        int moveCount = legalMoves.Length;
        if (profile.SearchDepth <= 1)
        {
            GameState sample = CreateDeterminizedStateForSide(realState, actingSide, _rng);
            FastBoard fbSample = FastBoard.FromGameState(sample);
            return ChooseNoisyOnePlyMove(sample, ref fbSample, legalMoves, actingSide, profile);
        }

        int sampleCount = profile.DarkSamples;
        int searchDepth = profile.DarkDepth;
        int perSampleBudgetMs = profile.DarkSampleMs;
        int darkQuiescence = profile.UseAdvancedEval ? 5 : 2;
        Side oppSide = actingSide.Opponent();
        bool oppFlagRevealed = oppSide == Side.Player ? realState.PlayerFlagRevealed : realState.ComputerFlagRevealed;

        long[] totalScores = new long[moveCount];
        FastMove[] sampleOrder = new FastMove[moveCount];
        int[] rootHintScores = new int[moveCount];
        int[] lastCompletedScores = new int[moveCount];

        // 对所有候选项预计算基于公开信息的先验修正与防重复惩罚（永不偷看暗棋真实棋子）
        long[] priorBias = new long[moveCount];
        for (int i = 0; i < moveCount; i++)
        {
            FastMove m = legalMoves[i];
            bool isCapture = realState.Board[SqCol[m.To], SqRow[m.To]] != null;
            int repeatPenalty = GetRepeatMovePenalty(m, realState.History, actingSide, isCapture);
            int darkTargetAdj = ComputeDarkTargetAdjustment(realState.Board, m, oppSide, oppFlagRevealed, profile.UseAdvancedEval);
            priorBias[i] = darkTargetAdj - repeatPenalty;
        }

        for (int s = 0; s < sampleCount; s++)
        {
            GameState beliefState = CreateDeterminizedStateForSide(realState, actingSide, _rng);
            FastBoard beliefBoard = FastBoard.FromGameState(beliefState);
            beliefState.CurrentTurn = actingSide;

            var ctx = new SearchContext
            {
                Sw = Stopwatch.StartNew(),
                TimeBudgetMs = perSampleBudgetMs,
                QuiescenceMaxDepth = darkQuiescence,
                UseAdvancedEval = profile.UseAdvancedEval,
                UsePvs = profile.UsePvs,
                UsePruning = false, // 暗棋样本深度 3~6 保持稳定完整搜索
                Tt = profile.UseTt ? _tt : null,
                TtGen = profile.UseTt ? NextTtGeneration() : (byte)0,
                AllowAbort = false
            };

            ctx.PathHashes[0] = beliefBoard.Hash;

            int[] idxMap = new int[moveCount];
            for (int i = 0; i < moveCount; i++)
            {
                sampleOrder[i] = legalMoves[i];
                idxMap[i] = i;
                rootHintScores[i] = ScoreMoveHeuristically(ref beliefBoard, legalMoves[i], actingSide, realState.History, profile.UseAdvancedEval);
            }

            // 简单按启发式预排根节点顺序（保留原下标映射以便跨样本精准累加）
            for (int i = 0; i < moveCount - 1; i++)
            {
                int maxPos = i;
                for (int j = i + 1; j < moveCount; j++)
                {
                    if (rootHintScores[j] > rootHintScores[maxPos])
                        maxPos = j;
                }
                if (maxPos != i)
                {
                    (sampleOrder[i], sampleOrder[maxPos]) = (sampleOrder[maxPos], sampleOrder[i]);
                    (idxMap[i], idxMap[maxPos]) = (idxMap[maxPos], idxMap[i]);
                    (rootHintScores[i], rootHintScores[maxPos]) = (rootHintScores[maxPos], rootHintScores[i]);
                }
            }

            bool hasCompletedDepth = false;
            for (int depth = 1; depth <= searchDepth; depth++)
            {
                if (depth > 1 && ctx.Sw.ElapsedMilliseconds >= perSampleBudgetMs)
                    break;

                ctx.AllowAbort = depth > 1;
                ctx.Aborted = false;

                int alpha = -InfinityScore;
                const int beta = InfinityScore;
                int[] depthScores = new int[moveCount];

                for (int i = 0; i < moveCount; i++)
                {
                    if (ctx.AllowAbort && ctx.Sw.ElapsedMilliseconds >= perSampleBudgetMs)
                    {
                        ctx.Aborted = true;
                        break;
                    }

                    FastMove move = sampleOrder[i];
                    FastUndo undo = MakeMove(ref beliefBoard, move, out CombatOutcome outcome);

                    int score;
                    if (outcome == CombatOutcome.FlagCaptured)
                    {
                        score = FlagCaptureBaseScore - 1;
                    }
                    else
                    {
                        int childDepth = depth - 1;
                        if (profile.UsePvs && i > 0 && childDepth >= 1)
                        {
                            score = -Negamax(ref beliefBoard, childDepth, -alpha - 1, -alpha, oppSide, ply: 1, allowNull: true, isPv: false, prevMove: move, ctx);
                            if (!ctx.Aborted && score > alpha && score < beta)
                            {
                                score = -Negamax(ref beliefBoard, childDepth, -beta, -alpha, oppSide, ply: 1, allowNull: true, isPv: true, prevMove: move, ctx);
                            }
                        }
                        else
                        {
                            score = -Negamax(ref beliefBoard, childDepth, -beta, -alpha, oppSide, ply: 1, allowNull: true, isPv: i == 0, prevMove: move, ctx);
                        }
                    }

                    UnmakeMove(ref beliefBoard, undo);

                    if (ctx.Aborted)
                        break;

                    depthScores[idxMap[i]] = score;
                    if (score > alpha)
                        alpha = score;
                }

                if (!ctx.Aborted)
                {
                    lastCompletedScores = depthScores;
                    hasCompletedDepth = true;

                    // 把本层最优走法提到首位加速下一层迭代剪枝
                    int bestPos = 0;
                    int bestS = int.MinValue;
                    for (int i = 0; i < moveCount; i++)
                    {
                        int sc = depthScores[idxMap[i]];
                        if (sc > bestS)
                        {
                            bestS = sc;
                            bestPos = i;
                        }
                    }
                    if (bestPos > 0)
                    {
                        FastMove bm = sampleOrder[bestPos];
                        int bIdx = idxMap[bestPos];
                        for (int k = bestPos; k > 0; k--)
                        {
                            sampleOrder[k] = sampleOrder[k - 1];
                            idxMap[k] = idxMap[k - 1];
                        }
                        sampleOrder[0] = bm;
                        idxMap[0] = bIdx;
                    }

                    if (bestS >= FlagCaptureBaseScore - 100_000)
                        break;
                }
            }

            if (hasCompletedDepth)
            {
                for (int i = 0; i < moveCount; i++)
                {
                    totalScores[i] += lastCompletedScores[i];
                }
            }
        }

        int bestMoveIdx = 0;
        long bestTotal = long.MinValue;
        for (int i = 0; i < moveCount; i++)
        {
            long candidateScore = totalScores[i] + priorBias[i] * sampleCount;
            if (profile.NoiseRange > 0)
                candidateScore += _rng.Next(-profile.NoiseRange, profile.NoiseRange + 1);

            if (candidateScore > bestTotal)
            {
                bestTotal = candidateScore;
                bestMoveIdx = i;
            }
        }

        return legalMoves[bestMoveIdx].ToLegalMove();
    }

    private static int ComputeDarkTargetAdjustment(
        Piece?[,] realBoard,
        FastMove move,
        Side oppSide,
        bool oppFlagRevealed,
        bool useAdvancedEval)
    {
        if (!useAdvancedEval)
            return 0;

        Position toPos = SqToPos[move.To];
        Piece? realTarget = realBoard[toPos.Col, toPos.Row];
        if (realTarget == null)
            return 0;

        bool isVisible = realTarget.IsRevealedToOpponent || (realTarget.Type == PieceType.Flag && oppFlagRevealed);
        if (isVisible)
            return 0;

        // 仅依据公开信息（目标尚未亮明、是否动过、是否位于后两排雷区）决定试探与避险倾向，绝不读取 realTarget.Type
        Position fromPos = SqToPos[move.From];
        Piece attacker = realBoard[fromPos.Col, fromPos.Row]!;
        bool inOppMineZone = oppSide == Side.Player ? toPos.Row <= 1 : toPos.Row >= 10;

        if (!realTarget.HasMoved && inOppMineZone && attacker.Type is >= PieceType.Brigadier and <= PieceType.Commander)
            return -320;

        if (attacker.Type == PieceType.Sapper && !realTarget.HasMoved && inOppMineZone)
            return 95;

        if (attacker.Type is PieceType.Lieutenant or PieceType.Captain && !realTarget.HasMoved && !inOppMineZone)
            return 35;

        return 0;
    }

    /// <summary>
    /// 严格基于场上公开特征构建暗棋假设局面，确保 AI 不偷看对手未亮明暗棋。
    /// </summary>
    public static GameState CreateDeterminizedStateForAi(GameState realState, Random rng) =>
        CreateDeterminizedStateForSide(realState, Side.Computer, rng);

    /// <summary>
    /// 严格从指定执子视角出发，仅依赖公开信息（含历史排雷/司令碰撞/亮旗/同归记录）构建暗棋信念采样局面。
    /// </summary>
    public static GameState CreateDeterminizedStateForSide(GameState realState, Side perspectiveSide, Random rng)
    {
        Side oppSide = perspectiveSide.Opponent();
        bool oppFlagRevealed = oppSide == Side.Player ? realState.PlayerFlagRevealed : realState.ComputerFlagRevealed;

        var belief = new GameState
        {
            Mode = realState.Mode,
            IsDemoMode = realState.IsDemoMode,
            Difficulty = realState.Difficulty,
            PlayerFormation = realState.PlayerFormation,
            Phase = realState.Phase,
            CurrentTurn = realState.CurrentTurn,
            PlayerFlagRevealed = realState.PlayerFlagRevealed,
            ComputerFlagRevealed = realState.ComputerFlagRevealed,
            NoCaptureSteps = realState.NoCaptureSteps,
            TurnCount = realState.TurnCount,
            SavedCursor = realState.SavedCursor
        };

        var unknownOppPositions = new List<Position>();

        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                Piece? p = realState.Board[c, r];
                if (p == null) continue;

                if (p.Owner == perspectiveSide)
                {
                    belief.Board[c, r] = p.Clone();
                }
                else
                {
                    // 对方已公开亮明的棋子（如司令阵亡亮出的军旗）直接填入
                    if (p.IsRevealedToOpponent || (p.Type == PieceType.Flag && oppFlagRevealed))
                    {
                        belief.Board[c, r] = p.Clone();
                    }
                    else
                    {
                        // 记录公开行为特征，擦除真实 PieceType 后放入待采样列表
                        unknownOppPositions.Add(new Position(c, r));
                        belief.Board[c, r] = new Piece(
                            PieceType.Lieutenant,
                            oppSide,
                            isRevealedToOpponent: false,
                            isFaceUp: true,
                            hasMoved: p.HasMoved,
                            usedSapperRailTurn: p.UsedSapperRailTurn,
                            minKnownRank: p.MinKnownRank);
                    }
                }
            }
        }

        if (unknownOppPositions.Count == 0)
            return belief;

        // 准备候选池并严格依据己方可见战报事件扣减已知阵亡敌子
        var pool = new List<PieceType>(25);
        foreach (var (type, count) in DeploymentValidator.StandardPieceCounts)
        {
            for (int i = 0; i < count; i++) pool.Add(type);
        }

        if (oppFlagRevealed)
        {
            pool.Remove(PieceType.Flag);
            pool.Remove(PieceType.Commander);
        }

        foreach (MoveRecord rec in realState.History)
        {
            // 注意：暗棋模式下绝不直接从对手未亮明端读取敌方真实 PieceType；
            // 只读取 perspectiveSide 己方参战棋子类型与客观战果（Outcome / FlagRevealed）
            PieceType? ownInvolvedType = rec.MovingSide == perspectiveSide
                ? rec.AttackerType
                : rec.DefenderType;

            if (!ownInvolvedType.HasValue)
                continue;

            bool oppFlagWasJustRevealed = oppSide == Side.Player ? rec.PlayerFlagJustRevealed : rec.ComputerFlagJustRevealed;

            if (rec.MovingSide == perspectiveSide && rec.Outcome == CombatOutcome.MineDefused)
            {
                pool.Remove(PieceType.Mine);
            }
            else if (rec.Outcome == CombatOutcome.MutualDestruction)
            {
                if (ownInvolvedType.Value == PieceType.Commander && !oppFlagWasJustRevealed)
                {
                    // 己方司令同归但敌方未亮旗，说明敌方必为炸弹
                    if (!pool.Remove(PieceType.Bomb))
                        pool.Remove(PieceType.Mine);
                }
                else if (ownInvolvedType.Value is >= PieceType.Sapper and <= PieceType.General)
                {
                    if (!pool.Remove(ownInvolvedType.Value))
                        pool.Remove(PieceType.Bomb);
                }
            }
            else if ((rec.MovingSide == perspectiveSide && rec.Outcome == CombatOutcome.AttackerWon) ||
                     (rec.MovingSide == oppSide && rec.Outcome == CombatOutcome.DefenderWon))
            {
                // 己方胜出并消灭一个严格小于己方军衔的可动敌子
                RemoveOneSmallerMovableFromPool(pool, ownInvolvedType.Value, rng);
            }
        }

        // 1. 若有位于敌后两排且从未移动的棋子被我方司令撞击而存活（MinKnownRank >= 10），必定是地雷
        var remainingPositions = new List<Position>(unknownOppPositions.Count);
        foreach (Position pos in unknownOppPositions)
        {
            Piece stub = belief.Board[pos.Col, pos.Row]!;
            bool inMineZone = oppSide == Side.Player ? pos.Row <= 1 : pos.Row >= 10;

            if (stub.UsedSapperRailTurn && pool.Remove(PieceType.Sapper))
            {
                stub.Type = PieceType.Sapper;
            }
            else if (!stub.HasMoved && inMineZone && stub.MinKnownRank > (int)PieceType.Commander && pool.Remove(PieceType.Mine))
            {
                stub.Type = PieceType.Mine;
            }
            else
            {
                remainingPositions.Add(pos);
            }
        }

        // 2. 若对手尚未亮旗，将军旗分配给大本营里未动过的棋子之一
        if (!oppFlagRevealed && pool.Contains(PieceType.Flag))
        {
            var hqCandidates = remainingPositions
                .Where(pos => BoardTopology.GetTerrain(pos) == TerrainType.Headquarters && !belief.Board[pos.Col, pos.Row]!.HasMoved)
                .ToList();

            if (hqCandidates.Count > 0)
            {
                Position flagPos = hqCandidates[rng.Next(hqCandidates.Count)];
                belief.Board[flagPos.Col, flagPos.Row]!.Type = PieceType.Flag;
                pool.Remove(PieceType.Flag);
                remainingPositions.Remove(flagPos);
            }
        }

        // 3. 洗牌池内剩余棋子，并优先满足位置与已知最小军衔/地雷约束
        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }

        remainingPositions.Sort((a, b) =>
        {
            Piece pa = belief.Board[a.Col, a.Row]!;
            Piece pb = belief.Board[b.Col, b.Row]!;
            int scoreA = (pa.MinKnownRank * 10) + (pa.HasMoved ? 5 : 0);
            int scoreB = (pb.MinKnownRank * 10) + (pb.HasMoved ? 5 : 0);
            return scoreB.CompareTo(scoreA);
        });

        int frontlineRow = oppSide == Side.Player ? 5 : 6;
        foreach (Position pos in remainingPositions)
        {
            Piece stub = belief.Board[pos.Col, pos.Row]!;
            bool inMineZone = oppSide == Side.Player ? pos.Row <= 1 : pos.Row >= 10;
            int pickedIdx = -1;

            // 若后两排未移动格曾撞死过己方较高军衔（旅长及以上），大概率为地雷，优先匹配地雷
            if (!stub.HasMoved && inMineZone && stub.MinKnownRank >= (int)PieceType.MajorGeneral)
            {
                pickedIdx = pool.IndexOf(PieceType.Mine);
            }

            if (pickedIdx < 0)
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    PieceType candidate = pool[i];
                    if (candidate == PieceType.Flag) continue; // 军旗只可能在大本营未动格
                    if (candidate == PieceType.Mine)
                    {
                        // 只有从未移动过且在后两排雷区的格子才可能是地雷；且若曾挡住己方某子，地雷永远合法
                        if (stub.HasMoved || !inMineZone) continue;
                    }
                    else
                    {
                        if (stub.MinKnownRank > 0 &&
                            (candidate is < PieceType.Sapper or > PieceType.Commander || (int)candidate < stub.MinKnownRank))
                        {
                            continue;
                        }
                    }

                    if (candidate == PieceType.Bomb && !stub.HasMoved && pos.Row == frontlineRow) continue;

                    pickedIdx = i;
                    break;
                }
            }

            if (pickedIdx < 0 && pool.Count > 0)
            {
                pickedIdx = 0;
            }

            if (pickedIdx >= 0)
            {
                stub.Type = pool[pickedIdx];
                pool.RemoveAt(pickedIdx);
            }
        }

        return belief;
    }

    private static void RemoveOneSmallerMovableFromPool(List<PieceType> pool, PieceType victorType, Random rng)
    {
        if (victorType is <= PieceType.Sapper or > PieceType.Commander)
            return;

        var candidates = new List<int>(pool.Count);
        for (int i = 0; i < pool.Count; i++)
        {
            PieceType t = pool[i];
            if (t is >= PieceType.Sapper and <= PieceType.Commander && (int)t < (int)victorType)
                candidates.Add(i);
        }

        if (candidates.Count > 0)
        {
            int removeIdx = candidates[rng.Next(candidates.Count)];
            pool.RemoveAt(removeIdx);
        }
    }

    private LegalMove ChooseNoisyOnePlyMove(
        GameState state,
        ref FastBoard board,
        ReadOnlySpan<FastMove> moves,
        Side actingSide,
        DifficultyProfile profile)
    {
        int count = moves.Length;
        Span<(FastMove Move, int Score)> scored = stackalloc (FastMove, int)[count];

        for (int i = 0; i < count; i++)
        {
            FastMove m = moves[i];
            int s = ScoreMoveHeuristically(ref board, m, actingSide, state.History, profile.UseAdvancedEval);
            if (s < 900_000 && profile.NoiseRange > 0)
                s += _rng.Next(-profile.NoiseRange, profile.NoiseRange + 1);
            scored[i] = (m, s);
        }

        // 选择前 TopPool 个内随机抽取（用于工兵、排长低难度容错感）
        for (int i = 0; i < count - 1; i++)
        {
            int maxIdx = i;
            for (int j = i + 1; j < count; j++)
            {
                if (scored[j].Score > scored[maxIdx].Score)
                    maxIdx = j;
            }
            if (maxIdx != i)
                (scored[i], scored[maxIdx]) = (scored[maxIdx], scored[i]);
        }

        int pool = Math.Min(Math.Max(1, profile.TopPool), count);
        return scored[_rng.Next(pool)].Move.ToLegalMove();
    }

    private LegalMove ChooseSearchMove(
        GameState state,
        ref FastBoard board,
        ReadOnlySpan<FastMove> moves,
        DifficultyProfile profile,
        Side actingSide,
        out int bestEvalScore,
        int? depthOverride = null,
        int? budgetOverride = null)
    {
        int maxDepth = depthOverride ?? profile.SearchDepth;
        int timeBudgetMs = budgetOverride ?? profile.TimeBudgetMs;
        int moveCount = moves.Length;

        var ctx = new SearchContext
        {
            Sw = Stopwatch.StartNew(),
            TimeBudgetMs = timeBudgetMs,
            QuiescenceMaxDepth = profile.QuiescenceDepth,
            UseAdvancedEval = profile.UseAdvancedEval,
            UsePvs = profile.UsePvs,
            UsePruning = profile.UsePruning,
            Tt = profile.UseTt ? _tt : null,
            TtGen = profile.UseTt ? NextTtGeneration() : (byte)0,
            AllowAbort = false
        };

        ctx.PathHashes[0] = board.Hash;

        Span<FastMove> ordered = stackalloc FastMove[moveCount];
        Span<int> moveScores = stackalloc int[moveCount];
        for (int i = 0; i < moveCount; i++)
        {
            ordered[i] = moves[i];
            moveScores[i] = ScoreMoveHeuristically(ref board, moves[i], actingSide, state.History, profile.UseAdvancedEval);
        }
        SortMovesDescending(ordered, moveScores);

        FastMove bestMove = ordered[0];
        bestEvalScore = EvaluateFastBoard(ref board, actingSide, profile.UseAdvancedEval);

        int[] repeatPenalties = new int[moveCount];
        Span<FastMove> jitterMoves = stackalloc FastMove[moveCount];
        Span<int> jitterScores = stackalloc int[moveCount];

        for (int depth = 1; depth <= maxDepth; depth++)
        {
            if (depth > 1 && ctx.Sw.ElapsedMilliseconds >= ctx.TimeBudgetMs)
                break;

            for (int i = 0; i < moveCount; i++)
            {
                bool isCapture = board.Cells[ordered[i].To] != 0;
                repeatPenalties[i] = GetRepeatMovePenalty(ordered[i], state.History, actingSide, isCapture);
            }

            ctx.AllowAbort = depth > 1;
            ctx.Aborted = false;

            FastMove depthBestMove = ordered[0];
            int depthBestScore = int.MinValue + 1;
            int alpha = -InfinityScore;
            const int beta = InfinityScore;
            int collectedCount = 0;

            Side oppSide = actingSide.Opponent();
            for (int i = 0; i < moveCount; i++)
            {
                if (ctx.AllowAbort && ctx.Sw.ElapsedMilliseconds >= ctx.TimeBudgetMs)
                {
                    ctx.Aborted = true;
                    break;
                }

                FastMove move = ordered[i];
                FastUndo undo = MakeMove(ref board, move, out CombatOutcome outcome);

                int score;
                if (outcome == CombatOutcome.FlagCaptured)
                {
                    score = FlagCaptureBaseScore - 1;
                }
                else
                {
                    int childDepth = depth - 1;
                    if (profile.UsePvs && i > 0 && childDepth >= 1)
                    {
                        score = -Negamax(ref board, childDepth, -alpha - 1, -alpha, oppSide, ply: 1, allowNull: true, isPv: false, prevMove: move, ctx);
                        if (!ctx.Aborted && score > alpha && score < beta)
                        {
                            score = -Negamax(ref board, childDepth, -beta, -alpha, oppSide, ply: 1, allowNull: true, isPv: true, prevMove: move, ctx);
                        }
                    }
                    else
                    {
                        score = -Negamax(ref board, childDepth, -beta, -alpha, oppSide, ply: 1, allowNull: true, isPv: i == 0, prevMove: move, ctx);
                    }
                }

                UnmakeMove(ref board, undo);
                score -= repeatPenalties[i];

                if (ctx.Aborted)
                    break;

                if (profile.NoiseRange > 0)
                {
                    jitterMoves[collectedCount] = move;
                    jitterScores[collectedCount] = score;
                    collectedCount++;
                }

                if (score > depthBestScore)
                {
                    depthBestScore = score;
                    depthBestMove = move;
                }

                if (score > alpha)
                    alpha = score;

                if (depthBestScore >= FlagCaptureBaseScore - 100_000)
                    break;
            }

            if (!ctx.Aborted)
            {
                if (profile.NoiseRange > 0 && collectedCount > 0 && depthBestScore < 900_000)
                {
                    FastMove picked = depthBestMove;
                    int bestJittered = int.MinValue;
                    for (int i = 0; i < collectedCount; i++)
                    {
                        int cScore = jitterScores[i] + _rng.Next(-profile.NoiseRange, profile.NoiseRange + 1);
                        if (cScore > bestJittered)
                        {
                            bestJittered = cScore;
                            picked = jitterMoves[i];
                        }
                    }
                    bestMove = picked;
                }
                else
                {
                    bestMove = depthBestMove;
                }

                bestEvalScore = depthBestScore;

                // 将当前最优解挪到首位，加速下一轮深化搜索的 Alpha-Beta 剪枝
                for (int i = 1; i < moveCount; i++)
                {
                    if (ordered[i] == bestMove)
                    {
                        for (int k = i; k > 0; k--)
                            ordered[k] = ordered[k - 1];
                        ordered[0] = bestMove;
                        break;
                    }
                }

                if (depthBestScore >= FlagCaptureBaseScore - 100_000)
                    break;
            }
        }

        return bestMove.ToLegalMove();
    }

    private static int Negamax(
        ref FastBoard board,
        int depth,
        int alpha,
        int beta,
        Side side,
        int ply,
        bool allowNull,
        bool isPv,
        FastMove prevMove,
        SearchContext ctx)
    {
        if (ctx.AllowAbort && (++ctx.Nodes & 255) == 0 && ctx.Sw.ElapsedMilliseconds >= ctx.TimeBudgetMs)
        {
            ctx.Aborted = true;
            return 0;
        }

        if (ply >= MaxSearchPly)
            return EvaluateFastBoard(ref board, side, ctx.UseAdvancedEval);

        // 搜索树内部往返重复局面识别（防止大优局面无限兜圈，逆境则争取兜圈和棋）
        if (ply >= 2)
        {
            ulong curHash = board.Hash;
            for (int p = ply - 2; p >= 0; p -= 2)
            {
                if (ctx.PathHashes[p] == curHash)
                    return 0;
            }
        }

        ctx.PathHashes[ply] = board.Hash;

        if (depth <= 0)
        {
            return ctx.QuiescenceMaxDepth > 0
                ? Quiescence(ref board, ctx.QuiescenceMaxDepth, alpha, beta, side, ctx)
                : EvaluateFastBoard(ref board, side, ctx.UseAdvancedEval);
        }

        int origAlpha = alpha;
        ulong hash = board.Hash;
        bool hasTtMove = false;
        FastMove ttMove = default;

        if (ctx.Tt != null)
        {
            ref TtEntry slot = ref ctx.Tt[hash & TtMask];
            if (slot.Gen == ctx.TtGen && slot.Flag != TtFlag.Empty && slot.Key == hash)
            {
                if (slot.HasMove)
                {
                    hasTtMove = true;
                    ttMove = new FastMove(slot.MoveFrom, slot.MoveTo, slot.MoveIsRail);
                }

                if (!isPv && slot.Depth >= depth)
                {
                    int ttScore = DecodeTtScore(slot.Score, ply);
                    if (slot.Flag == TtFlag.Exact)
                        return ttScore;
                    if (slot.Flag == TtFlag.LowerBound && ttScore > alpha)
                        alpha = ttScore;
                    else if (slot.Flag == TtFlag.UpperBound && ttScore < beta)
                        beta = ttScore;

                    if (alpha >= beta)
                        return ttScore;
                }
            }
        }

        Side oppSide = side.Opponent();

        // 空着裁剪（Null-Move Pruning）：非 PV 且己方仍有充足可动子力、未直接临危时加速剪枝
        if (ctx.UsePruning && !isPv && allowNull && depth >= 3 && Math.Abs(beta) < 900_000)
        {
            int ownMovable = CountMovablePieces(ref board, side);
            if (ownMovable >= 4)
            {
                int staticEval = EvaluateFastBoard(ref board, side, ctx.UseAdvancedEval);
                if (staticEval >= beta)
                {
                    board.Hash ^= ZobristComputerTurn;
                    int r = depth >= 6 ? 3 : 2;
                    int nullScore = -Negamax(ref board, depth - 1 - r, -beta, -beta + 1, oppSide, ply + 1, allowNull: false, isPv: false, prevMove: default, ctx);
                    board.Hash ^= ZobristComputerTurn;

                    if (ctx.Aborted)
                        return 0;
                    if (nullScore >= beta)
                        return beta;
                }
            }
        }

        Span<FastMove> moveBuf = stackalloc FastMove[256];
        int moveCount = GenerateAllFastMoves(ref board, side, moveBuf);
        if (moveCount == 0)
            return -1_000_000 + ply * 10;

        Span<FastMove> ordered = moveBuf[..moveCount];
        Span<int> sortScores = stackalloc int[moveCount];
        OrderMovesInPlace(ref board, ordered, sortScores, side, prevMove, hasTtMove, ttMove, ctx, ply);

        int best = int.MinValue + 1;
        FastMove bestLocalMove = ordered[0];

        for (int i = 0; i < moveCount; i++)
        {
            FastMove move = ordered[i];
            bool isCapture = board.Cells[move.To] != 0;
            FastUndo undo = MakeMove(ref board, move, out CombatOutcome outcome);

            int val;
            if (outcome == CombatOutcome.FlagCaptured)
            {
                val = FlagCaptureBaseScore - ply;
            }
            else
            {
                int nextDepth = depth - 1;
                if (ctx.UsePvs && i > 0)
                {
                    int reduction = 0;
                    if (ctx.UsePruning &&
                        !isCapture &&
                        depth >= 3 &&
                        i >= 4 &&
                        alpha > -900_000 &&
                        !IsThroatCampSq[move.To])
                    {
                        reduction = (depth >= 6 && i >= 10) ? 2 : 1;
                    }

                    int reducedDepth = Math.Max(0, nextDepth - reduction);
                    val = -Negamax(ref board, reducedDepth, -alpha - 1, -alpha, oppSide, ply + 1, allowNull: true, isPv: false, prevMove: move, ctx);

                    if (!ctx.Aborted && reduction > 0 && val > alpha)
                    {
                        val = -Negamax(ref board, nextDepth, -alpha - 1, -alpha, oppSide, ply + 1, allowNull: true, isPv: false, prevMove: move, ctx);
                    }

                    if (!ctx.Aborted && isPv && val > alpha && val < beta)
                    {
                        val = -Negamax(ref board, nextDepth, -beta, -alpha, oppSide, ply + 1, allowNull: true, isPv: true, prevMove: move, ctx);
                    }
                }
                else
                {
                    val = -Negamax(ref board, nextDepth, -beta, -alpha, oppSide, ply + 1, allowNull: true, isPv: isPv && i == 0, prevMove: move, ctx);
                }
            }

            UnmakeMove(ref board, undo);

            if (ctx.Aborted)
                return 0;

            if (val > best)
            {
                best = val;
                bestLocalMove = move;
            }

            if (val > alpha)
                alpha = val;

            if (alpha >= beta)
            {
                if (!isCapture)
                {
                    RecordKillerCounterAndHistory(ctx, ply, prevMove, move, depth);
                }
                break;
            }
        }

        if (ctx.Tt != null && !ctx.Aborted)
        {
            TtFlag flag = best <= origAlpha
                ? TtFlag.UpperBound
                : best >= beta ? TtFlag.LowerBound : TtFlag.Exact;

            ctx.Tt[hash & TtMask] = new TtEntry
            {
                Key = hash,
                Depth = (byte)Math.Min(depth, 255),
                Score = EncodeTtScore(best, ply),
                Flag = flag,
                Gen = ctx.TtGen,
                HasMove = true,
                MoveFrom = bestLocalMove.From,
                MoveTo = bestLocalMove.To,
                MoveIsRail = bestLocalMove.IsRailMove
            };
        }

        return best;
    }

    private static int Quiescence(
        ref FastBoard board,
        int qDepth,
        int alpha,
        int beta,
        Side side,
        SearchContext ctx)
    {
        if (ctx.AllowAbort && (++ctx.Nodes & 255) == 0 && ctx.Sw.ElapsedMilliseconds >= ctx.TimeBudgetMs)
        {
            ctx.Aborted = true;
            return 0;
        }

        int standPat = EvaluateFastBoard(ref board, side, ctx.UseAdvancedEval);
        if (standPat >= beta)
            return beta;
        if (standPat > alpha)
            alpha = standPat;
        if (qDepth <= 0)
            return standPat;

        Span<FastMove> moveBuf = stackalloc FastMove[256];
        int totalMoves = GenerateAllFastMoves(ref board, side, moveBuf);

        Span<FastMove> captures = stackalloc FastMove[64];
        Span<int> capScores = stackalloc int[64];
        int capCount = 0;

        for (int i = 0; i < totalMoves; i++)
        {
            FastMove move = moveBuf[i];
            byte dst = board.Cells[move.To];
            if (dst == 0)
                continue;

            byte atk = board.Cells[move.From];
            CombatOutcome outcome = ResolveFastCombat(atk, dst, out bool atkSurvives, out _);

            // 静态延伸排除明显送死攻击，但保留夺旗/排雷/赢吃及“以小换高价值子或炸弹”的同归战术
            if (outcome is CombatOutcome.DefenderWon or CombatOutcome.HitMineDied)
                continue;

            PieceType atkType = CellPieceType(atk);
            PieceType defType = CellPieceType(dst);
            int atkVal = atkType.GetBaseValue();
            int defVal = defType.GetBaseValue();

            if (outcome == CombatOutcome.MutualDestruction &&
                defType != PieceType.Mine &&
                defVal + 100 < atkVal &&
                defType != PieceType.Bomb)
            {
                continue;
            }

            int orderScore = outcome switch
            {
                CombatOutcome.FlagCaptured => 1_000_000,
                CombatOutcome.MineDefused => 6000,
                CombatOutcome.AttackerWon => 3000 + defVal - atkVal / 10,
                CombatOutcome.MutualDestruction => 1500 + defVal - atkVal,
                _ => 0
            };

            if (!board.IsFlipStyle &&
                defType != PieceType.Flag &&
                atkSurvives &&
                SqTerrain[move.To] == TerrainType.Headquarters)
            {
                orderScore -= atkVal;
            }

            if (capCount < captures.Length)
            {
                captures[capCount] = move;
                capScores[capCount] = orderScore;
                capCount++;
            }
        }

        if (capCount == 0)
            return standPat;

        SortMovesDescending(captures[..capCount], capScores[..capCount]);
        Side oppSide = side.Opponent();

        for (int i = 0; i < capCount; i++)
        {
            FastUndo undo = MakeMove(ref board, captures[i], out CombatOutcome outcome);

            int score = outcome == CombatOutcome.FlagCaptured
                ? FlagCaptureBaseScore - 32
                : -Quiescence(ref board, qDepth - 1, -beta, -alpha, oppSide, ctx);

            UnmakeMove(ref board, undo);

            if (ctx.Aborted)
                return 0;

            if (score >= beta)
                return beta;
            if (score > alpha)
                alpha = score;
        }

        return alpha;
    }

    private static int GenerateAllFastMoves(ref FastBoard board, Side side, Span<FastMove> buffer)
    {
        int count = 0;
        bool isFlipStyle = board.IsFlipStyle;
        int oppMines = side == Side.Player ? board.ComputerMines : board.PlayerMines;
        Span<byte> bfsQueue = stackalloc byte[BoardSquares];

        for (byte fromSq = 0; fromSq < BoardSquares; fromSq++)
        {
            byte cell = board.Cells[fromSq];
            if (cell == 0 || (cell & 0x20) == 0 || CellOwner(cell) != side)
                continue;

            PieceType type = CellPieceType(cell);
            if (!PieceCanEverMove(type))
                continue;

            if (!isFlipStyle && SqTerrain[fromSq] == TerrainType.Headquarters)
                continue;

            ulong addedMask = 0UL;

            // 1. 一步直连（公路/行营斜线/铁路一步）
            byte[] adjs = AdjNeighbors[fromSq];
            for (int i = 0; i < adjs.Length; i++)
            {
                byte toSq = adjs[i];
                byte dst = board.Cells[toSq];
                if (dst == 0 || CanAttackOccupied(dst, toSq, side, isFlipStyle, oppMines))
                {
                    addedMask |= 1UL << toSq;
                    if (count < buffer.Length)
                        buffer[count++] = new FastMove(fromSq, toSq, IsAdjRail[fromSq, toSq]);
                }
            }

            // 2. 铁路多格机动
            if (SqTerrain[fromSq] == TerrainType.Rail)
            {
                if (type == PieceType.Sapper)
                {
                    ulong visitedMask = 1UL << fromSq;
                    int head = 0;
                    int tail = 0;
                    bfsQueue[tail++] = fromSq;

                    while (head < tail)
                    {
                        byte cur = bfsQueue[head++];
                        byte[] railNbs = RailOrthNeighbors[cur];
                        for (int i = 0; i < railNbs.Length; i++)
                        {
                            byte next = railNbs[i];
                            ulong bit = 1UL << next;
                            if ((visitedMask & bit) != 0)
                                continue;
                            visitedMask |= bit;

                            byte dst = board.Cells[next];
                            if (dst == 0)
                            {
                                if ((addedMask & bit) == 0 && count < buffer.Length)
                                {
                                    addedMask |= bit;
                                    buffer[count++] = new FastMove(fromSq, next, true);
                                }
                                bfsQueue[tail++] = next;
                            }
                            else if (CanAttackOccupied(dst, next, side, isFlipStyle, oppMines))
                            {
                                if ((addedMask & bit) == 0 && count < buffer.Length)
                                {
                                    addedMask |= bit;
                                    buffer[count++] = new FastMove(fromSq, next, true);
                                }
                            }
                        }
                    }
                }
                else
                {
                    byte[][] rays = StraightRailRays[fromSq];
                    for (int r = 0; r < rays.Length; r++)
                    {
                        byte[] ray = rays[r];
                        for (int k = 0; k < ray.Length; k++)
                        {
                            byte next = ray[k];
                            byte dst = board.Cells[next];
                            ulong bit = 1UL << next;

                            if (dst == 0)
                            {
                                if ((addedMask & bit) == 0 && count < buffer.Length)
                                {
                                    addedMask |= bit;
                                    buffer[count++] = new FastMove(fromSq, next, true);
                                }
                            }
                            else
                            {
                                if (CanAttackOccupied(dst, next, side, isFlipStyle, oppMines) &&
                                    (addedMask & bit) == 0 &&
                                    count < buffer.Length)
                                {
                                    addedMask |= bit;
                                    buffer[count++] = new FastMove(fromSq, next, true);
                                }
                                break;
                            }
                        }
                    }
                }
            }
        }

        return count;
    }

    private static bool CanAttackOccupied(byte dst, int toSq, Side movingSide, bool isFlipStyle, int oppMines)
    {
        if ((dst & 0x20) == 0)
            return false;
        if (CellOwner(dst) == movingSide)
            return false;
        if (SqTerrain[toSq] == TerrainType.Camp)
            return false;
        if (isFlipStyle && CellPieceType(dst) == PieceType.Flag && oppMines > 0)
            return false;
        return true;
    }

    private static int CountMovablePieces(ref FastBoard board, Side side)
    {
        int count = 0;
        for (int sq = 0; sq < BoardSquares; sq++)
        {
            byte cell = board.Cells[sq];
            if (cell == 0 || (cell & 0x20) == 0 || CellOwner(cell) != side)
                continue;
            if (!PieceCanEverMove(CellPieceType(cell)))
                continue;
            if (!board.IsFlipStyle && SqTerrain[sq] == TerrainType.Headquarters)
                continue;
            count++;
        }
        return count;
    }

    private static void OrderMovesInPlace(
        ref FastBoard board,
        Span<FastMove> moves,
        Span<int> sortScores,
        Side side,
        FastMove prevMove,
        bool hasTtMove,
        FastMove ttMove,
        SearchContext ctx,
        int ply)
    {
        bool checkKillers = ply >= 0 && ply < MaxSearchPly;
        bool hasPrev = prevMove.From != prevMove.To;
        bool hasCounter = hasPrev && ctx.HasCounter[prevMove.From, prevMove.To];
        FastMove counterMove = hasCounter ? ctx.CounterMoves[prevMove.From, prevMove.To] : default;

        for (int i = 0; i < moves.Length; i++)
        {
            FastMove move = moves[i];
            int score;
            if (hasTtMove && move == ttMove)
            {
                score = 50_000_000;
            }
            else
            {
                score = ScoreMoveHeuristically(ref board, move, side, null, ctx.UseAdvancedEval);
                if (board.Cells[move.To] == 0)
                {
                    if (checkKillers)
                    {
                        if (ctx.HasKiller[ply, 0] && ctx.Killers[ply, 0] == move)
                            score += 9000;
                        else if (ctx.HasKiller[ply, 1] && ctx.Killers[ply, 1] == move)
                            score += 7000;
                    }

                    if (hasCounter && move == counterMove)
                        score += 5500;

                    score += Math.Min(4000, ctx.History[move.From, move.To]);
                }
            }
            sortScores[i] = score;
        }

        SortMovesDescending(moves, sortScores);
    }

    private static void SortMovesDescending(Span<FastMove> moves, Span<int> scores)
    {
        for (int i = 0; i < moves.Length - 1; i++)
        {
            int bestIdx = i;
            int bestScore = scores[i];
            for (int j = i + 1; j < moves.Length; j++)
            {
                if (scores[j] > bestScore)
                {
                    bestScore = scores[j];
                    bestIdx = j;
                }
            }
            if (bestIdx != i)
            {
                (moves[i], moves[bestIdx]) = (moves[bestIdx], moves[i]);
                (scores[i], scores[bestIdx]) = (scores[bestIdx], scores[i]);
            }
        }
    }

    private static void RecordKillerCounterAndHistory(
        SearchContext ctx,
        int ply,
        FastMove prevMove,
        FastMove move,
        int depth)
    {
        if (ply >= 0 && ply < MaxSearchPly)
        {
            if (!ctx.HasKiller[ply, 0] || ctx.Killers[ply, 0] != move)
            {
                if (ctx.HasKiller[ply, 0])
                {
                    ctx.Killers[ply, 1] = ctx.Killers[ply, 0];
                    ctx.HasKiller[ply, 1] = true;
                }
                ctx.Killers[ply, 0] = move;
                ctx.HasKiller[ply, 0] = true;
            }
        }

        if (prevMove.From != prevMove.To)
        {
            ctx.CounterMoves[prevMove.From, prevMove.To] = move;
            ctx.HasCounter[prevMove.From, prevMove.To] = true;
        }

        int bonus = depth * depth * 12;
        ctx.History[move.From, move.To] = Math.Min(100_000, ctx.History[move.From, move.To] + bonus);
    }

    private static int ScoreMoveHeuristically(
        ref FastBoard board,
        FastMove move,
        Side side,
        List<MoveRecord>? history,
        bool useAdvancedEval)
    {
        byte atk = board.Cells[move.From];
        byte dst = board.Cells[move.To];
        PieceType atkType = CellPieceType(atk);
        int score = 0;

        if (dst != 0)
        {
            PieceType defType = CellPieceType(dst);
            CombatOutcome outcome = ResolveFastCombat(atk, dst, out bool atkSurvives, out _);
            int atkVal = atkType.GetBaseValue();
            int defVal = defType.GetBaseValue();

            score += outcome switch
            {
                CombatOutcome.FlagCaptured => 1_000_000,
                CombatOutcome.MineDefused => 5500,
                CombatOutcome.AttackerWon => 2200 + defVal - atkVal / 10,
                CombatOutcome.MutualDestruction =>
                    atkType == PieceType.Bomb
                        ? (defVal >= 800 ? 1500 : defVal >= 600 ? 1100 : defType == PieceType.Mine ? 450 : -450)
                        : (defVal >= atkVal ? 420 : -260),
                CombatOutcome.HitMineDied => -atkVal - 1400,
                CombatOutcome.DefenderWon => -atkVal - 1100,
                _ => 0
            };

            // 非翻棋模式下除夺旗外，高子力主动进入大本营会被永久锁死
            if (useAdvancedEval &&
                !board.IsFlipStyle &&
                defType != PieceType.Flag &&
                atkSurvives &&
                SqTerrain[move.To] == TerrainType.Headquarters)
            {
                score -= atkVal * 9 / 10;
            }
        }
        else
        {
            if (useAdvancedEval &&
                !board.IsFlipStyle &&
                SqTerrain[move.To] == TerrainType.Headquarters)
            {
                score -= atkType.GetBaseValue();
            }

            TerrainType toTerrain = SqTerrain[move.To];

            if (useAdvancedEval && atkType == PieceType.Bomb)
            {
                if (toTerrain == TerrainType.Camp)
                    score += 180;
                else if (toTerrain == TerrainType.Rail)
                    score -= 140;
            }

            if (board.IsFlipStyle)
            {
                if (toTerrain == TerrainType.Camp) score += 60;
                if (move.IsRailMove) score += 35;

                int oppMines = side == Side.Player ? board.ComputerMines : board.PlayerMines;
                int toCol = SqCol[move.To];
                int toRow = SqRow[move.To];

                for (int sq = 0; sq < BoardSquares; sq++)
                {
                    byte other = board.Cells[sq];
                    if (other == 0 || (other & 0x20) == 0 || CellOwner(other) == side)
                        continue;

                    PieceType otherType = CellPieceType(other);
                    int dist = Math.Abs(toCol - SqCol[sq]) + Math.Abs(toRow - SqRow[sq]);
                    if (otherType == PieceType.Flag && oppMines == 0)
                        score += (16 - dist) * 16;
                    else if (atkType == PieceType.Sapper && otherType == PieceType.Mine)
                        score += (16 - dist) * 12;
                    else if (otherType is >= PieceType.Sapper and <= PieceType.Commander && (int)atkType > (int)otherType)
                        score += (16 - dist) * 4;
                }
            }
            else
            {
                int fromRow = SqRow[move.From];
                int toRow = SqRow[move.To];
                int toCol = SqCol[move.To];
                int advance = side == Side.Computer ? (fromRow - toRow) * 16 : (toRow - fromRow) * 16;
                score += advance;

                if (toTerrain == TerrainType.Camp)
                    score += IsThroatCampSq[move.To] ? 85 : 50;
                if (move.IsRailMove)
                    score += 22;

                if (atkType is >= PieceType.Major and <= PieceType.Commander)
                {
                    Position[] enemyHqs = BoardTopology.GetHeadquarters(side.Opponent());
                    int minDist = Math.Min(
                        Math.Abs(toCol - enemyHqs[0].Col) + Math.Abs(toRow - enemyHqs[0].Row),
                        Math.Abs(toCol - enemyHqs[1].Col) + Math.Abs(toRow - enemyHqs[1].Row));
                    score += (16 - minDist) * 7;
                }
            }
        }

        if (history != null)
        {
            score -= GetRepeatMovePenalty(move, history, side, isCapture: dst != 0);
        }

        return score;
    }

    private static int GetRepeatMovePenalty(FastMove move, List<MoveRecord> history, Side actingSide, bool isCapture)
    {
        if (isCapture)
            return 0;

        Position fromPos = SqToPos[move.From];
        Position toPos = SqToPos[move.To];
        int checkedCount = 0;
        int penalty = 0;

        for (int i = history.Count - 1; i >= 0 && checkedCount < 8; i--)
        {
            MoveRecord rec = history[i];
            if (rec.MovingSide != actingSide)
                continue;
            checkedCount++;

            if (rec.Outcome != CombatOutcome.MovedEmpty)
                break;

            if (rec.From == toPos && rec.To == fromPos)
            {
                penalty += checkedCount == 1 ? 180 : 240;
            }
            else if (rec.From == fromPos && rec.To == toPos)
            {
                penalty += 110;
            }
        }
        return penalty;
    }

    private static int EvaluateFastBoard(ref FastBoard board, Side perspective, bool useAdvancedEval)
    {
        int playerScore = 0;
        int computerScore = 0;
        int playerMines = 0;
        int computerMines = 0;
        int playerSappers = 0;
        int computerSappers = 0;
        int playerBombs = 0;
        int computerBombs = 0;
        bool playerHasHighRank = false;
        bool computerHasHighRank = false;
        int playerMaxRank = 0;
        int computerMaxRank = 0;
        int playerFlagSq = -1;
        int computerFlagSq = -1;

        Span<int> playerRanks = stackalloc int[10];
        Span<int> computerRanks = stackalloc int[10];

        bool ignoreFaceDown = board.Mode == GameMode.Flip;

        for (int sq = 0; sq < BoardSquares; sq++)
        {
            byte cell = board.Cells[sq];
            if (cell == 0) continue;
            if (ignoreFaceDown && (cell & 0x20) == 0) continue;

            PieceType pt = CellPieceType(cell);
            Side owner = CellOwner(cell);

            if (owner == Side.Player)
            {
                if (pt == PieceType.Mine) playerMines++;
                else if (pt == PieceType.Flag) playerFlagSq = sq;
                else if (pt == PieceType.Bomb) playerBombs++;
                else if (pt is >= PieceType.Sapper and <= PieceType.Commander)
                {
                    int rank = (int)pt;
                    playerRanks[rank]++;
                    if (pt == PieceType.Sapper) playerSappers++;
                    if (pt is PieceType.Commander or PieceType.General) playerHasHighRank = true;
                    if (rank > playerMaxRank) playerMaxRank = rank;
                }
            }
            else
            {
                if (pt == PieceType.Mine) computerMines++;
                else if (pt == PieceType.Flag) computerFlagSq = sq;
                else if (pt == PieceType.Bomb) computerBombs++;
                else if (pt is >= PieceType.Sapper and <= PieceType.Commander)
                {
                    int rank = (int)pt;
                    computerRanks[rank]++;
                    if (pt == PieceType.Sapper) computerSappers++;
                    if (pt is PieceType.Commander or PieceType.General) computerHasHighRank = true;
                    if (rank > computerMaxRank) computerMaxRank = rank;
                }
            }
        }

        // 统计双方高官阶阶梯后缀和，识别单子无敌手压制链（绝对主宰与次级主宰）
        Span<int> playerStrictlyHigher = stackalloc int[10];
        Span<int> computerStrictlyHigher = stackalloc int[10];
        if (useAdvancedEval)
        {
            int pAcc = 0;
            int cAcc = 0;
            for (int r = 9; r >= 1; r--)
            {
                playerStrictlyHigher[r] = pAcc;
                computerStrictlyHigher[r] = cAcc;
                pAcc += playerRanks[r];
                cAcc += computerRanks[r];
            }
        }

        bool isFlipStyle = board.IsFlipStyle;

        for (int sq = 0; sq < BoardSquares; sq++)
        {
            byte cell = board.Cells[sq];
            if (cell == 0) continue;
            if (ignoreFaceDown && (cell & 0x20) == 0) continue;

            PieceType pt = CellPieceType(cell);
            Side owner = CellOwner(cell);
            TerrainType terrain = SqTerrain[sq];
            int c = SqCol[sq];
            int r = SqRow[sq];
            bool isPlayer = owner == Side.Player;

            int enemyMines = isPlayer ? computerMines : playerMines;
            int ownSappers = isPlayer ? playerSappers : computerSappers;
            int enemyBombs = isPlayer ? computerBombs : playerBombs;
            bool enemyHasHighRank = isPlayer ? computerHasHighRank : playerHasHighRank;

            int val = pt.GetBaseValue();

            if (useAdvancedEval)
            {
                // 1. 炸弹进退纪律：留炸护阵/威慑顶将，严防露营铁路上被敌方小兵白白引爆
                if (pt == PieceType.Bomb)
                {
                    val = enemyHasHighRank
                        ? 700
                        : (enemyMines > 0 && ownSappers == 0 ? 720 : 440);

                    if (terrain == TerrainType.Camp)
                        val += 135;
                    else if (terrain == TerrainType.Rail)
                        val -= (c == 0 || c == 4 || IsFrontlineRow[sq]) ? 230 : 160;
                    else if (terrain == TerrainType.Station)
                        val -= 40;
                }
                else if (pt == PieceType.Mine)
                {
                    val += 35;
                    if (terrain == TerrainType.Headquarters)
                        val += 40;
                }
                else if (!isFlipStyle && PieceCanEverMove(pt) && terrain == TerrainType.Headquarters)
                {
                    // 非翻棋大本营锁死惩罚：大本营内非旗非雷可动子丧失全部机动权
                    val /= 10;
                }
                else if (PieceCanEverMove(pt))
                {
                    // 2. 动态军衔压制链评估：全盘无更高对手的最高军官拥有统治权
                    int rank = (int)pt;
                    if (rank is >= 1 and <= 9)
                    {
                        int oppHigher = isPlayer ? computerStrictlyHigher[rank] : playerStrictlyHigher[rank];
                        int oppSame = isPlayer ? computerRanks[rank] : playerRanks[rank];
                        if (oppHigher == 0 && oppSame == 0)
                        {
                            val += enemyBombs == 0 ? 900 : (enemyBombs == 1 ? 450 : 250);
                        }
                        else if (oppHigher == 0 && oppSame > 0)
                        {
                            val += 170;
                        }
                        else if (oppHigher == 1)
                        {
                            val += enemyBombs == 0 ? 200 : 105;
                        }
                    }

                    // 3. 工兵（唯一拆弹兼铁路全图拐弯兵种）专项保护
                    if (pt == PieceType.Sapper)
                    {
                        if (enemyMines > 0)
                        {
                            val += ownSappers == 1 ? 560 : (ownSappers == 2 ? 250 : 140);
                        }
                        if (terrain == TerrainType.Camp)
                            val += 60;
                        else if (IsFrontlineRow[sq])
                            val -= 50;
                    }

                    // 4. 关键行营与铁道战略控制
                    if (terrain == TerrainType.Camp)
                    {
                        if (isPlayer)
                            val += (r == 9 ? 135 : (r == 2 ? 65 : 75));
                        else
                            val += (r == 2 ? 135 : (r == 9 ? 65 : 75));
                    }

                    if (terrain == TerrainType.Rail && (c == 0 || c == 4) && rank >= (int)PieceType.Major)
                    {
                        val += 28;
                    }

                    if (!isFlipStyle)
                    {
                        int progress = isPlayer ? r : (11 - r);
                        val += progress * 6;
                    }

                    // 5. 敌方军旗咽喉紧逼与夺旗势能
                    int oppFlagSq = isPlayer ? computerFlagSq : playerFlagSq;
                    if (oppFlagSq >= 0 && !(board.IsFlipStyle && enemyMines > 0))
                    {
                        int oppFlagCol = SqCol[oppFlagSq];
                        int oppFlagRow = SqRow[oppFlagSq];
                        int distToFlag = Math.Abs(c - oppFlagCol) + Math.Abs(r - oppFlagRow);
                        if (distToFlag <= 3)
                            val += (4 - distToFlag) * 60;

                        int throatRow = oppFlagRow == 0 ? 1 : 10;
                        if (c == oppFlagCol && r == throatRow)
                            val += 280;
                    }

                    // 6. 敌营伏击警戒（暴露在持有更强军官或炸弹的敌营邻格）
                    if (terrain != TerrainType.Camp)
                    {
                        byte[] nbs = AdjNeighbors[sq];
                        for (int n = 0; n < nbs.Length; n++)
                        {
                            byte nbSq = nbs[n];
                            if (SqTerrain[nbSq] != TerrainType.Camp) continue;
                            byte nbCell = board.Cells[nbSq];
                            if (nbCell == 0 || (nbCell & 0x20) == 0 || CellOwner(nbCell) == owner) continue;

                            PieceType nbType = CellPieceType(nbCell);
                            if (nbType == PieceType.Bomb ||
                                (nbType is >= PieceType.Sapper and <= PieceType.Commander && (int)nbType >= rank))
                            {
                                val -= val / 5;
                                break;
                            }
                        }
                    }
                }
            }
            else
            {
                if (pt == PieceType.Sapper && enemyMines > 0) val += 140;
                if (terrain == TerrainType.Camp && PieceCanEverMove(pt)) val += 30;
                if (!isFlipStyle && PieceCanEverMove(pt))
                {
                    int progress = isPlayer ? r : (11 - r);
                    val += progress * 5;
                }
                if (pt == PieceType.Mine) val += 30;
            }

            if (isPlayer)
                playerScore += val;
            else
                computerScore += val;
        }

        if (useAdvancedEval)
        {
            if (computerMines > 0 && playerSappers == 0)
                computerScore += computerMines >= 2 ? 420 : 280;
            if (playerMines > 0 && computerSappers == 0)
                playerScore += playerMines >= 2 ? 420 : 280;

            if (computerMaxRank > playerMaxRank)
                computerScore += 180;
            else if (playerMaxRank > computerMaxRank)
                playerScore += 180;

            // 我方军旗咽喉警报（敌子直扑旗门一格内）
            if (playerFlagSq >= 0)
            {
                int throatSq = Position.BoardCols + SqCol[playerFlagSq]; // row 1
                byte occ = board.Cells[throatSq];
                if (occ != 0 && (occ & 0x20) != 0 && CellOwner(occ) == Side.Computer && PieceCanEverMove(CellPieceType(occ)))
                    computerScore += 280;
            }
            if (computerFlagSq >= 0)
            {
                int throatSq = 10 * Position.BoardCols + SqCol[computerFlagSq]; // row 10
                byte occ = board.Cells[throatSq];
                if (occ != 0 && (occ & 0x20) != 0 && CellOwner(occ) == Side.Player && PieceCanEverMove(CellPieceType(occ)))
                    playerScore += 280;
            }
        }
        else
        {
            if (computerMines > 0 && playerSappers == 0) computerScore += 250;
            if (playerMines > 0 && computerSappers == 0) playerScore += 250;
        }

        int diff = computerScore - playerScore;
        return perspective == Side.Computer ? diff : -diff;
    }

    private static CombatOutcome ResolveFastCombat(
        byte atkCell,
        byte defCell,
        out bool attackerSurvived,
        out bool defenderSurvived)
    {
        PieceType atk = CellPieceType(atkCell);
        PieceType def = CellPieceType(defCell);

        if (def == PieceType.Flag)
        {
            attackerSurvived = true;
            defenderSurvived = false;
            return CombatOutcome.FlagCaptured;
        }

        if (atk == PieceType.Bomb || def == PieceType.Bomb)
        {
            attackerSurvived = false;
            defenderSurvived = false;
            return CombatOutcome.MutualDestruction;
        }

        if (def == PieceType.Mine)
        {
            if (atk == PieceType.Sapper)
            {
                attackerSurvived = true;
                defenderSurvived = false;
                return CombatOutcome.MineDefused;
            }

            attackerSurvived = false;
            defenderSurvived = true;
            return CombatOutcome.HitMineDied;
        }

        if ((int)atk > (int)def)
        {
            attackerSurvived = true;
            defenderSurvived = false;
            return CombatOutcome.AttackerWon;
        }

        if ((int)atk < (int)def)
        {
            attackerSurvived = false;
            defenderSurvived = true;
            return CombatOutcome.DefenderWon;
        }

        attackerSurvived = false;
        defenderSurvived = false;
        return CombatOutcome.MutualDestruction;
    }

    private static FastUndo MakeMove(ref FastBoard board, FastMove move, out CombatOutcome outcome)
    {
        byte atk = board.Cells[move.From];
        byte def = board.Cells[move.To];

        var undo = new FastUndo
        {
            From = move.From,
            To = move.To,
            AttackerCell = atk,
            DefenderCell = def,
            OldHash = board.Hash,
            OldPlayerMines = board.PlayerMines,
            OldComputerMines = board.ComputerMines
        };

        board.Cells[move.From] = 0;
        board.Hash ^= ZobristCell[move.From, atk];

        if (def == 0)
        {
            board.Cells[move.To] = atk;
            board.Hash ^= ZobristCell[move.To, atk];
            board.Hash ^= ZobristComputerTurn;
            outcome = CombatOutcome.MovedEmpty;
            return undo;
        }

        board.Hash ^= ZobristCell[move.To, def];
        outcome = ResolveFastCombat(atk, def, out bool atkSurvived, out bool defSurvived);

        byte resultCell = atkSurvived ? atk : defSurvived ? def : (byte)0;
        if (CellPieceType(def) == PieceType.Mine && !defSurvived)
        {
            if (CellOwner(def) == Side.Player) board.PlayerMines--;
            else board.ComputerMines--;
        }

        board.Cells[move.To] = resultCell;
        if (resultCell != 0)
            board.Hash ^= ZobristCell[move.To, resultCell];

        board.Hash ^= ZobristComputerTurn;
        return undo;
    }

    private static void UnmakeMove(ref FastBoard board, FastUndo undo)
    {
        board.Cells[undo.From] = undo.AttackerCell;
        board.Cells[undo.To] = undo.DefenderCell;
        board.Hash = undo.OldHash;
        board.PlayerMines = undo.OldPlayerMines;
        board.ComputerMines = undo.OldComputerMines;
    }

    private static int EncodeTtScore(int score, int ply)
    {
        if (score > 1_000_000) return score + ply;
        if (score < -1_000_000) return score - ply;
        return score;
    }

    private static int DecodeTtScore(int score, int ply)
    {
        if (score > 1_000_000) return score - ply;
        if (score < -1_000_000) return score + ply;
        return score;
    }
}
