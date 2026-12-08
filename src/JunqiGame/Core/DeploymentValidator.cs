namespace JunqiGame.Core;

public static class DeploymentValidator
{
    public static readonly IReadOnlyDictionary<PieceType, int> StandardPieceCounts =
        new Dictionary<PieceType, int>
        {
            [PieceType.Commander] = 1,
            [PieceType.General] = 1,
            [PieceType.MajorGeneral] = 2,
            [PieceType.Brigadier] = 2,
            [PieceType.Colonel] = 2,
            [PieceType.Major] = 2,
            [PieceType.Captain] = 3,
            [PieceType.Lieutenant] = 3,
            [PieceType.Sapper] = 3,
            [PieceType.Bomb] = 2,
            [PieceType.Mine] = 3,
            [PieceType.Flag] = 1
        };

    // 三套标准内置阵型，按己方视角 (Col 0..4, Row 0..5) 定义
    private static readonly Dictionary<Position, PieceType> BalancedTemplate = new()
    {
        // Row 0 (第1行底线)
        [new(0, 0)] = PieceType.Mine,
        [new(1, 0)] = PieceType.Flag,
        [new(2, 0)] = PieceType.Mine,
        [new(3, 0)] = PieceType.Captain,
        [new(4, 0)] = PieceType.Sapper,
        // Row 1 (第2行铁路)
        [new(0, 1)] = PieceType.Lieutenant,
        [new(1, 1)] = PieceType.Mine,
        [new(2, 1)] = PieceType.Sapper,
        [new(3, 1)] = PieceType.Lieutenant,
        [new(4, 1)] = PieceType.Sapper,
        // Row 2 (第3行)
        [new(0, 2)] = PieceType.Major,
        [new(2, 2)] = PieceType.Bomb,
        [new(4, 2)] = PieceType.Lieutenant,
        // Row 3 (第4行)
        [new(0, 3)] = PieceType.Brigadier,
        [new(1, 3)] = PieceType.Colonel,
        [new(3, 3)] = PieceType.Captain,
        [new(4, 3)] = PieceType.Captain,
        // Row 4 (第5行)
        [new(0, 4)] = PieceType.MajorGeneral,
        [new(2, 4)] = PieceType.Bomb,
        [new(4, 4)] = PieceType.Major,
        // Row 5 (第6行前线)
        [new(0, 5)] = PieceType.General,
        [new(1, 5)] = PieceType.Brigadier,
        [new(2, 5)] = PieceType.MajorGeneral,
        [new(3, 5)] = PieceType.Colonel,
        [new(4, 5)] = PieceType.Commander
    };

    private static readonly Dictionary<Position, PieceType> TriangleDefenseTemplate = new()
    {
        // Row 0 (第1行)
        [new(0, 0)] = PieceType.Lieutenant,
        [new(1, 0)] = PieceType.Mine,
        [new(2, 0)] = PieceType.Major,
        [new(3, 0)] = PieceType.Flag,
        [new(4, 0)] = PieceType.Mine,
        // Row 1 (第2行)
        [new(0, 1)] = PieceType.Sapper,
        [new(1, 1)] = PieceType.Captain,
        [new(2, 1)] = PieceType.Mine,
        [new(3, 1)] = PieceType.Sapper,
        [new(4, 1)] = PieceType.Captain,
        // Row 2 (第3行)
        [new(0, 2)] = PieceType.MajorGeneral,
        [new(2, 2)] = PieceType.Bomb,
        [new(4, 2)] = PieceType.Lieutenant,
        // Row 3 (第4行)
        [new(0, 3)] = PieceType.Brigadier,
        [new(1, 3)] = PieceType.Colonel,
        [new(3, 3)] = PieceType.Lieutenant,
        [new(4, 3)] = PieceType.Major,
        // Row 4 (第5行)
        [new(0, 4)] = PieceType.Commander,
        [new(2, 4)] = PieceType.Bomb,
        [new(4, 4)] = PieceType.Brigadier,
        // Row 5 (第6行)
        [new(0, 5)] = PieceType.General,
        [new(1, 5)] = PieceType.Sapper,
        [new(2, 5)] = PieceType.Captain,
        [new(3, 5)] = PieceType.Colonel,
        [new(4, 5)] = PieceType.MajorGeneral
    };

