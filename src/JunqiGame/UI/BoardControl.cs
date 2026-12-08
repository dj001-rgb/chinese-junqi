using System.Drawing.Drawing2D;
using JunqiGame.Core;
using JunqiGame.Services;

namespace JunqiGame.UI;

/// <summary>
/// 极简无障碍军棋棋盘控件：
/// 响应方向键（移动光标并播报坐标/地形/棋子）、Enter（选子/落子/互换）、Escape（取消选中），
/// 以及主键盘数字行 1~9、0、-、= 快捷跳至己方棋子（Shift + 同键定位敌方可见棋子）；
/// Tab / Shift+Tab 交还窗体用于在棋盘与复盘列表间切换，并持久化离开前的光标位置。
/// </summary>
public sealed class BoardControl : Control
{
    private readonly SpeechService _speech;
    private readonly AudioService _audio;

    private GameState _state;
    private Position _cursor = new(2, 1); // 初始光标默认落在 C2（己方中路铁路）
    private Position? _selected;
    private bool _isComputerThinking;
    private bool _suppressNextFocusAnnouncement;
    private int _fallbackSpeechVersion;

    public bool IsLowLevelQuickJumpHookActive { get; set; }

    public event Action<Position, Position>? MoveRequested;
    public event Action<Position, Position>? DeploymentSwapRequested;
    public event Action<Position>? FlipRequested;
    public event Action<int>? DemoStepRequested;

    public Position CursorPosition => _cursor;
    public Position? SelectedPosition => _selected;

    public BoardControl(GameState initialState, SpeechService speech, AudioService audio)
    {
        _state = initialState;
        _speech = speech;
        _audio = audio;

        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.Selectable,
            true);

