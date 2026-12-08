namespace JunqiGame.Core;

/// <summary>
/// 中国军旗标准 60 格（5列 x 12行）棋盘拓扑与路径计算。
/// 列：A(0)~E(4) 从左到右；行：1(0)~12(11) 从己方底线到敌方底线。
/// </summary>
public static class BoardTopology
{
    private static readonly TerrainType[,] TerrainMap = BuildTerrainMap();

    private static TerrainType[,] BuildTerrainMap()
    {
        var map = new TerrainType[Position.BoardCols, Position.BoardRows];

        // 默认普通兵站
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                map[c, r] = TerrainType.Station;
            }
        }

        // 铁路横线：第 2 行 (row 1), 第 6 行 (row 5), 第 7 行 (row 6), 第 11 行 (row 10)
        int[] railRows = [1, 5, 6, 10];
        foreach (int r in railRows)
        {
            for (int c = 0; c < Position.BoardCols; c++)
            {
                map[c, r] = TerrainType.Rail;
            }
        }

        // 铁路纵线：A 列 (col 0) 与 E 列 (col 4)，从第 2 行贯通至第 11 行 (row 1..10)
        for (int r = 1; r <= 10; r++)
        {
            map[0, r] = TerrainType.Rail;
            map[4, r] = TerrainType.Rail;
        }

        // 己方行营：B3(1,2), D3(3,2), C4(2,3), B5(1,4), D5(3,4)
        // 敌方行营：B8(1,7), D8(3,7), C9(2,8), B10(1,9), D10(3,9)
        (int c, int r)[] camps =
        [
            (1, 2), (3, 2), (2, 3), (1, 4), (3, 4),
            (1, 7), (3, 7), (2, 8), (1, 9), (3, 9)
        ];
        foreach (var (c, r) in camps)
        {
            map[c, r] = TerrainType.Camp;
        }

        // 双方大本营：B1(1,0), D1(3,0), B12(1,11), D12(3,11)
        (int c, int r)[] hqs = [(1, 0), (3, 0), (1, 11), (3, 11)];
        foreach (var (c, r) in hqs)
        {
            map[c, r] = TerrainType.Headquarters;
        }

        return map;
    }

    public static TerrainType GetTerrain(Position p)
    {
        if (!p.IsValid)
            throw new ArgumentOutOfRangeException(nameof(p), $"Invalid board position: {p}");
        return TerrainMap[p.Col, p.Row];
    }

    public static bool IsOwnedHalf(Position p, Side side) =>
        p.IsValid && (side == Side.Player ? p.Row <= 5 : p.Row >= 6);

    public static bool IsSameHalf(Position a, Position b) =>
        (a.Row <= 5 && b.Row <= 5) || (a.Row >= 6 && b.Row >= 6);

    public static Position[] GetHeadquarters(Side side) =>
        side == Side.Player
            ? [new Position(1, 0), new Position(3, 0)]
            : [new Position(1, 11), new Position(3, 11)];

    public static bool IsValidDeploymentCell(Position p, Side side) =>
        IsOwnedHalf(p, side) && GetTerrain(p) != TerrainType.Camp;

    /// <summary>
    /// 判断两格之间是否隔着前线山界（B6<->B7 或 D6<->D7）。
    /// </summary>
    public static bool IsMountainBlocked(Position a, Position b)
    {
        if (a.Col != b.Col)
            return false;

        bool crossesMidline = (a.Row == 5 && b.Row == 6) || (a.Row == 6 && b.Row == 5);
        return crossesMidline && (a.Col == 1 || a.Col == 3);
    }

    /// <summary>
    /// 判断两个相邻格子是否通过铁路轨道直接相连。
    /// </summary>
    public static bool AreRailConnected(Position a, Position b)
    {
        if (!a.IsValid || !b.IsValid)
            return false;
        if (GetTerrain(a) != TerrainType.Rail || GetTerrain(b) != TerrainType.Rail)
            return false;

        int dc = Math.Abs(a.Col - b.Col);
        int dr = Math.Abs(a.Row - b.Row);
        if (dc + dr != 1)
            return false;

        // 水平铁路线相邻
        if (dr == 0)
            return a.Row is 1 or 5 or 6 or 10;

        // 垂直铁路线相邻：A 列和 E 列贯通 row 1..10；C 列仅前线跨界桥 (C6<->C7) 相连
        if (a.Col is 0 or 4)
            return a.Row >= 1 && a.Row <= 10 && b.Row >= 1 && b.Row <= 10;

        if (a.Col == 2)
            return (a.Row == 5 && b.Row == 6) || (a.Row == 6 && b.Row == 5);

        return false;
    }

    /// <summary>
    /// 判断两格是否为棋盘上的“一步直接连通”（公路或铁路一步，包含行营八向斜线，排除山界）。
    /// </summary>
    public static bool AreAdjacentOnBoard(Position a, Position b)
    {
        if (!a.IsValid || !b.IsValid || a == b)
            return false;

        int dc = Math.Abs(a.Col - b.Col);
        int dr = Math.Abs(a.Row - b.Row);

        // 正交一步
        if (dc + dr == 1)
        {
            if (IsMountainBlocked(a, b))
                return false;
            return true;
        }

        // 斜向一步：必须在同一半场内的行1..5或行6..10，且至少有一端是行营
        if (dc == 1 && dr == 1)
        {
            if (!IsSameHalf(a, b))
                return false;
            return GetTerrain(a) == TerrainType.Camp || GetTerrain(b) == TerrainType.Camp;
        }

        return false;
    }

    public static int CountRemainingMines(Piece?[,] board, Side owner)
    {
        int count = 0;
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                Piece? p = board[c, r];
                if (p != null && p.Owner == owner && p.Type == PieceType.Mine)
                    count++;
            }
        }
        return count;
    }

    public static int CountUnflippedPieces(Piece?[,] board)
    {
        int count = 0;
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                Piece? p = board[c, r];
                if (p != null && !p.IsFaceUp)
                    count++;
            }
        }
        return count;
    }

    public static bool DidRailMoveTurnCorner(Position from, Position to) =>
        from.Col != to.Col && from.Row != to.Row;

    /// <summary>
    /// 判断棋子从 from 移动到 to 是否合法，并返回是否属于铁路机动及失败原因。
    /// </summary>
    public static bool TryValidateMove(
        Piece?[,] board,
        Position from,
        Position to,
        Side movingSide,
        out bool isRailMove,
        out string invalidReason,
        GameMode mode = GameMode.Open)
    {
        isRailMove = false;
        invalidReason = string.Empty;

        if (!from.IsValid || !to.IsValid)
        {
            invalidReason = "坐标超出棋盘范围";
            return false;
        }

        if (from == to)
        {
            invalidReason = "起点与终点不能相同";
            return false;
        }

        Piece? attacker = board[from.Col, from.Row];
        if (attacker == null || attacker.Owner != movingSide)
        {
            invalidReason = "只能移动己方棋子";
            return false;
        }

        if (!attacker.IsFaceUp)
        {
            invalidReason = "未翻开的棋子不能移动";
            return false;
        }

        if (!attacker.Type.CanEverMove())
        {
            invalidReason = $"{attacker.Type.ToChineseName()}不能移动";
            return false;
        }

        if (!mode.IsFlipStyle() && GetTerrain(from) == TerrainType.Headquarters)
        {
            invalidReason = "大本营内的棋子不可移动";
            return false;
        }

        Piece? target = board[to.Col, to.Row];
        if (target != null)
        {
            if (!target.IsFaceUp)
            {
                invalidReason = "不能攻击未翻开的棋子；如需翻开此格，请先按 Esc 取消当前选中";
                return false;
            }

            if (target.Owner == movingSide)
            {
                invalidReason = "目标格已有己方棋子";
                return false;
            }

            if (GetTerrain(to) == TerrainType.Camp)
            {
                invalidReason = "行营内的敌方棋子受保护，不可攻击";
                return false;
            }

            if (mode.IsFlipStyle() && target.Type == PieceType.Flag)
            {
                int remainingMines = CountRemainingMines(board, movingSide.Opponent());
                if (remainingMines > 0)
                {
                    invalidReason = $"敌方尚有 {remainingMines} 颗地雷未清除，须先排完敌方全部地雷才能夺取军旗";
                    return false;
                }
            }
        }

        if (IsMountainBlocked(from, to))
        {
            invalidReason = "山界阻隔，不可直接跨越，请从 1、3、5 列铁路过界";
            return false;
        }

        // 1. 一步直连（公路或铁路一步）
        if (AreAdjacentOnBoard(from, to))
        {
            isRailMove = AreRailConnected(from, to);
            return true;
        }

        // 2. 多格铁路机动：起终点都必须在铁路线上
        if (GetTerrain(from) != TerrainType.Rail || GetTerrain(to) != TerrainType.Rail)
        {
            invalidReason = "公路只能走一步，无法直接到达该位置";
            return false;
        }

        if (attacker.Type == PieceType.Sapper)
        {
            if (CanSapperReachOnRail(board, from, to))
            {
                isRailMove = true;
                return true;
            }

            invalidReason = "铁路路径被阻挡，工兵无法到达该格";
            return false;
        }

        // 非工兵只能走同一条直线铁路且中间不能有阻挡
        if (TryValidateStraightRail(board, from, to, out Position? blocker))
        {
            isRailMove = true;
            return true;
        }

        if (blocker.HasValue)
        {
            invalidReason = $"铁路路线被 {blocker.Value.ToCoordString()} 处的棋子阻挡";
            return false;
        }

        invalidReason = "非工兵在铁路上只能走直线，不能拐弯";
        return false;
    }

    private static bool TryValidateStraightRail(Piece?[,] board, Position from, Position to, out Position? blocker)
    {
        blocker = null;

        if (from.Row == to.Row)
        {
            if (from.Row is not (1 or 5 or 6 or 10))
                return false;

            int step = from.Col < to.Col ? 1 : -1;
            for (int c = from.Col + step; c != to.Col; c += step)
            {
                if (board[c, from.Row] != null)
                {
                    blocker = new Position(c, from.Row);
                    return false;
                }
            }
            return true;
        }

        if (from.Col == to.Col)
        {
            // 仅 A 列(0) 和 E 列(4) 存在多格纵向贯通铁路（C6-C7只有一步，已在直连判定处理）
            if (from.Col is not (0 or 4))
                return false;
            if (from.Row < 1 || from.Row > 10 || to.Row < 1 || to.Row > 10)
                return false;

            int step = from.Row < to.Row ? 1 : -1;
            for (int r = from.Row + step; r != to.Row; r += step)
            {
                if (board[from.Col, r] != null)
                {
                    blocker = new Position(from.Col, r);
                    return false;
                }
            }
            return true;
        }

        return false;
    }

    private static bool CanSapperReachOnRail(Piece?[,] board, Position from, Position to)
    {
        Span<bool> visited = stackalloc bool[Position.BoardCols * Position.BoardRows];
        var queue = new Queue<Position>(32);
        queue.Enqueue(from);
        visited[from.Row * Position.BoardCols + from.Col] = true;

        Span<Position> neighbors = stackalloc Position[4];

        while (queue.Count > 0)
        {
            Position cur = queue.Dequeue();
            int count = FillOrthogonalNeighbors(cur, neighbors);
            for (int i = 0; i < count; i++)
            {
                Position next = neighbors[i];
                if (!AreRailConnected(cur, next))
                    continue;

                int idx = next.Row * Position.BoardCols + next.Col;
                if (visited[idx])
                    continue;

                if (next == to)
                    return true;

                // 中间格必须为空才能继续穿行
                if (board[next.Col, next.Row] != null)
                    continue;

                visited[idx] = true;
                queue.Enqueue(next);
            }
        }

        return false;
    }

    /// <summary>
    /// 枚举单个棋子的全部合法走法，供 AI 搜索与无子可走判定复用。
    /// </summary>
    public static List<(Position To, bool IsRailMove)> GetLegalMovesForPiece(
        Piece?[,] board,
        Position from,
        Side side,
        GameMode mode = GameMode.Open)
    {
        var moves = new List<(Position To, bool IsRailMove)>(24);
        Piece? piece = board[from.Col, from.Row];
        if (piece == null || piece.Owner != side || !piece.IsFaceUp || !piece.Type.CanEverMove())
            return moves;
        if (!mode.IsFlipStyle() && GetTerrain(from) == TerrainType.Headquarters)
            return moves;

        var seen = new HashSet<int>();

        // 1. 检查所有一步相邻格（公路/行营斜线/铁路一步）
        for (int dc = -1; dc <= 1; dc++)
        {
            for (int dr = -1; dr <= 1; dr++)
            {
                if (dc == 0 && dr == 0)
                    continue;

                var next = new Position(from.Col + dc, from.Row + dr);
                if (!AreAdjacentOnBoard(from, next))
                    continue;

                if (CanOccupyOrAttack(board, next, side, mode))
                {
                    seen.Add(next.Row * Position.BoardCols + next.Col);
                    moves.Add((next, AreRailConnected(from, next)));
                }
            }
        }

        // 2. 若起点在铁路上，补充多格铁路走法
        if (GetTerrain(from) == TerrainType.Rail)
        {
            if (piece.Type == PieceType.Sapper)
            {
                CollectSapperRailMoves(board, from, side, mode, seen, moves);
            }
            else
            {
                CollectStraightRailMoves(board, from, side, mode, seen, moves);
            }
        }

        return moves;
    }

    private static bool CanOccupyOrAttack(Piece?[,] board, Position targetPos, Side movingSide, GameMode mode)
    {
        Piece? target = board[targetPos.Col, targetPos.Row];
        if (target == null)
            return true;
        if (!target.IsFaceUp)
            return false;
        if (target.Owner == movingSide)
            return false;
        if (GetTerrain(targetPos) == TerrainType.Camp)
            return false;
        if (mode.IsFlipStyle() && target.Type == PieceType.Flag && CountRemainingMines(board, movingSide.Opponent()) > 0)
            return false;
        return true;
    }

    private static void CollectStraightRailMoves(
        Piece?[,] board,
        Position from,
        Side side,
        GameMode mode,
        HashSet<int> seen,
        List<(Position To, bool IsRailMove)> moves)
    {
        ReadOnlySpan<(int dc, int dr)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        foreach (var (dc, dr) in dirs)
        {
            Position prev = from;
            while (true)
            {
                var next = new Position(prev.Col + dc, prev.Row + dr);
                if (!AreRailConnected(prev, next))
                    break;

                // 直线走法在 C 列只能走 C6-C7 一步，不能拐向或继续直行（C5/C8非铁路）
                if (CanOccupyOrAttack(board, next, side, mode))
                {
                    int key = next.Row * Position.BoardCols + next.Col;
                    if (seen.Add(key))
                    {
                        moves.Add((next, true));
                    }
                }

                // 遇到任何棋子即止步
                if (board[next.Col, next.Row] != null)
                    break;

                prev = next;
            }
        }
    }

    private static void CollectSapperRailMoves(
        Piece?[,] board,
        Position from,
        Side side,
        GameMode mode,
        HashSet<int> seen,
        List<(Position To, bool IsRailMove)> moves)
    {
        Span<bool> visited = stackalloc bool[Position.BoardCols * Position.BoardRows];
        var queue = new Queue<Position>(32);
        queue.Enqueue(from);
        visited[from.Row * Position.BoardCols + from.Col] = true;
        Span<Position> neighbors = stackalloc Position[4];

        while (queue.Count > 0)
        {
            Position cur = queue.Dequeue();
            int count = FillOrthogonalNeighbors(cur, neighbors);
            for (int i = 0; i < count; i++)
            {
                Position next = neighbors[i];
                if (!AreRailConnected(cur, next))
                    continue;

                int idx = next.Row * Position.BoardCols + next.Col;
                if (visited[idx])
                    continue;
                visited[idx] = true;

                if (CanOccupyOrAttack(board, next, side, mode) && seen.Add(idx))
                {
                    moves.Add((next, true));
                }

                if (board[next.Col, next.Row] == null)
                {
                    queue.Enqueue(next);
                }
            }
        }
    }

    private static int FillOrthogonalNeighbors(Position p, Span<Position> buffer)
    {
        int n = 0;
        if (p.Col > 0) buffer[n++] = new Position(p.Col - 1, p.Row);
        if (p.Col < Position.BoardCols - 1) buffer[n++] = new Position(p.Col + 1, p.Row);
        if (p.Row > 0) buffer[n++] = new Position(p.Col, p.Row - 1);
        if (p.Row < Position.BoardRows - 1) buffer[n++] = new Position(p.Col, p.Row + 1);
        return n;
    }
}