    private static readonly Dictionary<Position, PieceType> TwinWingBlitzTemplate = new()
    {
        // Row 0 (第1行)
        [new(0, 0)] = PieceType.Mine,
        [new(1, 0)] = PieceType.Flag,
        [new(2, 0)] = PieceType.Mine,
        [new(3, 0)] = PieceType.Lieutenant,
        [new(4, 0)] = PieceType.Captain,
        // Row 1 (第2行)
        [new(0, 1)] = PieceType.Sapper,
        [new(1, 1)] = PieceType.Mine,
        [new(2, 1)] = PieceType.Lieutenant,
        [new(3, 1)] = PieceType.Captain,
        [new(4, 1)] = PieceType.Sapper,
        // Row 2 (第3行)
        [new(0, 2)] = PieceType.Bomb,
        [new(2, 2)] = PieceType.Major,
        [new(4, 2)] = PieceType.Bomb,
        // Row 3 (第4行)
        [new(0, 3)] = PieceType.Colonel,
        [new(1, 3)] = PieceType.Major,
        [new(3, 3)] = PieceType.Captain,
        [new(4, 3)] = PieceType.Lieutenant,
        // Row 4 (第5行)
        [new(0, 4)] = PieceType.MajorGeneral,
        [new(2, 4)] = PieceType.Sapper,
        [new(4, 4)] = PieceType.Brigadier,
        // Row 5 (第6行)
        [new(0, 5)] = PieceType.Commander,
        [new(1, 5)] = PieceType.Brigadier,
        [new(2, 5)] = PieceType.Colonel,
        [new(3, 5)] = PieceType.MajorGeneral,
        [new(4, 5)] = PieceType.General
    };