        TabStop = true;
        TabIndex = 0;
        ImeMode = ImeMode.Disable;
        AccessibleName = "棋盘区";
        AccessibleRole = AccessibleRole.Client;
        BackColor = Color.FromArgb(24, 28, 34);
    }

    public void BindGameState(GameState state, bool restoreSavedCursor)
    {
        _state = state;
        _selected = null;
        if (restoreSavedCursor && state.SavedCursor.IsValid)
        {
            _cursor = state.SavedCursor;
        }
        else
        {
            _cursor = new Position(2, 1);
            _state.SavedCursor = _cursor;
        }
        Invalidate();
    }

    public void UpdateStatePreservingCursor(GameState state)
    {
        _state = state;
        _selected = null;
        _state.SavedCursor = _cursor;
        Invalidate();
    }

    public void SetComputerThinking(bool thinking)
    {
        _isComputerThinking = thinking;
        Invalidate();
    }

    public void ClearSelection()
    {
        _selected = null;
        Invalidate();
    }

    public void SuppressNextFocusAnnouncement()
    {
        _suppressNextFocusAnnouncement = true;
    }

    public string GetCurrentCellSpeech() =>
        GameEngine.FormatCellDescription(_state, _cursor, _selected);

    protected override bool IsInputKey(Keys keyData)
    {
        Keys keyCode = keyData & Keys.KeyCode;
        if ((keyData & (Keys.Control | Keys.Alt)) == Keys.None && TryMapQuickJumpKey(keyCode, out _))
            return true;

        return keyCode switch
        {
            Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Enter or Keys.Escape or Keys.Home or Keys.End => true,
            _ => base.IsInputKey(keyData)
        };
    }

    public static bool TryMapQuickJumpKey(Keys keyCode, out PieceType pieceType)
    {
        switch (keyCode)
        {
            case Keys.D1: pieceType = PieceType.Commander; return true;
            case Keys.D2: pieceType = PieceType.General; return true;
            case Keys.D3: pieceType = PieceType.MajorGeneral; return true;
            case Keys.D4: pieceType = PieceType.Brigadier; return true;
            case Keys.D5: pieceType = PieceType.Colonel; return true;
            case Keys.D6: pieceType = PieceType.Major; return true;
            case Keys.D7: pieceType = PieceType.Captain; return true;
            case Keys.D8: pieceType = PieceType.Lieutenant; return true;
            case Keys.D9: pieceType = PieceType.Sapper; return true;
            case Keys.D0: pieceType = PieceType.Bomb; return true;
            case Keys.OemMinus: pieceType = PieceType.Mine; return true;
            case Keys.Oemplus: pieceType = PieceType.Flag; return true;
            default:
                pieceType = default;
                return false;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();

        if (_suppressNextFocusAnnouncement)
        {
            _suppressNextFocusAnnouncement = false;
            return;
        }

        // 从复盘列表或菜单切回棋盘时，先让读屏说出“棋盘区”，短延时后用排队模式播报停留在离开前的格子
        string desc = GetCurrentCellSpeech();
        Task.Delay(120).ContinueWith(_ =>
        {
            if (IsDisposed || !IsHandleCreated || !Focused)
                return;
            BeginInvoke(() =>
            {
                if (Focused)
                {
                    _speech.Speak($"当前格：{desc}", interrupt: false);
                }
            });
        });
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        switch (e.KeyCode)
        {
            case Keys.Up:
                MoveCursor(0, 1);
                e.Handled = true;
                break;
            case Keys.Down:
                MoveCursor(0, -1);
                e.Handled = true;
                break;
            case Keys.Left:
                MoveCursor(-1, 0);
                e.Handled = true;
                break;
            case Keys.Right:
                MoveCursor(1, 0);
                e.Handled = true;
                break;
            case Keys.Enter:
                HandleEnterKey();
                e.Handled = true;
                break;
            case Keys.Escape:
                HandleEscapeKey();
                e.Handled = true;
                break;
            case Keys.Home:
                if (!IsLowLevelQuickJumpHookActive && e.Modifiers == Keys.None && _state.IsDemoMode)
                {
                    _fallbackSpeechVersion++;
                    DemoStepRequested?.Invoke(-1);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                break;
            case Keys.End:
                if (!IsLowLevelQuickJumpHookActive && e.Modifiers == Keys.None && _state.IsDemoMode)
                {
                    _fallbackSpeechVersion++;
                    DemoStepRequested?.Invoke(1);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                break;
            default:
                if (!IsLowLevelQuickJumpHookActive &&
                    e.Modifiers is Keys.None or Keys.Shift &&
                    TryMapQuickJumpKey(e.KeyCode, out PieceType jumpPiece))
                {
                    Side targetSide = e.Modifiers == Keys.Shift ? Side.Computer : Side.Player;
                    HandleQuickJump(jumpPiece, targetSide, deferSpeechMs: 40);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                break;
        }
    }

    public bool HandleQuickJump(PieceType pieceType, Side targetSide, int deferSpeechMs = 0)
    {
        List<Position> targets = GameEngine.FindJumpTargets(_state, targetSide, pieceType, out string? unavailableReason);
        if (targets.Count == 0)
        {
            _audio.Play("action_invalid");
            SpeakQuickJump(unavailableReason ?? "未找到目标棋子", deferSpeechMs);
            return false;
        }

        int currentIdx = targets.IndexOf(_cursor);
        if (currentIdx >= 0 && targets.Count == 1)
        {
            PlayTerrainCursorSound(BoardTopology.GetTerrain(_cursor));
            SpeakQuickJump($"{GetCurrentCellSpeech()}，仅此 1 个", deferSpeechMs);
            return true;
        }

        int nextIdx = currentIdx >= 0 ? (currentIdx + 1) % targets.Count : 0;
        _cursor = targets[nextIdx];
        _state.SavedCursor = _cursor;
        Invalidate();

        PlayTerrainCursorSound(BoardTopology.GetTerrain(_cursor));
        string speech = targets.Count > 1
            ? $"{GetCurrentCellSpeech()}，第 {nextIdx + 1} 个，共 {targets.Count} 个"
            : GetCurrentCellSpeech();
        SpeakQuickJump(speech, deferSpeechMs);
        return true;
    }

    private void SpeakQuickJump(string text, int deferSpeechMs)
    {
        int version = ++_fallbackSpeechVersion;
        if (deferSpeechMs <= 0 || !IsHandleCreated)
        {
            _speech.Speak(text, interrupt: true);
            return;
        }

        Task.Delay(deferSpeechMs).ContinueWith(_ =>
        {
            if (IsDisposed || !IsHandleCreated || _fallbackSpeechVersion != version)
                return;

            BeginInvoke(() =>
            {
                if (!IsDisposed && _fallbackSpeechVersion == version)
                {
                    _speech.Speak(text, interrupt: true);
                }
            });
        });
    }

    private void MoveCursor(int dCol, int dRow)
    {
        _fallbackSpeechVersion++;
        var next = new Position(_cursor.Col + dCol, _cursor.Row + dRow);

        if (!next.IsValid)
        {
            _audio.Play("cursor_blocked");
            _speech.Speak($"已到棋盘边界，{GetCurrentCellSpeech()}", interrupt: true);
            return;
        }

        if (_state.Phase == GamePhase.Deploying && next.Row > 5)
        {
            _audio.Play("cursor_blocked");
            _speech.Speak($"布阵阶段只能在己方 1 至 6 行操作，{GetCurrentCellSpeech()}", interrupt: true);
            return;
        }

        if (BoardTopology.IsMountainBlocked(_cursor, next))
        {
            _audio.Play("cursor_blocked");
            _speech.Speak("山界阻隔，不可跨越，请从 1、3、5 列铁路过界", interrupt: true);
            return;
        }

        _cursor = next;
        _state.SavedCursor = next;
        Invalidate();

        PlayTerrainCursorSound(BoardTopology.GetTerrain(next));
        _speech.Speak(GetCurrentCellSpeech(), interrupt: true);
    }

    private void PlayTerrainCursorSound(TerrainType terrain)
    {
        string key = terrain switch
        {
            TerrainType.Rail => "cursor_rail",
            TerrainType.Camp => "cursor_camp",
            TerrainType.Headquarters => "cursor_hq",
            _ => "cursor_station"
        };
        _audio.Play(key);
    }

    public void HandleEnterKey()
    {
        _fallbackSpeechVersion++;
        if (_state.IsDemoMode)
        {
            _audio.Play("action_invalid");
            _speech.Speak("当前为电脑对决推演演示模式，请用方向键浏览棋盘，按行尾键 End 推演下一步，按行首键 Home 返回上一步", interrupt: true);
            return;
        }

        if (_state.Phase == GamePhase.NotStarted)
        {
            _audio.Play("action_invalid");
            _speech.Speak("对局尚未开始，请按 Alt 键打开游戏菜单选择开始新游戏", interrupt: true);
            return;
        }

        if (_state.Phase == GamePhase.GameOver)
        {
            _audio.Play("action_invalid");
            _speech.Speak($"本局已结束。{_state.GameOverReason}。可按 Alt 键在游戏菜单中开始新游戏。", interrupt: true);
            return;
        }

        if (_state.Phase == GamePhase.Deploying)
        {
            HandleDeployEnter();
            return;
        }

        if (_state.Phase == GamePhase.FlippingAll)
        {
            HandleFlipAllPhaseEnter();
            return;
        }

        if (_isComputerThinking || _state.CurrentTurn != Side.Player)
        {
            _audio.Play("action_invalid");
            _speech.Speak("电脑正在思考，请稍候", interrupt: true);
            return;
        }

        HandlePlayEnter();
    }

    private void HandleFlipAllPhaseEnter()
    {
        if (_isComputerThinking || _state.CurrentTurn != Side.Player)
        {
            _audio.Play("action_invalid");
            _speech.Speak("电脑正在翻棋，请稍候", interrupt: true);
            return;
        }

        Piece? cur = _state.Board[_cursor.Col, _cursor.Row];
        if (cur == null)
        {
            _audio.Play("action_invalid");
            _speech.Speak($"{_cursor.ToCoordString()} 是空位，请选择尚未翻开的棋子", interrupt: true);
            return;
        }

        if (cur.IsFaceUp)
        {
            _audio.Play("action_invalid");
            _speech.Speak($"{_cursor.ToCoordString()} 已翻开，请选择尚未翻开的棋子", interrupt: true);
            return;
        }

        FlipRequested?.Invoke(_cursor);
    }

    public void MoveCursorForTest(Position target)
    {
        if (!target.IsValid) return;
        _cursor = target;
        _state.SavedCursor = target;
    }

    private void HandleDeployEnter()
    {
        if (!BoardTopology.IsOwnedHalf(_cursor, Side.Player))
        {
            _audio.Play("action_invalid");
            _speech.Speak("布阵只能在己方半场进行", interrupt: true);
            return;
        }

        if (BoardTopology.GetTerrain(_cursor) == TerrainType.Camp)
        {
            _audio.Play("action_invalid");
            _speech.Speak("行营在开局时必须为空，不能放置棋子", interrupt: true);
            return;
        }

        Piece? piece = _state.Board[_cursor.Col, _cursor.Row];
        if (piece == null || piece.Owner != Side.Player)
        {
            _audio.Play("action_invalid");
            _speech.Speak("请选择己方棋子", interrupt: true);
            return;
        }

        if (!_selected.HasValue)
        {
            _selected = _cursor;
            Invalidate();
            _audio.Play("piece_select");
            _speech.Speak($"已选中 {_cursor.ToCoordString()} {piece.Type.ToChineseName()}，请移动到另一枚己方棋子按回车互换", interrupt: true);
            return;
        }

        if (_selected.Value == _cursor)
        {
            _selected = null;
            Invalidate();
            _audio.Play("piece_deselect");
            _speech.Speak($"取消选中 {_cursor.ToCoordString()} {piece.Type.ToChineseName()}", interrupt: true);
            return;
        }

        Position first = _selected.Value;
        _selected = null;
        Invalidate();
        DeploymentSwapRequested?.Invoke(first, _cursor);
    }

    private void HandlePlayEnter()
    {
        Piece? curPiece = _state.Board[_cursor.Col, _cursor.Row];

        // 尚未选中棋子：执行第一次回车选子（经典翻棋模式下按在未翻棋子上则直接翻棋）
        if (!_selected.HasValue)
        {
            if (curPiece == null)
            {
                _audio.Play("action_invalid");
                _speech.Speak($"{_cursor.ToCoordString()} 是空位，请选择己方棋子", interrupt: true);
                return;
            }

            if (_state.Mode == GameMode.Flip && !curPiece.IsFaceUp)
            {
                FlipRequested?.Invoke(_cursor);
                return;
            }

            if (curPiece.Owner != Side.Player)
            {
                _audio.Play("action_invalid");
                bool hideName = _state.Mode == GameMode.Dark &&
                                !curPiece.IsRevealedToOpponent &&
                                !(curPiece.Type == PieceType.Flag && _state.ComputerFlagRevealed);
                _speech.Speak(hideName
                    ? $"{_cursor.ToCoordString()} 是敌方暗棋，无法选中"
                    : $"{_cursor.ToCoordString()} 是敌方棋子，无法选中",
                    interrupt: true);
                return;
            }

            if (!curPiece.Type.CanEverMove())
            {
                _audio.Play("action_invalid");
                _speech.Speak($"{_cursor.ToCoordString()} 的{curPiece.Type.ToChineseName()}不能移动", interrupt: true);
                return;
            }

            if (!_state.Mode.IsFlipStyle() && BoardTopology.GetTerrain(_cursor) == TerrainType.Headquarters)
            {
                _audio.Play("action_invalid");
                _speech.Speak($"{_cursor.ToCoordString()} 在大本营内，不可移动", interrupt: true);
                return;
            }

            _selected = _cursor;
            Invalidate();
            _audio.Play("piece_select");
            _speech.Speak($"已选中 {_cursor.ToCoordString()} {curPiece.Type.ToChineseName()}", interrupt: true);
            return;
        }

        // 第二次回车：按在原棋子上 -> 取消选中
        if (_selected.Value == _cursor)
        {
            Piece? p = _state.Board[_cursor.Col, _cursor.Row];
            _selected = null;
            Invalidate();
            _audio.Play("piece_deselect");
            _speech.Speak($"取消选中 {(p != null ? p.Type.ToChineseName() : _cursor.ToCoordString())}", interrupt: true);
            return;
        }

        // 经典翻棋模式下已选子时碰到未翻开的棋子：拦截并提示先 Esc 取消
        if (_state.Mode == GameMode.Flip && curPiece != null && !curPiece.IsFaceUp)
        {
            _audio.Play("action_invalid");
            _speech.Speak("不能攻击未翻开的棋子；如需翻开此格，请先按 Esc 取消当前选中", interrupt: true);
            return;
        }

        // 第二次回车在己方其他棋子上：若可移动则直接切换改选，无需退回原格取消
        if (curPiece != null && curPiece.Owner == Side.Player && curPiece.IsFaceUp)
        {
            if (!curPiece.Type.CanEverMove())
            {
                _audio.Play("action_invalid");
                _speech.Speak($"{_cursor.ToCoordString()} 的{curPiece.Type.ToChineseName()}不能移动，无法改选", interrupt: true);
                return;
            }

            if (!_state.Mode.IsFlipStyle() && BoardTopology.GetTerrain(_cursor) == TerrainType.Headquarters)
            {
                _audio.Play("action_invalid");
                _speech.Speak($"{_cursor.ToCoordString()} 在大本营内，不可移动，无法改选", interrupt: true);
                return;
            }

            _selected = _cursor;
            Invalidate();
            _audio.Play("piece_select");
            _speech.Speak($"已改选 {_cursor.ToCoordString()} {curPiece.Type.ToChineseName()}", interrupt: true);
            return;
        }

        Position from = _selected.Value;
        Position to = _cursor;
        MoveRequested?.Invoke(from, to);
    }

    public void HandleEscapeKey()
    {
        _fallbackSpeechVersion++;
        if (_state.IsDemoMode)
        {
            _audio.Play("action_invalid");
            _speech.Speak("当前为电脑对决推演演示模式，请用方向键浏览棋盘，按行尾键 End 推演下一步，按行首键 Home 返回上一步", interrupt: true);
            return;
        }

        if (_state.Phase == GamePhase.NotStarted)
        {
            _audio.Play("action_invalid");
            _speech.Speak("对局尚未开始，请按 Alt 键打开游戏菜单选择开始新游戏", interrupt: true);
            return;
        }

        if (_selected.HasValue)
        {
            Position prev = _selected.Value;
            Piece? p = _state.Board[prev.Col, prev.Row];
            _selected = null;
            Invalidate();
            _audio.Play("piece_deselect");
            _speech.Speak($"已取消选中 {prev.ToCoordString()} {(p != null ? p.Type.ToChineseName() : "")}", interrupt: true);
        }
        else
        {
            _audio.Play("action_invalid");
            _speech.Speak($"当前未选中棋子，{GetCurrentCellSpeech()}", interrupt: true);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        int padLeft = 40;
        int padRight = 20;
        int padTop = 28;
        int padBottom = 32;

        float usableW = Math.Max(200f, Width - padLeft - padRight);
        float usableH = Math.Max(360f, Height - padTop - padBottom);

        float cellW = usableW / Position.BoardCols;
        float gapHeight = cellW * 0.45f; // 中间前线河界/山界预留视觉间距
        float cellH = (usableH - gapHeight) / Position.BoardRows;

        RectangleF GetCellRect(int col, int row)
        {
            // row 11 在最上方，row 0 在最下方（己方底线在下方，完全符合人类和坐标认知）
            int visualRow = Position.BoardRows - 1 - row;
            float extraGap = row <= 5 ? gapHeight : 0f;
            float x = padLeft + col * cellW;
            float y = padTop + visualRow * cellH + extraGap;
            return new RectangleF(x, y, cellW, cellH);
        }

        PointF GetCenter(int col, int row)
        {
            RectangleF r = GetCellRect(col, row);
            return new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f);
        }

        // 1. 绘制连线（公路细线、行营斜线、铁路黑白相间粗线）
        using var roadPen = new Pen(Color.FromArgb(110, 125, 145), 2f);
        using var railBasePen = new Pen(Color.FromArgb(215, 220, 230), 5f);
        using var railDashPen = new Pen(Color.FromArgb(40, 44, 52), 3f) { DashPattern = [2.2f, 2.2f] };

        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                var p = new Position(c, r);
                PointF pCenter = GetCenter(c, r);

                // 检查向右、向上、右上、右下避免重复画线
                (int dc, int dr)[] dirs = [(1, 0), (0, 1), (1, 1), (1, -1)];
                foreach (var (dc, dr) in dirs)
                {
                    var q = new Position(c + dc, r + dr);
                    if (!BoardTopology.AreAdjacentOnBoard(p, q))
                        continue;

                    PointF qCenter = GetCenter(q.Col, q.Row);
                    if (BoardTopology.AreRailConnected(p, q))
                    {
                        g.DrawLine(railBasePen, pCenter, qCenter);
                        g.DrawLine(railDashPen, pCenter, qCenter);
                    }
                    else
                    {
                        g.DrawLine(roadPen, pCenter, qCenter);
                    }
                }
            }
        }

        // 2. 绘制前线山界与过界说明文字
        float midY = padTop + 6 * cellH + gapHeight / 2f;
        using var mountainFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        using var mountainBrush = new SolidBrush(Color.FromArgb(255, 165, 95));
        using var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("山 界", mountainFont, mountainBrush, GetCenter(1, 5).X, midY, sfCenter);
        g.DrawString("山 界", mountainFont, mountainBrush, GetCenter(3, 5).X, midY, sfCenter);

        // 3. 绘制列标 (1~5) 和行标 (1~12)
        using var coordFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        using var coordBrush = new SolidBrush(Color.FromArgb(180, 195, 215));
        for (int c = 0; c < Position.BoardCols; c++)
        {
            PointF topCenter = GetCenter(c, 11);
            PointF botCenter = GetCenter(c, 0);
            string colStr = (c + 1).ToString();
            g.DrawString(colStr, coordFont, coordBrush, topCenter.X, padTop / 2f, sfCenter);
            g.DrawString(colStr, coordFont, coordBrush, botCenter.X, Height - padBottom / 2f, sfCenter);
        }

        for (int r = 0; r < Position.BoardRows; r++)
        {
            PointF rowCenter = GetCenter(0, r);
            g.DrawString((r + 1).ToString(), coordFont, coordBrush, padLeft / 2f, rowCenter.Y, sfCenter);
        }

        // 4. 绘制 60 格节点与棋子
        float boxW = Math.Min(cellW * 0.78f, 92f);
        float boxH = Math.Min(cellH * 0.72f, 40f);
        using var pieceFont = new Font("Microsoft YaHei UI", Math.Max(9f, Math.Min(12.5f, boxH * 0.42f)), FontStyle.Bold);

        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                var pos = new Position(c, r);
                PointF center = GetCenter(c, r);
                TerrainType terrain = BoardTopology.GetTerrain(pos);

                var nodeRect = new RectangleF(center.X - boxW / 2f, center.Y - boxH / 2f, boxW, boxH);
                Color nodeFill = terrain switch
                {
                    TerrainType.Camp => Color.FromArgb(46, 56, 68),
                    TerrainType.Headquarters => Color.FromArgb(62, 48, 42),
                    TerrainType.Rail => Color.FromArgb(42, 48, 60),
                    _ => Color.FromArgb(36, 41, 49)
                };

                using var nodeBrush = new SolidBrush(nodeFill);
                using var nodePen = new Pen(
                    terrain == TerrainType.Headquarters ? Color.FromArgb(220, 175, 95) : Color.FromArgb(130, 145, 165),
                    terrain == TerrainType.Headquarters ? 2f : 1.5f);

                if (terrain == TerrainType.Camp)
                {
                    float d = Math.Min(boxW, boxH) * 0.96f;
                    var circleRect = new RectangleF(center.X - d / 2f, center.Y - d / 2f, d, d);
                    g.FillEllipse(nodeBrush, circleRect);
                    g.DrawEllipse(nodePen, circleRect);
                }
                else
                {
                    g.FillRectangle(nodeBrush, nodeRect);
                    g.DrawRectangle(nodePen, nodeRect.X, nodeRect.Y, nodeRect.Width, nodeRect.Height);
                }

                // 绘制棋子
                Piece? piece = _state.Board[c, r];
                if (piece != null)
                {
                    bool isUnflipped = _state.Mode.IsFlipStyle() && !piece.IsFaceUp && _state.Phase != GamePhase.GameOver;
                    bool isHiddenDark = _state.Mode == GameMode.Dark &&
                                        !_state.IsDemoMode &&
                                        piece.Owner == Side.Computer &&
                                        !piece.IsRevealedToOpponent &&
                                        _state.Phase != GamePhase.GameOver;

                    Color pieceBg;
                    string text;
                    if (isUnflipped)
                    {
                        pieceBg = Color.FromArgb(92, 78, 54); // 中性暗青铜背面，不泄露颜色
                        text = "未翻";
                    }
                    else if (isHiddenDark)
                    {
                        pieceBg = Color.FromArgb(172, 42, 42);
                        text = piece.Type == PieceType.Flag && _state.ComputerFlagRevealed
                            ? "军旗"
                            : "暗棋";
                    }
                    else
                    {
                        pieceBg = piece.Owner == Side.Player
                            ? Color.FromArgb(24, 96, 176)   // 己方深蓝高对比度
                            : Color.FromArgb(172, 42, 42);  // 敌方深红高对比度
                        text = piece.Type.ToChineseName();
                    }

                    var pieceRect = new RectangleF(nodeRect.X + 3, nodeRect.Y + 3, nodeRect.Width - 6, nodeRect.Height - 6);
                    using var pBrush = new SolidBrush(pieceBg);
                    using var pBorder = new Pen(Color.FromArgb(235, 240, 248), 1.4f);
                    g.FillRectangle(pBrush, pieceRect);
                    g.DrawRectangle(pBorder, pieceRect.X, pieceRect.Y, pieceRect.Width, pieceRect.Height);

                    g.DrawString(text, pieceFont, Brushes.White, pieceRect, sfCenter);
                }
                else if (terrain == TerrainType.Camp)
                {
                    using var hintFont = new Font("Microsoft YaHei UI", 8f);
                    using var hintBrush = new SolidBrush(Color.FromArgb(145, 160, 178));
                    g.DrawString("营", hintFont, hintBrush, nodeRect, sfCenter);
                }
                else if (terrain == TerrainType.Headquarters)
                {
                    using var hintFont = new Font("Microsoft YaHei UI", 8f);
                    using var hintBrush = new SolidBrush(Color.FromArgb(210, 175, 115));
                    g.DrawString("营部", hintFont, hintBrush, nodeRect, sfCenter);
                }

                // 选中框（亮绿）
                if (_selected.HasValue && _selected.Value == pos)
                {
                    using var selPen = new Pen(Color.FromArgb(65, 235, 130), 3.5f);
                    g.DrawRectangle(selPen, nodeRect.X - 3, nodeRect.Y - 3, nodeRect.Width + 6, nodeRect.Height + 6);
                }

                // 当前光标框（聚焦时亮金黄，失焦时柔和虚线提示位置）
                if (_cursor == pos)
                {
                    using var curPen = Focused
                        ? new Pen(Color.FromArgb(255, 225, 55), 3.5f)
                        : new Pen(Color.FromArgb(180, 165, 95), 2f) { DashStyle = DashStyle.Dash };
                    g.DrawRectangle(curPen, nodeRect.X - 5, nodeRect.Y - 5, nodeRect.Width + 10, nodeRect.Height + 10);
                }
            }
        }

        // 若焦点在棋盘外，顶部加极微弱焦点提示边框区别
        if (Focused)
        {
            using var focusFrame = new Pen(Color.FromArgb(255, 220, 75), 2f);
            g.DrawRectangle(focusFrame, 1, 1, Width - 3, Height - 3);
        }
    }
}
