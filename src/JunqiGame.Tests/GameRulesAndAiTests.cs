using JunqiGame.Ai;
using JunqiGame.Core;
using JunqiGame.Services;
using JunqiGame.UI;

namespace JunqiGame.Tests;

public sealed class GameRulesAndAiTests
{
    [Fact]
    public void BoardTopology_HasExact60CellsTerrainDistribution()
    {
        int hq = 0, camp = 0, rail = 0, station = 0;

        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                TerrainType terrain = BoardTopology.GetTerrain(new Position(c, r));
                switch (terrain)
                {
                    case TerrainType.Headquarters: hq++; break;
                    case TerrainType.Camp: camp++; break;
                    case TerrainType.Rail: rail++; break;
                    case TerrainType.Station: station++; break;
                }
            }
        }

        Assert.Equal(4, hq);
        Assert.Equal(10, camp);
        Assert.Equal(32, rail);
        Assert.Equal(14, station);
        Assert.Equal(60, hq + camp + rail + station);

        Assert.Equal(TerrainType.Headquarters, BoardTopology.GetTerrain(Position.TryParse("B1", out var b1) ? b1 : default));
        Assert.Equal(TerrainType.Headquarters, BoardTopology.GetTerrain(Position.TryParse("D12", out var d12) ? d12 : default));
        Assert.Equal(TerrainType.Camp, BoardTopology.GetTerrain(Position.TryParse("C4", out var c4) ? c4 : default));
        Assert.Equal(TerrainType.Camp, BoardTopology.GetTerrain(Position.TryParse("C9", out var c9) ? c9 : default));
    }

    [Fact]
    public void MountainBoundary_BlocksB6B7AndD6D7_AllowsACE()
    {
        var b6 = new Position(1, 5);
        var b7 = new Position(1, 6);
        var d6 = new Position(3, 5);
        var d7 = new Position(3, 6);

        var a6 = new Position(0, 5);
        var a7 = new Position(0, 6);
        var c6 = new Position(2, 5);
        var c7 = new Position(2, 6);
        var e6 = new Position(4, 5);
        var e7 = new Position(4, 6);

        Assert.True(BoardTopology.IsMountainBlocked(b6, b7));
        Assert.True(BoardTopology.IsMountainBlocked(b7, b6));
        Assert.True(BoardTopology.IsMountainBlocked(d6, d7));
        Assert.True(BoardTopology.IsMountainBlocked(d7, d6));

        Assert.False(BoardTopology.IsMountainBlocked(a6, a7));
        Assert.False(BoardTopology.IsMountainBlocked(c6, c7));
        Assert.False(BoardTopology.IsMountainBlocked(e6, e7));

        var board = new Piece?[Position.BoardCols, Position.BoardRows];
        board[b6.Col, b6.Row] = new Piece(PieceType.Major, Side.Player);
        board[c6.Col, c6.Row] = new Piece(PieceType.Major, Side.Player);

        Assert.False(BoardTopology.TryValidateMove(board, b6, b7, Side.Player, out _, out string mountainReason));
        Assert.Contains("山界", mountainReason);
        Assert.True(BoardTopology.TryValidateMove(board, c6, c7, Side.Player, out bool isRail, out _));
        Assert.True(isRail);
    }

    [Fact]
    public void CampProtection_AndDiagonalAccess_AndHqImmobility_AreEnforced()
    {
        var board = new Piece?[Position.BoardCols, Position.BoardRows];
        var b1Hq = new Position(1, 0);
        var b2 = new Position(1, 1);
        var b3Camp = new Position(1, 2);
        var c4Camp = new Position(2, 3);
        var b4 = new Position(1, 3);

        // 大本营不可移动
        board[b1Hq.Col, b1Hq.Row] = new Piece(PieceType.Major, Side.Player);
        Assert.False(BoardTopology.TryValidateMove(board, b1Hq, b2, Side.Player, out _, out _));

        // 公路斜线仅支持进出行营
        board[b2.Col, b2.Row] = new Piece(PieceType.Captain, Side.Player);
        Assert.True(BoardTopology.TryValidateMove(board, b2, b3Camp, Side.Player, out _, out _));

        // 普通格之间（B4 到 C5 都不是行营? 注意 C5 是兵站, B5 是行营, B4 到 C3 均非行营）不可斜走
        var c3 = new Position(2, 2);
        board[b4.Col, b4.Row] = new Piece(PieceType.Captain, Side.Player);
        Assert.False(BoardTopology.TryValidateMove(board, b4, c3, Side.Player, out _, out _));

        // 行营内棋子受保护不可攻击
        board[c4Camp.Col, c4Camp.Row] = new Piece(PieceType.Sapper, Side.Computer);
        Assert.False(BoardTopology.TryValidateMove(board, b4, c4Camp, Side.Player, out _, out string campReason));
        Assert.Contains("行营", campReason);
    }

    [Fact]
    public void RailwayMovement_NonSapperStraightOnly_SapperBfsTurning()
    {
        var board = new Piece?[Position.BoardCols, Position.BoardRows];
        var a2 = new Position(0, 1);
        var a11 = new Position(0, 10);
        var e11 = new Position(4, 10);
        var a6 = new Position(0, 5);

        // 1. 普通棋子：A2 -> A11 直线铁路畅通
        board[a2.Col, a2.Row] = new Piece(PieceType.MajorGeneral, Side.Player);
        Assert.True(BoardTopology.TryValidateMove(board, a2, a11, Side.Player, out bool isRail, out _));
        Assert.True(isRail);

        // 普通棋子不能在铁路拐弯 (A2 -> E11)
        Assert.False(BoardTopology.TryValidateMove(board, a2, e11, Side.Player, out _, out string turnReason));
        Assert.Contains("拐弯", turnReason);

        // 中途阻挡：A6 放一子，则 A2 -> A11 被阻挡
        board[a6.Col, a6.Row] = new Piece(PieceType.Lieutenant, Side.Player);
        Assert.False(BoardTopology.TryValidateMove(board, a2, a11, Side.Player, out _, out string blockReason));
        Assert.Contains("阻挡", blockReason);

        // 2. 工兵：即使 A6 被阻挡，可以从 A2 -> E2 -> E6 -> C6 -> C7 -> C11? (C11 是铁路，可以从 A2 -> E2 -> E11 -> D11 拐多道弯!)
        board[a2.Col, a2.Row] = new Piece(PieceType.Sapper, Side.Player);
        var d11 = new Position(3, 10);
        board[d11.Col, d11.Row] = new Piece(PieceType.Mine, Side.Computer);
        Assert.True(BoardTopology.TryValidateMove(board, a2, d11, Side.Player, out bool sapperRail, out _));
        Assert.True(sapperRail);

        // 若把 B2 和 A3? (A3 在 A 列铁路上) 全堵死，看能否从 B2->E2 绕？若 B2 也放子且 A6 有子，工兵 A 列上下皆通无旁路则会失败
        var b2 = new Position(1, 1);
        board[b2.Col, b2.Row] = new Piece(PieceType.Lieutenant, Side.Player);
        Assert.False(BoardTopology.TryValidateMove(board, a2, d11, Side.Player, out _, out _));
    }

    [Fact]
    public void CombatResolver_AndFlagReveal_AndVictoryConditions_WorkCorrectly()
    {
        // 大吃小
        var c1 = CombatResolver.Resolve(new Piece(PieceType.Commander, Side.Player), new Piece(PieceType.General, Side.Computer));
        Assert.Equal(CombatOutcome.AttackerWon, c1.Outcome);
        Assert.True(c1.AttackerSurvived);
        Assert.False(c1.DefenderSurvived);

        // 同级同归于尽 + 司令阵亡触发亮旗标记
        var c2 = CombatResolver.Resolve(new Piece(PieceType.Commander, Side.Player), new Piece(PieceType.Commander, Side.Computer));
        Assert.Equal(CombatOutcome.MutualDestruction, c2.Outcome);
        Assert.False(c2.AttackerSurvived);
        Assert.False(c2.DefenderSurvived);

        // 炸弹炸敌方司令 -> 同归于尽 + 敌方亮军旗
        var c3 = CombatResolver.Resolve(new Piece(PieceType.Bomb, Side.Player), new Piece(PieceType.Commander, Side.Computer));
        Assert.Equal(CombatOutcome.MutualDestruction, c3.Outcome);
        Assert.Equal(Side.Computer, c3.RevealedFlagSide);

        // 持久雷规则：非工兵撞雷阵亡且地雷留存
        var c4 = CombatResolver.Resolve(new Piece(PieceType.Commander, Side.Player), new Piece(PieceType.Mine, Side.Computer));
        Assert.Equal(CombatOutcome.HitMineDied, c4.Outcome);
        Assert.False(c4.AttackerSurvived);
        Assert.True(c4.DefenderSurvived);
        Assert.Equal(Side.Player, c4.RevealedFlagSide);

        // 工兵挖雷获胜
        var c5 = CombatResolver.Resolve(new Piece(PieceType.Sapper, Side.Player), new Piece(PieceType.Mine, Side.Computer));
        Assert.Equal(CombatOutcome.MineDefused, c5.Outcome);
        Assert.True(c5.AttackerSurvived);
        Assert.False(c5.DefenderSurvived);

        // 炸弹炸雷同归
        var c6 = CombatResolver.Resolve(new Piece(PieceType.Bomb, Side.Player), new Piece(PieceType.Mine, Side.Computer));
        Assert.Equal(CombatOutcome.MutualDestruction, c6.Outcome);
        Assert.False(c6.AttackerSurvived);
        Assert.False(c6.DefenderSurvived);

        // 完整引擎测试：司令阵亡亮旗 & 夺旗获胜
        var state = new GameState { Phase = GamePhase.Playing, CurrentTurn = Side.Player };
        state.Board[1, 0] = new Piece(PieceType.Flag, Side.Player);
        state.Board[1, 11] = new Piece(PieceType.Flag, Side.Computer);
        state.Board[2, 5] = new Piece(PieceType.Bomb, Side.Player);
        state.Board[2, 6] = new Piece(PieceType.Commander, Side.Computer);
        state.Board[0, 10] = new Piece(PieceType.Sapper, Side.Player);
        state.Board[0, 1] = new Piece(PieceType.Major, Side.Computer);

        Assert.True(GameEngine.TryExecuteMove(state, new Position(2, 5), new Position(2, 6), out MoveExecutionResult res1));
        Assert.True(res1.FlagRevealedEvent);
        Assert.True(state.ComputerFlagRevealed);
        Assert.False(res1.GameEnded);

        // 换电脑乱走一步
        Assert.True(GameEngine.TryExecuteMove(state, new Position(0, 1), new Position(0, 2), out _));
        // 工兵沿 A11 -> B11 逼近，再下一步直接演示 B11 -> B12 夺旗
        state.Board[1, 10] = new Piece(PieceType.Sapper, Side.Player);
        Assert.True(GameEngine.TryExecuteMove(state, new Position(1, 10), new Position(1, 11), out MoveExecutionResult winRes));
        Assert.True(winRes.GameEnded);
        Assert.Equal(Side.Player, winRes.Winner);
        Assert.Equal(GamePhase.GameOver, state.Phase);
    }

    [Fact]
    public void DeploymentValidation_AllBuiltInPresetsValid_AndManualSwapRulesEnforced()
    {
        FormationPreset[] presets =
        [
            FormationPreset.Balanced,
            FormationPreset.TriangleDefense,
            FormationPreset.TwinWingBlitz
        ];

        foreach (FormationPreset preset in presets)
        {
            GameState state = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Major, preset);
            Assert.True(DeploymentValidator.ValidateSideDeployment(state.Board, Side.Player, out string pErr), pErr);
            Assert.True(DeploymentValidator.ValidateSideDeployment(state.Board, Side.Computer, out string cErr), cErr);
        }

        // 手动布阵规则校验
        GameState manualState = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Major, FormationPreset.CustomManual);
        Assert.Equal(GamePhase.Deploying, manualState.Phase);

        // 军旗在 B1(1,0)，尝试与 A1(0,0) 地雷互换应拒绝（军旗不能出大本营）
        Assert.False(GameEngine.TrySwapDeploymentPieces(manualState, new Position(1, 0), new Position(0, 0), out string flagErr));
        Assert.Contains("大本营", flagErr);

        // 地雷在 A1(0,0)，尝试与 A3(0,2) 营长互换应拒绝（地雷只能在第 1~2 行）
        Assert.False(GameEngine.TrySwapDeploymentPieces(manualState, new Position(0, 0), new Position(0, 2), out string mineErr));
        Assert.Contains("第 1 行或第 2 行", mineErr);

        // 炸弹在 C3(2,2)，尝试与 C6(2,5) 师长互换应拒绝（炸弹不能上第 6 行）
        Assert.False(GameEngine.TrySwapDeploymentPieces(manualState, new Position(2, 2), new Position(2, 5), out string bombErr));
        Assert.Contains("第 6 行", bombErr);

        // 合法互换：A6(0,5) 军长 与 E6(4,5) 司令互换，再确认开战
        Assert.True(GameEngine.TrySwapDeploymentPieces(manualState, new Position(0, 5), new Position(4, 5), out _));
        Assert.True(GameEngine.TryConfirmDeployment(manualState, out _));
        Assert.Equal(GamePhase.Playing, manualState.Phase);
    }

    [Theory]
    [InlineData(AiDifficulty.Sapper, "工兵", "第 1 关：工兵")]
    [InlineData(AiDifficulty.Lieutenant, "排长", "第 2 关：排长")]
    [InlineData(AiDifficulty.Captain, "连长", "第 3 关：连长")]
    [InlineData(AiDifficulty.Major, "营长", "第 4 关：营长")]
    [InlineData(AiDifficulty.Colonel, "团长", "第 5 关：团长")]
    [InlineData(AiDifficulty.Brigadier, "旅长", "第 6 关：旅长")]
    [InlineData(AiDifficulty.MajorGeneral, "师长", "第 7 关：师长")]
    [InlineData(AiDifficulty.General, "军长", "第 8 关：军长")]
    [InlineData(AiDifficulty.Commander, "司令", "第 9 关：司令")]
    public void AiPlayer_ReturnsValidMove_ForAllDifficultyLevels(AiDifficulty difficulty, string expectedChineseName, string expectedLevelText)
    {
        Assert.Equal(expectedChineseName, difficulty.ToChineseName());
        Assert.Equal(expectedLevelText, difficulty.ToLevelDisplayText());

        GameState state = GameEngine.CreateNewGame(GameMode.Open, difficulty, FormationPreset.Balanced, rng: new Random(42));
        state.CurrentTurn = Side.Computer;

        var ai = new AiPlayer();
        LegalMove? move = ai.ChooseMove(state, difficulty);

        Assert.NotNull(move);
        Assert.True(BoardTopology.TryValidateMove(state.Board, move.Value.From, move.Value.To, Side.Computer, out _, out string err), err);
    }

    [Fact]
    public void SaveService_RoundTripsGameState_Accurately()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"junqi_test_{Guid.NewGuid():N}");
        try
        {
            var save = new SaveService(tempDir);
            GameState original = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Colonel, FormationPreset.TriangleDefense, rng: new Random(7));
            Assert.True(GameEngine.TryExecuteMove(original, new Position(0, 5), new Position(0, 6), out _));
            original.SavedCursor = new Position(4, 3);

            save.SaveAutoSave(original);
            Assert.True(save.HasResumableGame());

            GameState? loaded = save.LoadAutoSave();
            Assert.NotNull(loaded);
            Assert.Equal(original.Difficulty, loaded.Difficulty);
            Assert.Equal(original.PlayerFormation, loaded.PlayerFormation);
            Assert.Equal(original.SavedCursor, loaded.SavedCursor);
            Assert.Equal(original.History.Count, loaded.History.Count);
            Assert.Equal(original.History[0].Summary, loaded.History[0].Summary);
            Assert.Equal(original.CurrentTurn, loaded.CurrentTurn);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AudioService_SilentlySkipsMissingFiles_WithoutThrowing()
    {
        string tempSoundsDir = Path.Combine(Path.GetTempPath(), $"junqi_empty_sounds_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempSoundsDir);
        try
        {
            using var audio = new AudioService(tempSoundsDir);
            Assert.False(audio.HasSoundFile("cursor_rail"));

            // 缺失任何音频均应静默跳过不抛异常
            audio.Play("cursor_rail");
            audio.Play("battle_win");
            audio.Play("game_victory");
            audio.Play("non_existent_key");
        }
        finally
        {
            if (Directory.Exists(tempSoundsDir))
                Directory.Delete(tempSoundsDir, recursive: true);
        }
    }

    [Fact]
    public void MidlineAndCenterRailBridge_EnforceStrictConnectivity()
    {
        var board = new Piece?[Position.BoardCols, Position.BoardRows];
        var c5 = new Position(2, 4);
        var c6 = new Position(2, 5);
        var c7 = new Position(2, 6);
        var b7 = new Position(1, 6);
        var a7 = new Position(0, 6);

        board[c6.Col, c6.Row] = new Piece(PieceType.Colonel, Side.Player);
        // C6 不能斜向跨界走到 B7
        Assert.False(BoardTopology.TryValidateMove(board, c6, b7, Side.Player, out _, out _));
        // C6 不能沿 C 列直接直线走两格到 C8（C8 不是铁路）
        Assert.False(BoardTopology.TryValidateMove(board, c6, new Position(2, 7), Side.Player, out _, out _));
        // C5（普通兵站）与 C6（铁路）走 1 步是公路，C5 不能一步飞到 C7
        board[c5.Col, c5.Row] = new Piece(PieceType.Major, Side.Player);
        Assert.False(BoardTopology.TryValidateMove(board, c5, c7, Side.Player, out _, out _));

        // C6 -> C7 -> A7 拐弯：普通团长不能拐弯，工兵可以拐弯！
        Assert.False(BoardTopology.TryValidateMove(board, c6, a7, Side.Player, out _, out _));
        board[c6.Col, c6.Row] = new Piece(PieceType.Sapper, Side.Player);
        Assert.True(BoardTopology.TryValidateMove(board, c6, a7, Side.Player, out bool isRail, out _));
        Assert.True(isRail);
    }

    [Fact]
    public void NoMovablePiecesLeft_EndsGameWithVictory()
    {
        var state = new GameState { Phase = GamePhase.Playing, CurrentTurn = Side.Player };
        state.Board[1, 0] = new Piece(PieceType.Flag, Side.Player);
        state.Board[1, 11] = new Piece(PieceType.Flag, Side.Computer);
        // 电脑只剩大本营的 D12 师长（不可动）和 A12 地雷（不可动），以及前线最后 1 个排长
        state.Board[3, 11] = new Piece(PieceType.MajorGeneral, Side.Computer);
        state.Board[0, 11] = new Piece(PieceType.Mine, Side.Computer);
        state.Board[2, 6] = new Piece(PieceType.Lieutenant, Side.Computer);
        state.Board[2, 5] = new Piece(PieceType.Commander, Side.Player);

        Assert.True(GameEngine.TryExecuteMove(state, new Position(2, 5), new Position(2, 6), out MoveExecutionResult res));
        Assert.True(res.GameEnded);
        Assert.Equal(Side.Player, res.Winner);
        Assert.Contains("无子可走", state.GameOverReason);
    }

    [Fact]
    public void SelfPlayStressTest_30Turns_RemainStrictlyValid()
    {
        GameState state = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Major, FormationPreset.TwinWingBlitz, rng: new Random(123));
        var ai = new AiPlayer();
        var rng = new Random(99);

        for (int i = 0; i < 30 && state.Phase == GamePhase.Playing; i++)
        {
            if (state.CurrentTurn == Side.Computer)
            {
                LegalMove? move = ai.ChooseMove(state, AiDifficulty.Major);
                Assert.NotNull(move);
                Assert.True(GameEngine.TryExecuteMove(state, move.Value.From, move.Value.To, out _));
            }
            else
            {
                List<LegalMove> playerMoves = GameEngine.GetAllLegalMoves(state, Side.Player);
                Assert.NotEmpty(playerMoves);
                LegalMove pick = playerMoves[rng.Next(playerMoves.Count)];
                Assert.True(GameEngine.TryExecuteMove(state, pick.From, pick.To, out _));
            }
        }

        Assert.True(state.History.Count > 0);
    }

    [Fact]
    public void All27SoundAssets_ExistInSoundsDirectory_AndDecodeWithNAudio()
    {
        string? dir = AppContext.BaseDirectory;
        string? soundsDir = null;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            string candidate = Path.Combine(dir, "sounds");
            if (Directory.Exists(candidate))
            {
                soundsDir = candidate;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }

        Assert.NotNull(soundsDir);

        string[] requiredKeys =
        [
            "cursor_station", "cursor_rail", "cursor_camp", "cursor_hq", "cursor_blocked",
            "piece_select", "piece_deselect", "move_normal", "move_rail", "move_camp", "action_invalid",
            "battle_win", "battle_lose", "battle_draw", "mine_explode", "mine_defuse", "flag_reveal",
            "menu_open", "menu_nav", "menu_confirm", "menu_close", "zone_switch",
            "game_start", "turn_player", "game_victory", "game_defeat", "piece_flip"
        ];

        using var audio = new AudioService(soundsDir);
        foreach (string key in requiredKeys)
        {
            Assert.True(audio.HasSoundFile(key), $"Missing sound file for key: {key}");

            string wavPath = Path.Combine(soundsDir, $"{key}.wav");
            Assert.True(File.Exists(wavPath), $"Expected WAV missing: {wavPath}");

            using var reader = new NAudio.Wave.WaveFileReader(wavPath);
            Assert.True(reader.TotalTime.TotalMilliseconds > 20, $"Sound too short: {key}");
            Assert.Equal(44100, reader.WaveFormat.SampleRate);
        }
    }

    [Fact]
    public void BoardControl_SwitchSelectionDirectly_WhenPressingEnterOnAnotherMovableOwnPiece()
    {
        GameState state = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Major, FormationPreset.Balanced, rng: new Random(1));
        using var speech = new SpeechService();
        using var audio = new AudioService(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var boardCtrl = new BoardControl(state, speech, audio);

        var e6 = new Position(4, 5); // 己方司令
        var a6 = new Position(0, 5); // 己方军长
        var a1 = new Position(0, 0); // 己方地雷（不可移动）
        var d1 = new Position(3, 0); // 己方大本营连长（不可移动）

        // 1. 第一次回车选中 E6
        boardCtrl.MoveCursorForTest(e6);
        boardCtrl.HandleEnterKey();
        Assert.Equal(e6, boardCtrl.SelectedPosition);

        // 2. 移到 A6 直接回车改选，无需先取消
        boardCtrl.MoveCursorForTest(a6);
        boardCtrl.HandleEnterKey();
        Assert.Equal(a6, boardCtrl.SelectedPosition);

        // 3. 移到不可移动的己方棋子（A1 地雷 / D1 大本营）回车应拒绝改选并保留 A6
        boardCtrl.MoveCursorForTest(a1);
        boardCtrl.HandleEnterKey();
        Assert.Equal(a6, boardCtrl.SelectedPosition);

        boardCtrl.MoveCursorForTest(d1);
        boardCtrl.HandleEnterKey();
        Assert.Equal(a6, boardCtrl.SelectedPosition);

        // 4. 回到 A6 再回车可取消选中
        boardCtrl.MoveCursorForTest(a6);
        boardCtrl.HandleEnterKey();
        Assert.Null(boardCtrl.SelectedPosition);

        // 5. 重选 E6 后按 Esc 也可取消选中
        boardCtrl.MoveCursorForTest(e6);
        boardCtrl.HandleEnterKey();
        Assert.Equal(e6, boardCtrl.SelectedPosition);
        boardCtrl.HandleEscapeKey();
        Assert.Null(boardCtrl.SelectedPosition);
    }

    [Fact]
    public void SaveService_BaselineSnapshotRollback_DiscardsUnsavedSessionChanges()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"junqi_rollback_{Guid.NewGuid():N}");
        try
        {
            var save = new SaveService(tempDir);

            // 场景 A：原本无存档，开新局后选不保存退出，回滚后应保持无存档
            string? initialNull = save.ReadRawAutoSaveJson();
            Assert.Null(initialNull);

            GameState tempGame = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Lieutenant, FormationPreset.Balanced);
            save.SaveAutoSave(tempGame);
            Assert.True(save.HasAutoSaveFile());

            save.RestoreRawAutoSaveJson(initialNull);
            Assert.False(save.HasAutoSaveFile());

            // 场景 B：原本有第 1 步存档，新开一局后选不保存退出，应精准恢复第 1 步旧存档
            Assert.True(GameEngine.TryExecuteMove(tempGame, new Position(0, 5), new Position(0, 6), out _));
            save.SaveAutoSave(tempGame);
            string? snapshot = save.ReadRawAutoSaveJson();
            Assert.NotNull(snapshot);

            GameState newSession = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Colonel, FormationPreset.TwinWingBlitz);
            save.SaveAutoSave(newSession);
            Assert.Empty(save.LoadAutoSave()!.History);

            save.RestoreRawAutoSaveJson(snapshot);
            GameState? restored = save.LoadAutoSave();
            Assert.NotNull(restored);
            Assert.Single(restored.History);
            Assert.Equal(FormationPreset.Balanced, restored.PlayerFormation);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void NotStartedPhase_BlocksMoves_AndHasResumableGameRespectsPhase()
    {
        var idleState = new GameState { Phase = GamePhase.NotStarted };
        Assert.False(GameEngine.TryExecuteMove(idleState, new Position(0, 5), new Position(0, 6), out MoveExecutionResult res));
        Assert.Contains("尚未开始", res.ErrorMessage);

        string tempDir = Path.Combine(Path.GetTempPath(), $"junqi_phase_{Guid.NewGuid():N}");
        try
        {
            var save = new SaveService(tempDir);
            save.SaveAutoSave(idleState);
            Assert.False(save.HasResumableGame());

            var deployState = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Major, FormationPreset.CustomManual);
            save.SaveAutoSave(deployState);
            Assert.True(save.HasResumableGame());

            deployState.Phase = GamePhase.GameOver;
            save.SaveAutoSave(deployState);
            Assert.False(save.HasResumableGame());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void DarkMode_HidesEnemyIdentities_RevealsFlagOnCommanderDeath_AndAiDoesNotCheat()
    {
        GameState state = GameEngine.CreateNewGame(GameMode.Dark, AiDifficulty.Major, FormationPreset.Balanced, rng: new Random(5));
        Assert.Equal(GamePhase.Playing, state.Phase);

        // 己方棋子可见，敌方棋子显示“敌方暗棋”
        Assert.Contains("己方司令", GameEngine.FormatCellDescription(state, new Position(4, 5)));
        Assert.Contains("敌方暗棋", GameEngine.FormatCellDescription(state, new Position(2, 6)));

        // 构建玩家撞敌方暗棋（如敌方地雷）阵亡，应播报“不敌敌方暗棋而阵亡”且不放爆炸音
        var custom = new GameState { Mode = GameMode.Dark, Phase = GamePhase.Playing, CurrentTurn = Side.Player };
        custom.Board[1, 0] = new Piece(PieceType.Flag, Side.Player, isRevealedToOpponent: false);
        custom.Board[1, 11] = new Piece(PieceType.Flag, Side.Computer, isRevealedToOpponent: false);
        custom.Board[0, 10] = new Piece(PieceType.Mine, Side.Computer, isRevealedToOpponent: false);
        custom.Board[0, 9] = new Piece(PieceType.Captain, Side.Player, isRevealedToOpponent: false);
        custom.Board[2, 5] = new Piece(PieceType.Bomb, Side.Player, isRevealedToOpponent: false);
        custom.Board[2, 6] = new Piece(PieceType.Commander, Side.Computer, isRevealedToOpponent: false);
        custom.Board[4, 10] = new Piece(PieceType.Major, Side.Computer, isRevealedToOpponent: false);

        Assert.True(GameEngine.TryExecuteMove(custom, new Position(0, 9), new Position(0, 10), out MoveExecutionResult mineHit));
        Assert.Contains("敌方暗棋", mineHit.SpeechReport);
        Assert.DoesNotContain("地雷", mineHit.SpeechReport);
        Assert.Equal("battle_lose", mineHit.SoundKey);

        // 电脑移动一子后战报称“电脑暗棋”
        Assert.True(GameEngine.TryExecuteMove(custom, new Position(4, 10), new Position(4, 9), out MoveExecutionResult aiMove));
        Assert.Contains("电脑暗棋", aiMove.SpeechReport);
        Assert.DoesNotContain("营长", aiMove.SpeechReport);

        // 玩家炸掉敌方司令，敌方军旗亮明
        Assert.True(GameEngine.TryExecuteMove(custom, new Position(2, 5), new Position(2, 6), out MoveExecutionResult bombCmd));
        Assert.True(bombCmd.FlagRevealedEvent);
        Assert.True(custom.ComputerFlagRevealed);
        Assert.Contains("敌方军旗（已亮明）", GameEngine.FormatCellDescription(custom, new Position(1, 11)));

        // 暗棋 AI 信念采样 + 决策正常合法
        var ai = new AiPlayer();
        AiTurnDecision? decision = ai.ChooseTurnAction(state, AiDifficulty.Major);
        Assert.NotNull(decision);
        Assert.False(decision.Value.IsFlip);
    }

    [Fact]
    public void FlipMode_Shuffles50Pieces_EnforcesUnflippedAndHqAndMineClearRules()
    {
        GameState state = GameEngine.CreateNewGame(GameMode.Flip, AiDifficulty.Major, FormationPreset.Balanced, rng: new Random(11));
        Assert.Equal(GamePhase.Playing, state.Phase);
        Assert.Equal(50, BoardTopology.CountUnflippedPieces(state.Board));

        // 验证 10 个行营均为空
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                if (BoardTopology.GetTerrain(new Position(c, r)) == TerrainType.Camp)
                    Assert.Null(state.Board[c, r]);
            }
        }

        // 未翻开格扫盘播报“未翻开棋子”
        var c2 = new Position(2, 1);
        Assert.Contains("未翻开棋子", GameEngine.FormatCellDescription(state, c2));

        // 翻开 C2
        Assert.True(GameEngine.TryFlipPiece(state, c2, out MoveExecutionResult flipRes));
        Assert.Equal("piece_flip", flipRes.SoundKey);
        Assert.Equal(49, BoardTopology.CountUnflippedPieces(state.Board));
        Assert.True(state.Board[c2.Col, c2.Row]!.IsFaceUp);
        Assert.Equal(Side.Computer, state.CurrentTurn);

        // AI 在翻棋模式下可正常决策
        var ai = new AiPlayer();
        AiTurnDecision? aiDecision = ai.ChooseTurnAction(state, AiDifficulty.Major);
        Assert.NotNull(aiDecision);

        // 专测规则：翻棋下大本营内可移动棋子可移出；敌方有地雷时禁止扛旗；清雷后可扛旗获胜
        var custom = new GameState { Mode = GameMode.Flip, Phase = GamePhase.Playing, CurrentTurn = Side.Player };
        custom.Board[1, 0] = new Piece(PieceType.Major, Side.Player, isFaceUp: true); // 大本营 B1 内的营长
        custom.Board[1, 1] = new Piece(PieceType.Flag, Side.Computer, isFaceUp: true); // 敌军旗在 B2
        custom.Board[0, 1] = new Piece(PieceType.Mine, Side.Computer, isFaceUp: true); // 敌地雷在 A2
        custom.Board[0, 2] = new Piece(PieceType.Sapper, Side.Player, isFaceUp: true); // 己方工兵在 A3
        custom.Board[4, 11] = new Piece(PieceType.Lieutenant, Side.Computer, isFaceUp: true);

        // 还有地雷时 B1 营长不能吃 B2 军旗
        Assert.False(GameEngine.TryExecuteMove(custom, new Position(1, 0), new Position(1, 1), out MoveExecutionResult blockedFlag));
        Assert.Contains("地雷", blockedFlag.ErrorMessage);

        // 但 B1 大本营营长可以移动到空位 C1（大本营允许移动）
        Assert.True(BoardTopology.TryValidateMove(custom.Board, new Position(1, 0), new Position(2, 0), Side.Player, out _, out _, GameMode.Flip));

        // 工兵挖掉敌方唯一地雷 A2
        Assert.True(GameEngine.TryExecuteMove(custom, new Position(0, 2), new Position(0, 1), out _));
        // 电脑动一步
        Assert.True(GameEngine.TryExecuteMove(custom, new Position(4, 11), new Position(4, 10), out _));
        // 现在地雷清零，B1 大本营里的营长可直接吃 B2 军旗获胜！
        Assert.True(GameEngine.TryExecuteMove(custom, new Position(1, 0), new Position(1, 1), out MoveExecutionResult flagWin));
        Assert.True(flagWin.GameEnded);
        Assert.Equal(Side.Player, flagWin.Winner);
    }

    [Fact]
    public void FlipAllThenPlayMode_RequiresAll50FlipsBeforeMoving_ThenTransitionsToPlaying()
    {
        GameState state = GameEngine.CreateNewGame(GameMode.FlipAllThenPlay, AiDifficulty.Major, FormationPreset.Balanced, rng: new Random(17));
        Assert.Equal(GamePhase.FlippingAll, state.Phase);
        Assert.Equal(50, BoardTopology.CountUnflippedPieces(state.Board));

        // 翻棋阶段未翻完前不允许走子
        Assert.False(GameEngine.TryExecuteMove(state, new Position(2, 1), new Position(2, 2), out MoveExecutionResult moveBlocked));
        Assert.Contains("翻棋阶段", moveBlocked.ErrorMessage);

        List<Position> unflipped = GameEngine.GetUnflippedPositions(state);
        Assert.Equal(50, unflipped.Count);

        for (int i = 0; i < 49; i++)
        {
            Assert.True(GameEngine.TryFlipPiece(state, unflipped[i], out MoveExecutionResult stepRes));
            Assert.Equal(GamePhase.FlippingAll, state.Phase);
            Assert.False(stepRes.AllPiecesFlippedTransition);
        }

        // 第 50 步翻完，应立即转入 Playing 阶段且轮到玩家先走
        Assert.True(GameEngine.TryFlipPiece(state, unflipped[49], out MoveExecutionResult finalFlip));
        Assert.True(finalFlip.AllPiecesFlippedTransition);
        Assert.Equal(0, BoardTopology.CountUnflippedPieces(state.Board));
        Assert.Equal(GamePhase.Playing, state.Phase);
        Assert.Equal(Side.Player, state.CurrentTurn);

        // 转正开战后玩家可以正常获取合法走法并行棋
        List<LegalMove> playerMoves = GameEngine.GetAllLegalMoves(state, Side.Player);
        Assert.NotEmpty(playerMoves);
        Assert.True(GameEngine.TryExecuteMove(state, playerMoves[0].From, playerMoves[0].To, out _));
    }

    [Fact]
    public void FlipAllThenPlayMode_OneClickRevealRemaining_StartsPlayingImmediately()
    {
        GameState state = GameEngine.CreateNewGame(GameMode.FlipAllThenPlay, AiDifficulty.Lieutenant, FormationPreset.Balanced, rng: new Random(23));
        List<Position> unflipped = GameEngine.GetUnflippedPositions(state);

        // 双方各翻 1 枚后调用一键全翻
        Assert.True(GameEngine.TryFlipPiece(state, unflipped[0], out _));
        Assert.True(GameEngine.TryFlipPiece(state, unflipped[1], out _));
        Assert.Equal(48, BoardTopology.CountUnflippedPieces(state.Board));

        Assert.True(GameEngine.TryFlipAllRemainingAndStart(state, out string msg));
        Assert.Contains("48", msg);
        Assert.Equal(0, BoardTopology.CountUnflippedPieces(state.Board));
        Assert.Equal(GamePhase.Playing, state.Phase);
        Assert.Equal(Side.Player, state.CurrentTurn);
    }

    [Fact]
    public void PureNumberCoordinates_FormatAndBackwardCompatibleParse_HaveNoLetters()
    {
        Assert.Equal("2，1", new Position(1, 0).ToCoordString());
        Assert.Equal("2，2", new Position(1, 1).ToCoordString());
        Assert.Equal("3，2", new Position(2, 1).ToCoordString());
        Assert.Equal("4，12", new Position(3, 11).ToCoordString());

        Assert.True(Position.TryParse("2，1", out Position p21Cn));
        Assert.Equal(new Position(1, 0), p21Cn);
        Assert.True(Position.TryParse("2,1", out Position p21En));
        Assert.Equal(new Position(1, 0), p21En);
        Assert.True(Position.TryParse("4，12", out Position p412Cn));
        Assert.Equal(new Position(3, 11), p412Cn);
        Assert.True(Position.TryParse("4,12", out Position p412En));
        Assert.Equal(new Position(3, 11), p412En);

        // 全盘 60 格 X,Y 往返解析一致
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                var pos = new Position(c, r);
                Assert.True(Position.TryParse(pos.ToCoordString(), out Position roundTrip));
                Assert.Equal(pos, roundTrip);
            }
        }

        // 兼容“X行Y列”格式与旧版字母坐标，保障已有存档/自定义布阵正常读取
        Assert.True(Position.TryParse("1行2列", out Position p12RowCol));
        Assert.Equal(new Position(1, 0), p12RowCol);
        Assert.True(Position.TryParse("12行4列", out Position p124RowCol));
        Assert.Equal(new Position(3, 11), p124RowCol);
        Assert.True(Position.TryParse("B1", out Position legB1));
        Assert.Equal(new Position(1, 0), legB1);
        Assert.True(Position.TryParse("d12", out Position legD12));
        Assert.Equal(new Position(3, 11), legD12);

        Assert.False(Position.TryParse("0,1", out _));
        Assert.False(Position.TryParse("6,1", out _));
        Assert.False(Position.TryParse("1,0", out _));
        Assert.False(Position.TryParse("1,13", out _));
        Assert.False(Position.TryParse("1,", out _));
        Assert.False(Position.TryParse(",2", out _));
        Assert.False(Position.TryParse("1,2,3", out _));
        Assert.False(Position.TryParse("0行1列", out _));
        Assert.False(Position.TryParse("1行2", out _));

        GameState state = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Major, FormationPreset.Balanced);
        string cellDesc = GameEngine.FormatCellDescription(state, new Position(4, 5));
        Assert.Contains("5，6", cellDesc);
        Assert.Contains("己方司令", cellDesc);
        Assert.DoesNotContain("行", cellDesc);
        Assert.DoesNotContain("列", cellDesc);
        Assert.DoesNotMatch("[A-Za-z]", cellDesc);

        var board = new Piece?[Position.BoardCols, Position.BoardRows];
        board[1, 5] = new Piece(PieceType.Major, Side.Player);
        Assert.False(BoardTopology.TryValidateMove(board, new Position(1, 5), new Position(1, 6), Side.Player, out _, out string mountainReason));
        Assert.Contains("1、3、5 列", mountainReason);
        Assert.DoesNotMatch("[A-Za-z]", mountainReason);
    }

    [Fact]
    public void BoardControl_QuickJumpKeyMap_MapsMainNumberRowOnly()
    {
        (Keys key, PieceType expected)[] expectedMappings =
        [
            (Keys.D1, PieceType.Commander),
            (Keys.D2, PieceType.General),
            (Keys.D3, PieceType.MajorGeneral),
            (Keys.D4, PieceType.Brigadier),
            (Keys.D5, PieceType.Colonel),
            (Keys.D6, PieceType.Major),
            (Keys.D7, PieceType.Captain),
            (Keys.D8, PieceType.Lieutenant),
            (Keys.D9, PieceType.Sapper),
            (Keys.D0, PieceType.Bomb),
            (Keys.OemMinus, PieceType.Mine),
            (Keys.Oemplus, PieceType.Flag)
        ];

        foreach ((Keys key, PieceType expected) in expectedMappings)
        {
            Assert.True(BoardControl.TryMapQuickJumpKey(key, out PieceType mapped));
            Assert.Equal(expected, mapped);
        }

        Keys[] unmappedKeys = [Keys.NumPad1, Keys.NumPad0, Keys.Subtract, Keys.Add, Keys.F1, Keys.F10, Keys.F12, Keys.Space];
        foreach (Keys key in unmappedKeys)
        {
            Assert.False(BoardControl.TryMapQuickJumpKey(key, out _));
        }
    }

    [Fact]
    public void BoardControl_QuickJumpFriendlyCycling_AndPreservesSelection()
    {
        GameState state = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Major, FormationPreset.Balanced, rng: new Random(1));
        using var speech = new SpeechService();
        using var audio = new AudioService(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var boardCtrl = new BoardControl(state, speech, audio);

        var commanderPos = new Position(4, 5);
        boardCtrl.MoveCursorForTest(commanderPos);
        boardCtrl.HandleEnterKey();
        Assert.Equal(commanderPos, boardCtrl.SelectedPosition);

        // 连按三次跳转己方工兵，应依次循环经过全部 3 个工兵且第 4 次回到第 1 个
        var visited = new List<Position>();
        for (int i = 0; i < 4; i++)
        {
            Assert.True(boardCtrl.HandleQuickJump(PieceType.Sapper, Side.Player));
            visited.Add(boardCtrl.CursorPosition);
            Assert.Equal(PieceType.Sapper, state.Board[boardCtrl.CursorPosition.Col, boardCtrl.CursorPosition.Row]!.Type);
        }

        Assert.Equal(3, visited.Take(3).Distinct().Count());
        Assert.Equal(visited[0], visited[3]);
        Assert.Equal(commanderPos, boardCtrl.SelectedPosition); // 快捷跳转不得清除已选棋子

        // 验证排序顺序：从第 1 行到第 12 行，同一行从第 1 列到第 5 列
        for (int i = 1; i < 3; i++)
        {
            Assert.True(visited[i].Row > visited[i - 1].Row ||
                        (visited[i].Row == visited[i - 1].Row && visited[i].Col > visited[i - 1].Col));
        }

        // 单枚兵种（司令）已在上面再按仍返回 true 并停留在原格
        Assert.True(boardCtrl.HandleQuickJump(PieceType.Commander, Side.Player));
        Assert.Equal(commanderPos, boardCtrl.CursorPosition);
        Assert.True(boardCtrl.HandleQuickJump(PieceType.Commander, Side.Player));
        Assert.Equal(commanderPos, boardCtrl.CursorPosition);

        // 移除司令与全部工兵后应返回 false 且给出阵亡原因
        state.Board[commanderPos.Col, commanderPos.Row] = null;
        foreach (Position sapperPos in visited.Take(3))
        {
            state.Board[sapperPos.Col, sapperPos.Row] = null;
        }

        Assert.False(boardCtrl.HandleQuickJump(PieceType.Commander, Side.Player));
        Assert.False(boardCtrl.HandleQuickJump(PieceType.Sapper, Side.Player));
        GameEngine.FindJumpTargets(state, Side.Player, PieceType.Commander, out string? cmdReason);
        Assert.Equal("己方司令已阵亡", cmdReason);
        GameEngine.FindJumpTargets(state, Side.Player, PieceType.Sapper, out string? sapReason);
        Assert.Equal("己方工兵已全部阵亡", sapReason);
    }

    [Fact]
    public void FindJumpTargets_EnforcesOpenDarkFlipDeployingAndNotStartedRules()
    {
        // 1. NotStarted
        var idleState = new GameState { Phase = GamePhase.NotStarted };
        Assert.Empty(GameEngine.FindJumpTargets(idleState, Side.Player, PieceType.Commander, out string? idleReason));
        Assert.Contains("尚未开始", idleReason);

        // 2. Deploying：可定位己方，不可定位敌方
        GameState deployState = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Major, FormationPreset.CustomManual);
        List<Position> deployFlags = GameEngine.FindJumpTargets(deployState, Side.Player, PieceType.Flag, out string? deployPlayerErr);
        Assert.Single(deployFlags);
        Assert.Null(deployPlayerErr);
        Assert.Empty(GameEngine.FindJumpTargets(deployState, Side.Computer, PieceType.Flag, out string? deployEnemyErr));
        Assert.Contains("布阵阶段仅可定位己方棋子", deployEnemyErr);

        // 3. Open：敌方地雷×3、军旗×1 可定位
        GameState openState = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Major, FormationPreset.Balanced);
        List<Position> enemyMines = GameEngine.FindJumpTargets(openState, Side.Computer, PieceType.Mine, out _);
        Assert.Equal(3, enemyMines.Count);
        Assert.Single(GameEngine.FindJumpTargets(openState, Side.Computer, PieceType.Flag, out _));

        // 4. Dark：严格保密敌方暗棋，军旗仅在敌方司令阵亡亮旗后可定位；终局后全部可定位复盘
        GameState darkState = GameEngine.CreateNewGame(GameMode.Dark, AiDifficulty.Major, FormationPreset.Balanced);
        Assert.Empty(GameEngine.FindJumpTargets(darkState, Side.Computer, PieceType.Commander, out string? darkSecretErr));
        Assert.Contains("暗棋模式不可定位敌方暗棋", darkSecretErr);
        Assert.Empty(GameEngine.FindJumpTargets(darkState, Side.Computer, PieceType.Flag, out string? darkFlagErr));
        Assert.Contains("暗棋模式不可定位未亮明的敌方军旗", darkFlagErr);

        darkState.ComputerFlagRevealed = true;
        Assert.Single(GameEngine.FindJumpTargets(darkState, Side.Computer, PieceType.Flag, out _));

        darkState.Phase = GamePhase.GameOver;
        Assert.Single(GameEngine.FindJumpTargets(darkState, Side.Computer, PieceType.Commander, out _));

        // 5. Flip & FlipAllThenPlay：未翻开时均不泄露；翻开后仅翻开格可定位
        foreach (GameMode flipMode in new[] { GameMode.Flip, GameMode.FlipAllThenPlay })
        {
            GameState flipState = GameEngine.CreateNewGame(flipMode, AiDifficulty.Major, FormationPreset.Balanced, rng: new Random(7));
            Assert.Empty(GameEngine.FindJumpTargets(flipState, Side.Player, PieceType.Commander, out string? flipPlayerErr));
            Assert.Contains("暂无已翻开", flipPlayerErr);
            Assert.Empty(GameEngine.FindJumpTargets(flipState, Side.Computer, PieceType.Commander, out string? flipAiErr));
            Assert.Contains("暂无已翻开", flipAiErr);

            // 手动翻开 C2（2行3列），验证立即可精准定位
            var target = new Position(2, 1);
            Piece flipped = flipState.Board[target.Col, target.Row]!;
            flipped.IsFaceUp = true;
            flipped.IsRevealedToOpponent = true;

            List<Position> foundAfterFlip = GameEngine.FindJumpTargets(flipState, flipped.Owner, flipped.Type, out _);
            Assert.Single(foundAfterFlip);
            Assert.Equal(target, foundAfterFlip[0]);
        }
    }

    [Fact]
    public void BoardQuickJumpKeyHook_SwallowsJumpKeysAndShiftRepeats_PassesZdsrAndSystemHotkeys()
    {
        const int wmKeyDown = 0x0100;
        const int wmKeyUp = 0x0101;
        const int vkD1 = 0x31;
        const int vkOemMinus = 0xBD;
        const int vkOemPlus = 0xBB;
        const int vkLShift = 0xA0;

        // 验证 Win32 VK 码与 WinForms Keys 枚举一致
        Assert.Equal(vkD1, (int)Keys.D1);
        Assert.Equal(0x30, (int)Keys.D0);
        Assert.Equal(vkOemMinus, (int)Keys.OemMinus);
        Assert.Equal(vkOemPlus, (int)Keys.Oemplus);

        var swallowed = new HashSet<int>();
        var heldShifts = new HashSet<int>();
        var noneMod = new BoardQuickJumpKeyHook.ModifierSnapshot(false, false, false, false, false, false, false);
        var shiftMod = new BoardQuickJumpKeyHook.ModifierSnapshot(true, false, false, false, false, false, false);

        // 1. 主键盘 1 正常按下 -> 吞键并派发己方司令；长按重复 -> 仅吞键；松开 -> 吞键清理；多余松开 -> 放行
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.SwallowAndDispatch,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkD1, false, true, noneMod, swallowed, heldShifts, out PieceType pt1, out Side side1));
        Assert.Equal(PieceType.Commander, pt1);
        Assert.Equal(Side.Player, side1);

        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.SwallowOnly,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkD1, false, true, noneMod, swallowed, heldShifts, out _, out _));

        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.SwallowOnly,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyUp, vkD1, false, true, noneMod, swallowed, heldShifts, out _, out _));

        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyUp, vkD1, false, true, noneMod, swallowed, heldShifts, out _, out _));

        // 2. Shift + 1 / - / = -> 吞键（抑制感叹号/下划线/加号回显）并派发定位敌方司令/地雷/军旗
        (int vk, PieceType expectedEnemy)[] shiftCases =
        [
            (vkD1, PieceType.Commander),
            (vkOemMinus, PieceType.Mine),
            (vkOemPlus, PieceType.Flag)
        ];
        foreach ((int vk, PieceType expectedEnemy) in shiftCases)
        {
            Assert.Equal(
                BoardQuickJumpKeyHook.KeyHookAction.SwallowAndDispatch,
                BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vk, false, true, shiftMod, swallowed, heldShifts, out PieceType ePt, out Side eSide));
            Assert.Equal(expectedEnemy, ePt);
            Assert.Equal(Side.Computer, eSide);
            Assert.Equal(
                BoardQuickJumpKeyHook.KeyHookAction.SwallowOnly,
                BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyUp, vk, false, true, shiftMod, swallowed, heldShifts, out _, out _));
        }

        // 3. Ctrl/Alt/Win 以及争渡修饰键 CapsLock/Insert/NumPad0 或非棋盘焦点/注入事件全部放行
        BoardQuickJumpKeyHook.ModifierSnapshot[] passThroughMods =
        [
            noneMod with { ControlHeld = true },
            noneMod with { AltHeld = true },
            noneMod with { WinHeld = true },
            noneMod with { CapsLockHeld = true },
            noneMod with { InsertHeld = true },
            noneMod with { NumPad0Held = true }
        ];
        foreach (BoardQuickJumpKeyHook.ModifierSnapshot mod in passThroughMods)
        {
            Assert.Equal(
                BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
                BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkD1, false, true, mod, swallowed, heldShifts, out _, out _));
        }
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkD1, true, true, noneMod, swallowed, heldShifts, out _, out _));
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkD1, false, false, noneMod, swallowed, heldShifts, out _, out _));

        // 4. Shift 键首次按下与松开始终放行，按住不放期间的系统自动重复按下则静默吞掉
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkLShift, false, true, shiftMod, swallowed, heldShifts, out _, out _));
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.SwallowOnly,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkLShift, false, true, shiftMod, swallowed, heldShifts, out _, out _));
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyUp, vkLShift, false, true, noneMod, swallowed, heldShifts, out _, out _));
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkLShift, false, true, shiftMod, swallowed, heldShifts, out _, out _));

        // 5. 方向键、小键盘、F 键与回车一律放行
        foreach (Keys nonJumpKey in new[] { Keys.Up, Keys.NumPad1, Keys.F1, Keys.Enter })
        {
            Assert.Equal(
                BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
                BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, (int)nonJumpKey, false, true, noneMod, swallowed, heldShifts, out _, out _));
        }
    }

    [Fact]
    public void AiPlayer_SymmetricPlayForBothSides_WorksAcrossAllModesAndDarkPimc()
    {
        var ai = new AiPlayer();
        foreach (GameMode mode in new[] { GameMode.Open, GameMode.Dark, GameMode.Flip, GameMode.FlipAllThenPlay })
        {
            GameState state = GameEngine.CreateNewGame(mode, AiDifficulty.Major, FormationPreset.Balanced, rng: new Random(19), isDemoMode: true);
            foreach (Side actingSide in new[] { Side.Player, Side.Computer })
            {
                state.CurrentTurn = actingSide;
                AiTurnDecision? decision = ai.ChooseTurnAction(state, AiDifficulty.Major, actingSide);
                Assert.NotNull(decision);
                if (decision.Value.IsFlip)
                {
                    Piece? target = state.Board[decision.Value.FlipPos.Col, decision.Value.FlipPos.Row];
                    Assert.NotNull(target);
                    Assert.False(target.IsFaceUp);
                }
                else
                {
                    Assert.True(BoardTopology.TryValidateMove(
                        state.Board,
                        decision.Value.Move.From,
                        decision.Value.Move.To,
                        actingSide,
                        out _,
                        out _,
                        state.Mode));
                }
            }
        }

        // 暗棋 PIMC 采样对于 Player 视角也严格屏蔽未亮明的 Computer 棋子身份
        GameState darkState = GameEngine.CreateNewGame(GameMode.Dark, AiDifficulty.Colonel, FormationPreset.TriangleDefense, rng: new Random(31), isDemoMode: true);
        // 把红方(Computer)所有真实棋子清空为已知固定布局验证不会被偷看：实际上 CreateDeterminizedStateForSide(Side.Player) 对所有红方未亮明格重新合法采样
        GameState playerBelief = AiPlayer.CreateDeterminizedStateForSide(darkState, Side.Player, new Random(101));
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                Piece? real = darkState.Board[c, r];
                Piece? sampled = playerBelief.Board[c, r];
                if (real == null)
                {
                    Assert.Null(sampled);
                    continue;
                }

                Assert.NotNull(sampled);
                Assert.Equal(real.Owner, sampled.Owner);
                if (real.Owner == Side.Player)
                {
                    Assert.Equal(real.Type, sampled.Type);
                }
                else if (sampled.Type == PieceType.Mine)
                {
                    Assert.True(r >= 10);
                }
            }
        }
    }

    [Fact]
    public void DemoSession_StepForwardBackwardAndReplay_RestoresExactBoardStateAcrossModes()
    {
        var ai = new AiPlayer();

        // 1. 明棋推演：推进 6 步，检查蓝方/红方战报；回退到第 0 步校验全盘 60 格精确还原；再前进应直接重放并命中原步
        DemoSession openDemo = DemoSession.StartNew(GameMode.Open, AiDifficulty.Lieutenant, FormationPreset.Balanced, rng: new Random(5));
        Assert.Equal(0, openDemo.CurrentIndex);
        Assert.False(openDemo.CanStepBackward);
        Assert.True(openDemo.CurrentState.IsDemoMode);
        Assert.Equal(GamePhase.Playing, openDemo.CurrentState.Phase);

        var snapshots = new List<GameState> { openDemo.CurrentState.CloneFull() };
        for (int step = 1; step <= 6; step++)
        {
            DemoStepEntry? next = DemoSession.ComputeNextStepFrom(openDemo.CurrentState, ai);
            Assert.NotNull(next);
            openDemo.AppendAndAdvance(next);
            snapshots.Add(openDemo.CurrentState.CloneFull());

            Assert.Equal(step, openDemo.CurrentIndex);
            Assert.Equal(step, openDemo.TotalComputedSteps);
            string expectedActor = (step % 2 == 1) ? "蓝方" : "红方";
            Assert.Contains(expectedActor, next.SpeechReport);
            Assert.DoesNotContain("轮到你", next.SpeechReport);
        }

        // 用 Home 一步步退回第 0 步
        for (int step = 5; step >= 0; step--)
        {
            Assert.True(openDemo.TryStepBackward(out DemoStepEntry backEntry));
            Assert.Equal(step, openDemo.CurrentIndex);
            Assert.Equal(snapshots[step].TurnCount, backEntry.StateSnapshot.TurnCount);
            AssertBoardsIdentical(snapshots[step].Board, backEntry.StateSnapshot.Board);
        }
        Assert.False(openDemo.TryStepBackward(out _));

        // 再次用 End 前进应直接重放完全一致的快照，且能跳步到第 3 步
        Assert.True(openDemo.TryStepForwardExisting(out DemoStepEntry replayStep1));
        Assert.Equal(1, openDemo.CurrentIndex);
        AssertBoardsIdentical(snapshots[1].Board, replayStep1.StateSnapshot.Board);

        Assert.True(openDemo.TryJumpToStep(3, out DemoStepEntry jumped3));
        Assert.Equal(3, openDemo.CurrentIndex);
        AssertBoardsIdentical(snapshots[3].Board, jumped3.StateSnapshot.Board);

        // 2. 翻棋推演：翻开第 1 步后 IsFaceUp == true；按 Home 回退后恢复 IsFaceUp == false（未翻开）
        DemoSession flipDemo = DemoSession.StartNew(GameMode.Flip, AiDifficulty.Major, FormationPreset.Balanced, rng: new Random(17));
        DemoStepEntry? flip1 = DemoSession.ComputeNextStepFrom(flipDemo.CurrentState, ai);
        Assert.NotNull(flip1);
        flipDemo.AppendAndAdvance(flip1);
        Position flippedPos = flip1.StateSnapshot.History[0].To;
        Assert.True(flipDemo.CurrentState.Board[flippedPos.Col, flippedPos.Row]!.IsFaceUp);

        Assert.True(flipDemo.TryStepBackward(out _));
        Assert.False(flipDemo.CurrentState.Board[flippedPos.Col, flippedPos.Row]!.IsFaceUp);
        Assert.Contains("未翻开棋子", GameEngine.FormatCellDescription(flipDemo.CurrentState, flippedPos));

        // 3. 暗棋推演：观战者可见蓝方和红方棋子并可用快捷键定位双方
        DemoSession darkDemo = DemoSession.StartNew(GameMode.Dark, AiDifficulty.Major, FormationPreset.Balanced, rng: new Random(29));
        Assert.Contains("蓝方司令", GameEngine.FormatCellDescription(darkDemo.CurrentState, new Position(4, 5)));
        Position? redFlag = GameEngine.FindFlagPosition(darkDemo.CurrentState, Side.Computer);
        Assert.NotNull(redFlag);
        Assert.Contains("红方军旗", GameEngine.FormatCellDescription(darkDemo.CurrentState, redFlag.Value));
        Assert.Single(GameEngine.FindJumpTargets(darkDemo.CurrentState, Side.Computer, PieceType.Commander, out string? darkJumpErr));
        Assert.Null(darkJumpErr);
    }

    private static void AssertBoardsIdentical(Piece?[,] expected, Piece?[,] actual)
    {
        for (int c = 0; c < Position.BoardCols; c++)
        {
            for (int r = 0; r < Position.BoardRows; r++)
            {
                Piece? e = expected[c, r];
                Piece? a = actual[c, r];
                if (e == null)
                {
                    Assert.Null(a);
                }
                else
                {
                    Assert.NotNull(a);
                    Assert.Equal(e.Owner, a.Owner);
                    Assert.Equal(e.Type, a.Type);
                    Assert.Equal(e.IsFaceUp, a.IsFaceUp);
                    Assert.Equal(e.IsRevealedToOpponent, a.IsRevealedToOpponent);
                }
            }
        }
    }

    [Fact]
    public void BoardQuickJumpKeyHook_DemoModeHomeAndEnd_SwallowedUnmodifiedAndPassedOutsideDemo()
    {
        const int wmKeyDown = 0x0100;
        const int wmKeyUp = 0x0101;
        const int vkEnd = 0x23;
        const int vkHome = 0x24;

        Assert.Equal(vkEnd, (int)Keys.End);
        Assert.Equal(vkHome, (int)Keys.Home);

        var swallowed = new HashSet<int>();
        var heldShifts = new HashSet<int>();
        var noneMod = new BoardQuickJumpKeyHook.ModifierSnapshot(false, false, false, false, false, false, false);

        // 非演示模式下 Home / End 一律放行
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkHome, false, true, noneMod, swallowed, heldShifts, out _, out _, isDemoModeActive: false));
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkEnd, false, true, noneMod, swallowed, heldShifts, out _, out _, isDemoModeActive: false));

        // 演示模式下未按修饰键按 Home / End -> 吞键并触发上一步 / 下一步；按住重复仅吞键；松开后恢复放行
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.SwallowAndDemoPrev,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkHome, false, true, noneMod, swallowed, heldShifts, out _, out _, isDemoModeActive: true));
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.SwallowOnly,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkHome, false, true, noneMod, swallowed, heldShifts, out _, out _, isDemoModeActive: true));
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.SwallowOnly,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyUp, vkHome, false, true, noneMod, swallowed, heldShifts, out _, out _, isDemoModeActive: true));
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyUp, vkHome, false, true, noneMod, swallowed, heldShifts, out _, out _, isDemoModeActive: true));

        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.SwallowAndDemoNext,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkEnd, false, true, noneMod, swallowed, heldShifts, out _, out _, isDemoModeActive: true));
        Assert.Equal(
            BoardQuickJumpKeyHook.KeyHookAction.SwallowOnly,
            BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyUp, vkEnd, false, true, noneMod, swallowed, heldShifts, out _, out _, isDemoModeActive: true));

        // 组合修饰键（Shift / Ctrl / Alt / CapsLock）下即使处于演示模式也全部放行
        BoardQuickJumpKeyHook.ModifierSnapshot[] modCases =
        [
            noneMod with { ShiftHeld = true },
            noneMod with { ControlHeld = true },
            noneMod with { AltHeld = true },
            noneMod with { CapsLockHeld = true }
        ];
        foreach (BoardQuickJumpKeyHook.ModifierSnapshot mod in modCases)
        {
            Assert.Equal(
                BoardQuickJumpKeyHook.KeyHookAction.PassThrough,
                BoardQuickJumpKeyHook.EvaluateKeyEvent(wmKeyDown, vkEnd, false, true, mod, swallowed, heldShifts, out _, out _, isDemoModeActive: true));
        }
    }

    [Fact]
    public void AiPlayer_HighTierAvoidsRailRecaptureTrap_AndAvoidsNonFlagHqEntombment()
    {
        var ai = new AiPlayer();

        // 1. 铁路回吃陷阱：电脑司令在 1,9(A9)，玩家团长在 1,6(A6) 作饵，玩家炸弹在 1,3(A3) 铁路守株待兔；
        //    同时场上各有高子力行营镇守，若司令贪吃团长并遭炸弹同归，后续己方将失去最高军衔压制并落入大劣势。
        var railTrap = new GameState { Mode = GameMode.Open, Phase = GamePhase.Playing, CurrentTurn = Side.Computer };
        railTrap.Board[3, 0] = new Piece(PieceType.Flag, Side.Player);
        railTrap.Board[3, 11] = new Piece(PieceType.Flag, Side.Computer);
        railTrap.Board[2, 3] = new Piece(PieceType.General, Side.Player);        // 行营内军长，若电脑丢司令则玩家掌全场最高官阶
        railTrap.Board[2, 8] = new Piece(PieceType.MajorGeneral, Side.Computer); // 行营内师长
        railTrap.Board[0, 8] = new Piece(PieceType.Commander, Side.Computer);
        railTrap.Board[0, 5] = new Piece(PieceType.Colonel, Side.Player);
        railTrap.Board[0, 2] = new Piece(PieceType.Bomb, Side.Player);
        // 提供另一处稳健有理步：电脑连长在 5,6(E6) 可吃玩家排长在 5,5(E5)
        railTrap.Board[4, 5] = new Piece(PieceType.Captain, Side.Computer);
        railTrap.Board[4, 4] = new Piece(PieceType.Lieutenant, Side.Player);

        LegalMove? trapChoice = ai.ChooseMove(railTrap, AiDifficulty.Commander, Side.Computer);
        Assert.NotNull(trapChoice);
        Assert.False(trapChoice.Value.From == new Position(0, 8) && trapChoice.Value.To == new Position(0, 5));

        // 2. 非军旗大本营锁死陷阱：玩家军旗在 4,1(D1)，2,1(B1) 大本营放个排长作诱饵；司令级 AI 不应跳进去被永久锁死
        var hqTrap = new GameState { Mode = GameMode.Open, Phase = GamePhase.Playing, CurrentTurn = Side.Computer };
        hqTrap.Board[3, 0] = new Piece(PieceType.Flag, Side.Player);
        hqTrap.Board[3, 11] = new Piece(PieceType.Flag, Side.Computer);
        hqTrap.Board[1, 0] = new Piece(PieceType.Lieutenant, Side.Player); // 非军旗大本营诱饵
        hqTrap.Board[1, 1] = new Piece(PieceType.Commander, Side.Computer);
        hqTrap.Board[4, 1] = new Piece(PieceType.Lieutenant, Side.Player);

        LegalMove? hqChoice = ai.ChooseMove(hqTrap, AiDifficulty.Commander, Side.Computer);
        Assert.NotNull(hqChoice);
        Assert.NotEqual(new Position(1, 0), hqChoice.Value.To);

        // 3. 暗棋历史推理扣减：若玩家司令已阵亡亮旗且已有 1 颗地雷被挖除，采样局面中玩家不得出现司令且地雷至多 2 颗
        var darkState = new GameState
        {
            Mode = GameMode.Dark,
            Phase = GamePhase.Playing,
            CurrentTurn = Side.Computer,
            PlayerFlagRevealed = true
        };
        darkState.Board[1, 0] = new Piece(PieceType.Flag, Side.Player, isRevealedToOpponent: true);
        darkState.Board[1, 11] = new Piece(PieceType.Flag, Side.Computer, isRevealedToOpponent: false);
        darkState.Board[0, 0] = new Piece(PieceType.Lieutenant, Side.Player, isRevealedToOpponent: false);
        darkState.Board[2, 0] = new Piece(PieceType.Lieutenant, Side.Player, isRevealedToOpponent: false);
        darkState.Board[4, 0] = new Piece(PieceType.Lieutenant, Side.Player, isRevealedToOpponent: false);
        darkState.Board[0, 1] = new Piece(PieceType.Lieutenant, Side.Player, isRevealedToOpponent: false);
        darkState.Board[2, 1] = new Piece(PieceType.Lieutenant, Side.Player, isRevealedToOpponent: false);
        darkState.Board[4, 6] = new Piece(PieceType.Sapper, Side.Computer, isRevealedToOpponent: false);
        darkState.History.Add(new MoveRecord
        {
            StepNumber = 1,
            MovingSide = Side.Computer,
            Outcome = CombatOutcome.MineDefused,
            Summary = "第1步：电脑工兵挖除己方地雷"
        });

        for (int seed = 1; seed <= 5; seed++)
        {
            GameState belief = AiPlayer.CreateDeterminizedStateForSide(darkState, Side.Computer, new Random(seed));
            int cmdCount = 0;
            int mineCount = 0;
            for (int c = 0; c < Position.BoardCols; c++)
            {
                for (int r = 0; r < Position.BoardRows; r++)
                {
                    Piece? p = belief.Board[c, r];
                    if (p == null || p.Owner != Side.Player) continue;
                    if (p.Type == PieceType.Commander) cmdCount++;
                    if (p.Type == PieceType.Mine) mineCount++;
                }
            }
            Assert.Equal(0, cmdCount);
            Assert.InRange(mineCount, 0, 2);
        }

        // 4. 存档越界难度值容错回落到“营长”
        string tempDir = Path.Combine(Path.GetTempPath(), $"junqi_diff_clamp_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "settings.json"), "{ \"PreferredDifficulty\": 99 }");
            var save = new SaveService(tempDir);
            UserSettings loaded = save.LoadSettings();
            Assert.Equal(AiDifficulty.Major, loaded.PreferredDifficulty);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void GrandmasterFormations_AllTemplatesAndMirroredVariants_PassValidation()
    {
        var board = new Piece?[Position.BoardCols, Position.BoardRows];
        for (int i = 0; i < DeploymentValidator.GrandmasterFormationCount; i++)
        {
            foreach (bool mirror in new[] { false, true })
            {
                foreach (Side side in new[] { Side.Player, Side.Computer })
                {
                    Array.Clear(board);
                    DeploymentValidator.PopulateGrandmasterBoard(board, side, i, mirror);
                    Assert.True(DeploymentValidator.ValidateSideDeployment(board, side, out string err), err);
                }
            }
        }

        GameState gmGame = GameEngine.CreateNewGame(GameMode.Open, AiDifficulty.Commander, FormationPreset.Balanced, rng: new Random(77));
        Assert.True(DeploymentValidator.ValidateSideDeployment(gmGame.Board, Side.Computer, out string cErr), cErr);
    }

    [Fact]
    public void FastBoardMoveGen_MatchesBoardTopology_AcrossAllModes()
    {
        var rng = new Random(2026);
        foreach (GameMode mode in new[] { GameMode.Open, GameMode.Dark, GameMode.Flip, GameMode.FlipAllThenPlay })
        {
            GameState state = GameEngine.CreateNewGame(mode, AiDifficulty.Commander, FormationPreset.Balanced, rng: rng);
            state.Phase = GamePhase.Playing;

            // 对翻棋模式翻开部分棋子并撤掉少许子力以检验行营、铁路、工兵拐弯及雷清/未清夺旗边界
            if (mode.IsFlipStyle())
            {
                for (int c = 0; c < Position.BoardCols; c++)
                {
                    for (int r = 0; r < Position.BoardRows; r++)
                    {
                        Piece? p = state.Board[c, r];
                        if (p == null) continue;
                        if (rng.Next(100) < 65)
                        {
                            p.IsFaceUp = true;
                            p.IsRevealedToOpponent = true;
                        }
                    }
                }
            }
            else
            {
                // 模拟推进与中盘清雷开路
                for (int step = 0; step < 12; step++)
                {
                    Side s = (step % 2 == 0) ? Side.Player : Side.Computer;
                    List<LegalMove> legals = GameEngine.GetAllLegalMoves(state, s);
                    if (legals.Count == 0) break;
                    LegalMove pick = legals[rng.Next(legals.Count)];
                    GameEngine.TryExecuteMove(state, pick.From, pick.To, out _);
                    if (state.Phase != GamePhase.Playing) break;
                }
            }

            if (state.Phase != GamePhase.Playing)
                continue;

            foreach (Side side in new[] { Side.Player, Side.Computer })
            {
                var expected = GameEngine.GetAllLegalMoves(state, side).ToHashSet();
                var actualList = AiPlayer.GenerateFastLegalMovesForTest(state, side);
                var actual = actualList.ToHashSet();

                Assert.Equal(expected.Count, actualList.Count);
                Assert.True(expected.SetEquals(actual), $"Move mismatch in mode {mode} for side {side}");
            }
        }
    }

    [Fact]
    public void DarkMode_CommanderHitUnmovedBackRow_DeducesMineInSamplingPool()
    {
        // 电脑司令撞死在玩家 (0,0) 后排未移动暗棋上 -> 玩家亮旗，且 (0,0) 的 MinKnownRank == Commander+1 (10)
        var darkState = new GameState
        {
            Mode = GameMode.Dark,
            Phase = GamePhase.Playing,
            CurrentTurn = Side.Computer,
            PlayerFlagRevealed = true
        };
        darkState.Board[1, 0] = new Piece(PieceType.Flag, Side.Player, isRevealedToOpponent: true);
        darkState.Board[1, 11] = new Piece(PieceType.Flag, Side.Computer, isRevealedToOpponent: false);
        darkState.Board[0, 0] = new Piece(PieceType.Mine, Side.Player, isRevealedToOpponent: false, hasMoved: false, minKnownRank: (int)PieceType.Commander + 1);
        darkState.Board[2, 0] = new Piece(PieceType.Lieutenant, Side.Player, isRevealedToOpponent: false, hasMoved: false);
        darkState.Board[4, 0] = new Piece(PieceType.Captain, Side.Player, isRevealedToOpponent: false, hasMoved: false);
        darkState.Board[4, 6] = new Piece(PieceType.General, Side.Computer, isRevealedToOpponent: false, hasMoved: true);

        for (int seed = 1; seed <= 5; seed++)
        {
            GameState belief = AiPlayer.CreateDeterminizedStateForSide(darkState, Side.Computer, new Random(seed));
            Assert.Equal(PieceType.Mine, belief.Board[0, 0]!.Type);
        }
    }

    [Fact]
    public void CommanderDifficulty_RetreatsExposedRailBombToCamp_AndDominatesSapper()
    {
        var ai = new AiPlayer();

        // 1. 完整开局防线下电脑炸弹暴露在左路铁道 (0,6)，玩家排长在 (0,1) 可直冲换炸；
        //    司令级 AI 应把炸弹收回行营 (1,7) 保住炸弹以威慑敌司令
        GameState bombExposed = GameEngine.CreateNewGame(
            GameMode.Open,
            AiDifficulty.Commander,
            FormationPreset.Balanced,
            rng: new Random(12));
        bombExposed.CurrentTurn = Side.Computer;
        // 避免 (4,5) 玩家司令开局直接威胁 (4,6) 电脑师长，集中测试左路 (0,6) 炸弹退营护阵选择
        (bombExposed.Board[4, 5], bombExposed.Board[4, 4]) = (bombExposed.Board[4, 4], bombExposed.Board[4, 5]);
        for (int r = 1; r <= 6; r++)
        {
            bombExposed.Board[0, r] = null;
        }
        bombExposed.Board[0, 1] = new Piece(PieceType.Lieutenant, Side.Player);
        bombExposed.Board[0, 6] = new Piece(PieceType.Bomb, Side.Computer);
        bombExposed.Board[1, 7] = null;

        LegalMove? choice = ai.ChooseMove(bombExposed, AiDifficulty.Commander, Side.Computer);
        Assert.NotNull(choice);
        Assert.Equal(new Position(0, 6), choice.Value.From);
        Assert.Equal(new Position(1, 7), choice.Value.To);

        // 2. 实战交锋压制：残局对抗下 第 9 关（司令） 对 第 1 关（工兵） 保持绝对统治
        var endgame = new GameState { Mode = GameMode.Open, Phase = GamePhase.Playing, CurrentTurn = Side.Computer };
        endgame.Board[1, 0] = new Piece(PieceType.Flag, Side.Player);
        endgame.Board[1, 11] = new Piece(PieceType.Flag, Side.Computer);
        endgame.Board[0, 0] = new Piece(PieceType.Mine, Side.Player);
        endgame.Board[4, 11] = new Piece(PieceType.Mine, Side.Computer);
        endgame.Board[1, 4] = new Piece(PieceType.Commander, Side.Player);
        endgame.Board[2, 3] = new Piece(PieceType.Bomb, Side.Player);
        endgame.Board[0, 2] = new Piece(PieceType.Sapper, Side.Player);
        endgame.Board[3, 7] = new Piece(PieceType.Commander, Side.Computer);
        endgame.Board[1, 7] = new Piece(PieceType.Bomb, Side.Computer);
        endgame.Board[4, 9] = new Piece(PieceType.Sapper, Side.Computer);
        endgame.Board[0, 8] = new Piece(PieceType.General, Side.Computer);

        for (int ply = 0; ply < 40 && endgame.Phase == GamePhase.Playing; ply++)
        {
            AiDifficulty level = endgame.CurrentTurn == Side.Computer ? AiDifficulty.Commander : AiDifficulty.Sapper;
            LegalMove? move = ai.ChooseMove(endgame, level, endgame.CurrentTurn);
            if (!move.HasValue) break;
            Assert.True(GameEngine.TryExecuteMove(endgame, move.Value.From, move.Value.To, out _));
        }

        Assert.Equal(Side.Computer, endgame.Winner);
    }
}