    private static readonly IReadOnlyDictionary<Position, PieceType>[] GrandmasterTemplates =
    [
        // 高阶阵型 0：铁血护旗深藏阵（三角雷严锁军旗，顶将退守五线防炸弹偷袭）
        new Dictionary<Position, PieceType>
        {
            [new(0, 0)] = PieceType.Mine,
            [new(1, 0)] = PieceType.Flag,
            [new(2, 0)] = PieceType.Mine,
            [new(3, 0)] = PieceType.Lieutenant,
            [new(4, 0)] = PieceType.Sapper,

            [new(0, 1)] = PieceType.Captain,
            [new(1, 1)] = PieceType.Mine,
            [new(2, 1)] = PieceType.Sapper,
            [new(3, 1)] = PieceType.Lieutenant,
            [new(4, 1)] = PieceType.Sapper,

            [new(0, 2)] = PieceType.Captain,
            [new(2, 2)] = PieceType.Captain,
            [new(4, 2)] = PieceType.Lieutenant,

            [new(0, 3)] = PieceType.Colonel,
            [new(1, 3)] = PieceType.Bomb,
            [new(3, 3)] = PieceType.Bomb,
            [new(4, 3)] = PieceType.Major,

            [new(0, 4)] = PieceType.Commander,
            [new(2, 4)] = PieceType.Major,
            [new(4, 4)] = PieceType.General,

            [new(0, 5)] = PieceType.MajorGeneral,
            [new(1, 5)] = PieceType.Colonel,
            [new(2, 5)] = PieceType.Brigadier,
            [new(3, 5)] = PieceType.Brigadier,
            [new(4, 5)] = PieceType.MajorGeneral
        },
        // 高阶阵型 1：迷魂双翼重炮阵（假大本营嵌真雷+同边线 师+司+军 三重压制）
        new Dictionary<Position, PieceType>
        {
            [new(0, 0)] = PieceType.Mine,
            [new(1, 0)] = PieceType.Flag,
            [new(2, 0)] = PieceType.Lieutenant,
            [new(3, 0)] = PieceType.Mine,
            [new(4, 0)] = PieceType.Sapper,

            [new(0, 1)] = PieceType.Sapper,
            [new(1, 1)] = PieceType.Mine,
            [new(2, 1)] = PieceType.Captain,
            [new(3, 1)] = PieceType.Sapper,
            [new(4, 1)] = PieceType.Lieutenant,

            [new(0, 2)] = PieceType.Major,
            [new(2, 2)] = PieceType.Bomb,
            [new(4, 2)] = PieceType.Captain,

            [new(0, 3)] = PieceType.General,
            [new(1, 3)] = PieceType.Bomb,
            [new(3, 3)] = PieceType.Major,
            [new(4, 3)] = PieceType.Colonel,

            [new(0, 4)] = PieceType.Commander,
            [new(2, 4)] = PieceType.Brigadier,
            [new(4, 4)] = PieceType.MajorGeneral,

            [new(0, 5)] = PieceType.MajorGeneral,
            [new(1, 5)] = PieceType.Lieutenant,
            [new(2, 5)] = PieceType.Colonel,
            [new(3, 5)] = PieceType.Captain,
            [new(4, 5)] = PieceType.Brigadier
        },
        // 高阶阵型 2：中枢雷霆反击阵（双炸居中控两翼，大子分驻 5 线铁道伺机突袭）
        new Dictionary<Position, PieceType>
        {
            [new(0, 0)] = PieceType.Sapper,
            [new(1, 0)] = PieceType.Lieutenant,
            [new(2, 0)] = PieceType.Mine,
            [new(3, 0)] = PieceType.Flag,
            [new(4, 0)] = PieceType.Mine,

            [new(0, 1)] = PieceType.Captain,
            [new(1, 1)] = PieceType.Sapper,
            [new(2, 1)] = PieceType.Lieutenant,
            [new(3, 1)] = PieceType.Mine,
            [new(4, 1)] = PieceType.Sapper,

            [new(0, 2)] = PieceType.Colonel,
            [new(2, 2)] = PieceType.Major,
            [new(4, 2)] = PieceType.Major,

            [new(0, 3)] = PieceType.MajorGeneral,
            [new(1, 3)] = PieceType.Bomb,
            [new(3, 3)] = PieceType.Bomb,
            [new(4, 3)] = PieceType.Brigadier,

            [new(0, 4)] = PieceType.General,
            [new(2, 4)] = PieceType.Captain,
            [new(4, 4)] = PieceType.Commander,

            [new(0, 5)] = PieceType.Brigadier,
            [new(1, 5)] = PieceType.Lieutenant,
            [new(2, 5)] = PieceType.MajorGeneral,
            [new(3, 5)] = PieceType.Captain,
            [new(4, 5)] = PieceType.Colonel
        }
    ];

    public static int GrandmasterFormationCount => GrandmasterTemplates.Length;

    public static IReadOnlyDictionary<Position, PieceType> GetPlayerTemplate(FormationPreset preset) => preset switch
    {
        FormationPreset.TriangleDefense => TriangleDefenseTemplate,
        FormationPreset.TwinWingBlitz => TwinWingBlitzTemplate,
        _ => BalancedTemplate
    };

    public static void PopulateSideBoard(
        Piece?[,] board,
        Side side,
        FormationPreset preset,
        bool mirrorColumns,
        bool revealToOpponent = true,
        Dictionary<string, PieceType>? customPlayerLayout = null)
    {
        Dictionary<Position, PieceType> layout = BuildLayoutFromSource(preset, customPlayerLayout);
        PopulateFromLayout(board, side, layout, mirrorColumns, revealToOpponent);
    }

    public static void PopulateGrandmasterBoard(
        Piece?[,] board,
        Side side,
        int templateIndex,
        bool mirrorColumns,
        bool revealToOpponent = true)
    {
        int safeIdx = ((templateIndex % GrandmasterTemplates.Length) + GrandmasterTemplates.Length) % GrandmasterTemplates.Length;
        PopulateFromLayout(board, side, GrandmasterTemplates[safeIdx], mirrorColumns, revealToOpponent);
    }

    private static void PopulateFromLayout(
        Piece?[,] board,
        Side side,
        IReadOnlyDictionary<Position, PieceType> layout,
        bool mirrorColumns,
        bool revealToOpponent)
    {
        // 清空该方半场
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                var p = new Position(c, r);
                if (BoardTopology.IsOwnedHalf(p, side))
                {
                    board[c, r] = null;
                }
            }
        }

        foreach (var (basePos, pieceType) in layout)
        {
            int col = mirrorColumns ? (Position.BoardCols - 1 - basePos.Col) : basePos.Col;
            int row = side == Side.Player ? basePos.Row : (Position.BoardRows - 1 - basePos.Row);
            board[col, row] = new Piece(pieceType, side, revealToOpponent, true);
        }
    }

    private static Dictionary<Position, PieceType> BuildLayoutFromSource(
        FormationPreset preset,
        Dictionary<string, PieceType>? customPlayerLayout)
    {
        if (preset == FormationPreset.CustomManual && customPlayerLayout is { Count: 25 })
        {
            var parsed = new Dictionary<Position, PieceType>();
            foreach (var (coord, pieceType) in customPlayerLayout)
            {
                if (Position.TryParse(coord, out Position pos) && BoardTopology.IsValidDeploymentCell(pos, Side.Player))
                {
                    parsed[pos] = pieceType;
                }
            }

            if (parsed.Count == 25 && IsLayoutValidForSide(parsed, Side.Player, out _))
                return parsed;
        }

        return new Dictionary<Position, PieceType>(GetPlayerTemplate(preset));
    }

    /// <summary>
    /// 翻棋 / 先翻后战模式开局洗牌：将双方共计 50 枚棋子背面朝上随机铺满 50 个非行营格。
    /// </summary>
    public static void PopulateRandomFlipBoard(Piece?[,] board, Random? rng = null)
    {
        rng ??= Random.Shared;
        Array.Clear(board);

        var deck = new List<Piece>(50);
        foreach (Side side in new[] { Side.Player, Side.Computer })
        {
            foreach (var (pieceType, count) in StandardPieceCounts)
            {
                for (int i = 0; i < count; i++)
                {
                    deck.Add(new Piece(pieceType, side, isRevealedToOpponent: false, isFaceUp: false));
                }
            }
        }

        // Fisher-Yates 洗牌
        for (int i = deck.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (deck[i], deck[j]) = (deck[j], deck[i]);
        }

        int idx = 0;
        for (int r = 0; r < Position.BoardRows; r++)
        {
            for (int c = 0; c < Position.BoardCols; c++)
            {
                var pos = new Position(c, r);
                if (BoardTopology.GetTerrain(pos) == TerrainType.Camp)
                    continue;

                board[c, r] = deck[idx++];
            }
        }
    }

    public static Dictionary<string, PieceType> ExportPlayerLayout(Piece?[,] board)
    {
        var result = new Dictionary<string, PieceType>();
        for (int r = 0; r <= 5; r++)
        {
            for (int c = 0; c < Position.BoardCols; c++)
            {
                Piece? piece = board[c, r];
                if (piece != null && piece.Owner == Side.Player)
                {
                    result[new Position(c, r).ToCoordString()] = piece.Type;
                }
            }
        }
        return result;
    }

    public static bool ValidateSwap(Piece?[,] board, Side side, Position p1, Position p2, out string error)
    {
        error = string.Empty;
        if (!BoardTopology.IsValidDeploymentCell(p1, side) || !BoardTopology.IsValidDeploymentCell(p2, side))
        {
            error = "只能互换己方非行营格上的棋子";
            return false;
        }

        Piece? piece1 = board[p1.Col, p1.Row];
        Piece? piece2 = board[p2.Col, p2.Row];
        if (piece1 == null || piece2 == null || piece1.Owner != side || piece2.Owner != side)
        {
            error = "请选择两枚己方棋子进行互换";
            return false;
        }

        if (!IsPieceAllowedAt(piece1.Type, p2, side, out error))
            return false;
        if (!IsPieceAllowedAt(piece2.Type, p1, side, out error))
            return false;

        return true;
    }

    public static bool IsPieceAllowedAt(PieceType type, Position pos, Side side, out string error)
    {
        error = string.Empty;
        if (!BoardTopology.IsOwnedHalf(pos, side))
        {
            error = "不能把棋子摆放到对方半场";
            return false;
        }

        if (BoardTopology.GetTerrain(pos) == TerrainType.Camp)
        {
            error = "行营在开局时必须为空，不能摆放棋子";
            return false;
        }

        if (type == PieceType.Flag)
        {
            if (BoardTopology.GetTerrain(pos) != TerrainType.Headquarters)
            {
                Position[] hqs = BoardTopology.GetHeadquarters(side);
                error = $"军旗必须摆放在 {hqs[0].ToCoordString()} 或 {hqs[1].ToCoordString()} 大本营中";
                return false;
            }
        }

        if (type == PieceType.Mine)
        {
            bool inLastTwoRows = side == Side.Player ? pos.Row is 0 or 1 : pos.Row is 10 or 11;
            if (!inLastTwoRows)
            {
                error = side == Side.Player
                    ? "地雷只能摆放在己方第 1 行或第 2 行"
                    : "地雷只能摆放在敌方第 11 行或第 12 行";
                return false;
            }
        }

        if (type == PieceType.Bomb)
        {
            bool inFrontRow = side == Side.Player ? pos.Row == 5 : pos.Row == 6;
            if (inFrontRow)
            {
                error = side == Side.Player
                    ? "炸弹不能摆放在第 6 行最前线"
                    : "炸弹不能摆放在第 7 行最前线";
                return false;
            }
        }

        return true;
    }

    public static bool ValidateSideDeployment(Piece?[,] board, Side side, out string error)
    {
        var layout = new Dictionary<Position, PieceType>();
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                var p = new Position(c, r);
                if (!BoardTopology.IsOwnedHalf(p, side))
                    continue;

                Piece? piece = board[c, r];
                if (BoardTopology.GetTerrain(p) == TerrainType.Camp && piece != null)
                {
                    error = $"行营 {p.ToCoordString()} 开局时必须为空";
                    return false;
                }

                if (piece != null)
                {
                    if (piece.Owner != side)
                    {
                        error = $"位置 {p.ToCoordString()} 出现了对方棋子";
                        return false;
                    }
                    layout[p] = piece.Type;
                }
            }
        }

        return IsLayoutValidForSide(layout, side, out error);
    }

    private static bool IsLayoutValidForSide(Dictionary<Position, PieceType> layout, Side side, out string error)
    {
        if (layout.Count != 25)
        {
            error = $"布阵棋子数量不正确：当前为 {layout.Count} 枚，应为 25 枚";
            return false;
        }

        var counts = new Dictionary<PieceType, int>();
        foreach (var (pos, type) in layout)
        {
            if (!IsPieceAllowedAt(type, pos, side, out error))
                return false;

            counts[type] = counts.GetValueOrDefault(type) + 1;
        }

        foreach (var (expectedType, expectedCount) in StandardPieceCounts)
        {
            int actual = counts.GetValueOrDefault(expectedType);
            if (actual != expectedCount)
            {
                error = $"{expectedType.ToChineseName()}数量应为 {expectedCount} 枚，当前为 {actual} 枚";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }
}
