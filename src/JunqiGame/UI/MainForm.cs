using JunqiGame.Ai;
using JunqiGame.Core;
using JunqiGame.Services;

namespace JunqiGame.UI;

public sealed class MainForm : Form
{
    private const string DeployConfirmItemText = "【按回车确认：完成布阵并开始对战】";
    private const string DeployTemplateBalancedText = "应用模板：经典均衡阵（重置己方棋子）";
    private const string DeployTemplateTriangleText = "应用模板：铁桶三角雷阵（重置己方棋子）";
    private const string DeployTemplateBlitzText = "应用模板：双翼闪电阵（重置己方棋子）";

    private readonly SpeechService _speech = new();
    private readonly AudioService _audio = new();
    private readonly SaveService _save = new();
    private readonly AiPlayer _ai = new();
    private readonly UserSettings _settings;

    private GameState _state = new();
    private int _gameSessionId;
    private bool _isMenuOpen;
    private bool _isWindowActive;
    private bool _isComputerTurnRunning;
    private bool _historyPendingSelectLatest;
    private bool _historyShowingRecords;
    private DemoSession? _demoSession;
    private bool _isDemoComputing;
    private int _demoComputeVersion;
    private Control? _lastActiveZone;
    private string? _baselineAutoSaveJson;
    private BoardQuickJumpKeyHook _quickJumpHook = null!;

    private MenuStrip _menuStrip = null!;
    private ToolStripMenuItem _gameMenu = null!;
    private ToolStripMenuItem _confirmDeployMenuItem = null!;
    private ToolStripMenuItem _flipAllNowMenuItem = null!;
    private ToolStripMenuItem _newGameMenuItem = null!;
    private ToolStripMenuItem _demoModeMenuItem = null!;
    private ToolStripMenuItem _resumeGameMenuItem = null!;
    private ToolStripMenuItem _exitMenuItem = null!;

    private ToolStripMenuItem _formationMenu = null!;
    private ToolStripMenuItem _formBalancedItem = null!;
    private ToolStripMenuItem _formTriangleItem = null!;
    private ToolStripMenuItem _formBlitzItem = null!;
    private ToolStripMenuItem _formManualItem = null!;

    private ToolStripMenuItem _modeMenu = null!;
    private ToolStripMenuItem _modeOpenItem = null!;
    private ToolStripMenuItem _modeDarkItem = null!;
    private ToolStripMenuItem _modeFlipItem = null!;
    private ToolStripMenuItem _modeFlipAllItem = null!;

    private ToolStripMenuItem _difficultyMenu = null!;
    private readonly Dictionary<AiDifficulty, ToolStripMenuItem> _difficultyItems = new();

    private BoardControl _boardControl = null!;
    private ListBox _historyListBox = null!;
    private Label _statusBanner = null!;

    public MainForm()
    {
        _settings = _save.LoadSettings();
        _baselineAutoSaveJson = _save.ReadRawAutoSaveJson();
        InitializeLayout();

        _speech.AttachHostControl(_boardControl);
        _speech.Initialize();

        EnterIdleState();
    }

    private void InitializeLayout()
    {
        Text = "中国军旗（视障无障碍版）";
        Width = 1040;
        Height = 820;
        MinimumSize = new Size(860, 680);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(20, 24, 30);
        ForeColor = Color.White;
        KeyPreview = true;

        BuildMenuStrip();

        // 底部视觉状态栏（TabStop = false，绝不参与 Tab 双区切换）
        _statusBanner = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 34,
            TabStop = false,
            BackColor = Color.FromArgb(30, 35, 44),
            ForeColor = Color.FromArgb(225, 232, 245),
            Font = new Font("Microsoft YaHei UI", 10f),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 12, 0),
            Text = "操作提示：Alt 菜单 | Tab 切换列表 | 方向键/回车/Esc | 主键盘 1~9/0/-/= 跳己方，Shift+同键定位敌方"
        };

        var mainSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            TabStop = false,
            Padding = new Padding(10, 6, 10, 6)
        };
        mainSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
        mainSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
        mainSplit.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        // 区域 1：棋盘区（TabIndex = 0）
        _boardControl = new BoardControl(_state, _speech, _audio)
        {
            Dock = DockStyle.Fill,
            TabIndex = 0,
            TabStop = true
        };
        _boardControl.MoveRequested += OnPlayerMoveRequested;
        _boardControl.DeploymentSwapRequested += OnDeploymentSwapRequested;
        _boardControl.FlipRequested += OnPlayerFlipRequested;
        _boardControl.DemoStepRequested += OnDemoStepRequested;

        _quickJumpHook = new BoardQuickJumpKeyHook(
            canIntercept: () => !IsDisposed && _isWindowActive && !_isMenuOpen && _boardControl.Focused,
            onQuickJump: (pieceType, targetSide) =>
            {
                if (IsDisposed || !IsHandleCreated)
                    return;

                BeginInvoke(() =>
                {
                    if (!IsDisposed && !_isMenuOpen && _boardControl.Focused)
                    {
                        _boardControl.HandleQuickJump(pieceType, targetSide);
                    }
                });
            },
            isDemoModeActive: () => _demoSession != null,
            onDemoStep: delta =>
            {
                if (IsDisposed || !IsHandleCreated)
                    return;

                BeginInvoke(() =>
                {
                    if (!IsDisposed && !_isMenuOpen && _boardControl.Focused)
                    {
                        OnDemoStepRequested(delta);
                    }
                });
            });
        _boardControl.GotFocus += (_, _) => SyncQuickJumpHookState();
        _boardControl.LostFocus += (_, _) => SyncQuickJumpHookState();

        // 区域 2：走棋步骤复盘列表（原生 ListBox，TabIndex = 1，由争渡读屏自动原生朗读）
        var rightPanel = new Panel
        {
            Dock = DockStyle.Fill,
            TabStop = false,
            Padding = new Padding(10, 0, 0, 0)
        };

        var historyHeader = new Label
        {
            Dock = DockStyle.Top,
            Height = 30,
            TabStop = false,
            Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(220, 230, 245),
            Text = "走棋步骤复盘列表（Tab 切换 / 上下键回顾）",
            TextAlign = ContentAlignment.MiddleLeft
        };

        _historyListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            TabIndex = 1,
            TabStop = true,
            AccessibleName = "走棋步骤复盘列表",
            AccessibleDescription = "按上下方向键逐条回顾本局走棋与战斗结果，按 Tab 切回棋盘",
            BackColor = Color.FromArgb(28, 33, 41),
            ForeColor = Color.FromArgb(238, 242, 248),
            Font = new Font("Microsoft YaHei UI", 10.5f),
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false
        };
        _historyListBox.KeyDown += OnHistoryListKeyDown;
        _historyListBox.GotFocus += OnHistoryListGotFocus;

        rightPanel.Controls.Add(_historyListBox);
        rightPanel.Controls.Add(historyHeader);

        mainSplit.Controls.Add(_boardControl, 0, 0);
        mainSplit.Controls.Add(rightPanel, 1, 0);

        Controls.Add(mainSplit);
        Controls.Add(_statusBanner);
        Controls.Add(_menuStrip);
        MainMenuStrip = _menuStrip;

        _lastActiveZone = _boardControl;
    }

    private void BuildMenuStrip()
    {
        _menuStrip = new MenuStrip
        {
            TabStop = false,
            AccessibleName = "主菜单栏",
            Font = new Font("Microsoft YaHei UI", 10f)
        };
        _menuStrip.MenuActivate += OnMenuActivate;
        _menuStrip.MenuDeactivate += OnMenuDeactivate;

        // 1. 游戏菜单
        _gameMenu = new ToolStripMenuItem("游戏(&G)");
        _confirmDeployMenuItem = new ToolStripMenuItem("完成布阵并开始对战") { Visible = false };
        _confirmDeployMenuItem.Click += (_, _) =>
        {
            _audio.Play("menu_confirm");
            ConfirmManualDeployment();
        };

        _flipAllNowMenuItem = new ToolStripMenuItem("一键翻开剩余棋子并开战") { Visible = false };
        _flipAllNowMenuItem.Click += (_, _) =>
        {
            _audio.Play("menu_confirm");
            FlipAllRemainingAndStart();
        };

        _newGameMenuItem = new ToolStripMenuItem("开始新游戏");
        _newGameMenuItem.Click += (_, _) =>
        {
            _audio.Play("menu_confirm");
            StartNewGame(_settings.PreferredMode, _settings.PreferredFormation, announceOpening: true);
        };

        _demoModeMenuItem = new ToolStripMenuItem("电脑对决（推演演示模式）");
        _demoModeMenuItem.Click += (_, _) =>
        {
            _audio.Play("menu_confirm");
            StartDemoMode();
        };

        _resumeGameMenuItem = new ToolStripMenuItem("继续游戏（读取本地自动存档）");
        _resumeGameMenuItem.Click += (_, _) =>
        {
            _audio.Play("menu_confirm");
            ResumeSavedGame();
        };

        _exitMenuItem = new ToolStripMenuItem("退出游戏");
        _exitMenuItem.Click += (_, _) =>
        {
            _audio.Play("menu_confirm");
            Close();
        };

        _gameMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _confirmDeployMenuItem,
            _flipAllNowMenuItem,
            _newGameMenuItem,
            _demoModeMenuItem,
            _resumeGameMenuItem,
            new ToolStripSeparator(),
            _exitMenuItem
        });

        // 2. 布阵菜单
        _formationMenu = new ToolStripMenuItem("布阵(&F)");
        _formBalancedItem = CreateFormationItem("经典均衡阵（内置）", FormationPreset.Balanced);
        _formTriangleItem = CreateFormationItem("铁桶三角雷阵（内置）", FormationPreset.TriangleDefense);
        _formBlitzItem = CreateFormationItem("双翼闪电阵（内置）", FormationPreset.TwinWingBlitz);
        _formManualItem = CreateFormationItem("自己手动布阵", FormationPreset.CustomManual);
        _formationMenu.DropDownItems.AddRange(new ToolStripItem[] { _formBalancedItem, _formTriangleItem, _formBlitzItem, _formManualItem });

        // 3. 模式菜单
        _modeMenu = new ToolStripMenuItem("模式(&M)");
        _modeOpenItem = CreateModeItem("明棋模式", GameMode.Open);
        _modeDarkItem = CreateModeItem("暗棋模式", GameMode.Dark);
        _modeFlipItem = CreateModeItem("翻棋模式（边翻边走）", GameMode.Flip);
        _modeFlipAllItem = CreateModeItem("先翻后战模式（全翻完开战）", GameMode.FlipAllThenPlay);
        _modeMenu.DropDownItems.AddRange(new ToolStripItem[] { _modeOpenItem, _modeDarkItem, _modeFlipItem, _modeFlipAllItem });

        // 4. 难度菜单（工兵 -> 司令 九关军衔进阶）
        _difficultyMenu = new ToolStripMenuItem("难度(&D)");
        foreach (AiDifficulty diff in Enum.GetValues<AiDifficulty>())
        {
            ToolStripMenuItem item = CreateDifficultyItem(diff.ToLevelDisplayText(), diff);
            _difficultyItems[diff] = item;
            _difficultyMenu.DropDownItems.Add(item);
        }

        _menuStrip.Items.AddRange(new ToolStripItem[] { _gameMenu, _formationMenu, _modeMenu, _difficultyMenu });
        UpdateMenuChecks();
    }

    private ToolStripMenuItem CreateModeItem(string text, GameMode mode)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) =>
        {
            _audio.Play("menu_confirm");
            _settings.PreferredMode = mode;
            _save.SaveSettings(_settings);
            UpdateMenuChecks();

            string extra = _state.Phase == GamePhase.NotStarted
                ? "请打开游戏菜单点击开始新游戏或电脑对决"
                : "将在下次点击开始新游戏或电脑对决时生效";
            _speech.Speak($"已选择{mode.ToChineseName()}，{extra}", interrupt: true);
        };
        return item;
    }

    private ToolStripMenuItem CreateFormationItem(string text, FormationPreset preset)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) =>
        {
            _audio.Play("menu_confirm");
            _settings.PreferredFormation = preset;
            _save.SaveSettings(_settings);
            UpdateMenuChecks();

            if (_state.Phase == GamePhase.Deploying && preset != FormationPreset.CustomManual)
            {
                ApplyDeploymentTemplate(preset);
                return;
            }

            if (_state.Phase == GamePhase.Deploying && preset == FormationPreset.CustomManual)
            {
                _speech.Speak("当前已在手动布阵阶段", interrupt: true);
                return;
            }

            string modeHint = _settings.PreferredMode.IsFlipStyle()
                ? "将在使用明棋或暗棋模式开始新游戏时生效"
                : "将在点击开始新游戏时生效";
            _speech.Speak($"已选择布阵方式：{preset.ToChineseName()}，{modeHint}", interrupt: true);
        };
        return item;
    }

    private ToolStripMenuItem CreateDifficultyItem(string text, AiDifficulty difficulty)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) =>
        {
            _audio.Play("menu_confirm");
            _settings.PreferredDifficulty = difficulty;
            _state.Difficulty = difficulty;
            _save.SaveSettings(_settings);
            if (_demoSession != null)
            {
                _demoSession.UpdateDifficulty(difficulty);
            }
            else if (_state.Phase is GamePhase.Playing or GamePhase.FlippingAll)
            {
                _save.SaveAutoSave(_state);
            }

            UpdateMenuChecks();
            UpdateStatusBanner();
            string label = _demoSession != null ? "推演电脑难度" : "人机难度";
            _speech.Speak($"{label}已切换为{difficulty.ToLevelDisplayText()}", interrupt: true);
        };
        return item;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _boardControl.SuppressNextFocusAnnouncement();
        _boardControl.Focus();
        _isWindowActive |= ActiveForm == this;
        SyncQuickJumpHookState();
        AnnounceStartupState();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _isWindowActive = true;
        SyncQuickJumpHookState();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        _isWindowActive = false;
        SyncQuickJumpHookState();
    }

    private void SyncQuickJumpHookState()
    {
        if (_quickJumpHook == null)
            return;

        bool shouldHook = !IsDisposed && IsHandleCreated && _isWindowActive && !_isMenuOpen && _boardControl.Focused;
        if (shouldHook)
        {
            _quickJumpHook.Install(Handle);
        }
        else
        {
            _quickJumpHook.Uninstall();
        }
        _boardControl.IsLowLevelQuickJumpHookActive = _quickJumpHook.IsInstalled;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys keyCode = keyData & Keys.KeyCode;

        // 当菜单栏处于激活状态时，方向键触发极轻刻度音，Esc 退出菜单返回对局焦点
        if (_isMenuOpen)
        {
            if (keyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down)
            {
                _audio.Play("menu_nav");
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // 在棋盘与复盘列表之间用 Tab 切换时播放区域切换音
        if (keyCode == Keys.Tab)
        {
            if (_boardControl.Focused)
            {
                _audio.Play("zone_switch");
                _lastActiveZone = _historyListBox;
            }
            else if (_historyListBox.Focused)
            {
                _audio.Play("zone_switch");
                _lastActiveZone = _boardControl;
            }
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void OnMenuActivate(object? sender, EventArgs e)
    {
        _isMenuOpen = true;
        SyncQuickJumpHookState();
        _lastActiveZone = _historyListBox.Focused ? _historyListBox : _boardControl;
        UpdateMenuChecks();
        _audio.Play("menu_open");
    }

    private void OnMenuDeactivate(object? sender, EventArgs e)
    {
        _isMenuOpen = false;
        _audio.Play("menu_close");

        BeginInvoke(() =>
        {
            if (IsDisposed) return;
            Control target = _lastActiveZone is { IsDisposed: false } ? _lastActiveZone : _boardControl;
            if (target == _boardControl)
                _boardControl.SuppressNextFocusAnnouncement();
            target.Focus();
            SyncQuickJumpHookState();
        });
    }

    private void OnHistoryListGotFocus(object? sender, EventArgs e)
    {
        _lastActiveZone = _historyListBox;
        if ((_historyPendingSelectLatest || _historyListBox.SelectedIndex < 0) &&
            _historyListBox.Items.Count > 0)
        {
            if (_demoSession != null)
            {
                _historyListBox.SelectedIndex = Math.Clamp(_demoSession.CurrentIndex, 0, _historyListBox.Items.Count - 1);
            }
            else
            {
                _historyListBox.SelectedIndex = _state.Phase is GamePhase.NotStarted or GamePhase.Deploying
                    ? 0
                    : _historyListBox.Items.Count - 1;
            }
            _historyPendingSelectLatest = false;
        }
    }

    private void OnHistoryListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_demoSession != null && e.KeyCode == Keys.Enter)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            int idx = _historyListBox.SelectedIndex;
            if (idx >= 0 && _demoSession.TryJumpToStep(idx, out DemoStepEntry jumpEntry))
            {
                _demoComputeVersion++;
                _isDemoComputing = false;
                _boardControl.SetComputerThinking(false);

                _state = jumpEntry.StateSnapshot;
                _boardControl.UpdateStatePreservingCursor(_state);
                UpdateMenuChecks();
                UpdateStatusBanner();
                _audio.Play("zone_switch");
                _speech.Speak($"已跳至{jumpEntry.SpeechReport}", interrupt: true);
            }
            return;
        }

        if (_state.Phase == GamePhase.Deploying && e.KeyCode == Keys.Enter)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            string? selected = _historyListBox.SelectedItem?.ToString();
            if (selected == DeployConfirmItemText)
            {
                _audio.Play("menu_confirm");
                ConfirmManualDeployment();
            }
            else if (selected == DeployTemplateBalancedText)
            {
                ApplyDeploymentTemplate(FormationPreset.Balanced);
            }
            else if (selected == DeployTemplateTriangleText)
            {
                ApplyDeploymentTemplate(FormationPreset.TriangleDefense);
            }
            else if (selected == DeployTemplateBlitzText)
            {
                ApplyDeploymentTemplate(FormationPreset.TwinWingBlitz);
            }
        }
    }

    private void EnterIdleState()
    {
        _gameSessionId++;
        _demoComputeVersion++;
        _isDemoComputing = false;
        _isComputerTurnRunning = false;
        _demoSession = null;

        _state = new GameState
        {
            Phase = GamePhase.NotStarted,
            Mode = _settings.PreferredMode,
            Difficulty = _settings.PreferredDifficulty,
            PlayerFormation = _settings.PreferredFormation,
            SavedCursor = new Position(2, 1)
        };

        _boardControl.SetComputerThinking(false);
        _boardControl.BindGameState(_state, restoreSavedCursor: false);
        _lastActiveZone = _boardControl;

        RefreshHistoryList(forceRebuild: true);
        UpdateMenuChecks();
        UpdateStatusBanner();
    }

    private void AnnounceStartupState()
    {
        if (_save.HasResumableGame())
        {
            _speech.Speak(
                "欢迎来到中国军旗。当前未开始对局，检测到本地有未完成的自动存档，请按 Alt 键打开游戏菜单，选择开始新游戏或继续游戏。",
                interrupt: true);
        }
        else
        {
            _speech.Speak(
                "欢迎来到中国军旗。当前未开始对局，请按 Alt 键打开游戏菜单，选择开始新游戏。",
                interrupt: true);
        }
    }

    private void StartNewGame(GameMode mode, FormationPreset formation, bool announceOpening)
    {
        _gameSessionId++;
        _demoComputeVersion++;
        _isDemoComputing = false;
        _isComputerTurnRunning = false;
        _demoSession = null;

        Dictionary<string, PieceType>? customLayout = _save.LoadCustomFormation();

        _state = GameEngine.CreateNewGame(
            mode,
            _settings.PreferredDifficulty,
            formation,
            customLayout);

        _boardControl.SetComputerThinking(false);
        _boardControl.BindGameState(_state, restoreSavedCursor: false);
        _lastActiveZone = _boardControl;

        RefreshHistoryList(forceRebuild: true);
        UpdateMenuChecks();
        UpdateStatusBanner();

        if (_state.Phase is GamePhase.Playing or GamePhase.FlippingAll)
        {
            _save.SaveAutoSave(_state);
        }

        if (announceOpening)
        {
            _boardControl.SuppressNextFocusAnnouncement();
            _boardControl.Focus();

            if (_state.Phase == GamePhase.FlippingAll)
            {
                _audio.Play("zone_switch");
                _speech.Speak(
                    $"新游戏开始，先翻后战模式，难度{_state.Difficulty.ToLevelDisplayText()}。全盘 50 枚棋子背面朝上，双方轮流翻开，全部翻完后正式开战；也可按 Alt 打开游戏菜单一键全翻。当前位于 {_boardControl.GetCurrentCellSpeech()}",
                    interrupt: true);
            }
            else if (_state.Phase == GamePhase.Deploying)
            {
                _audio.Play("game_start");
                _speech.Speak(
                    $"进入手动布阵阶段（{mode.ToChineseName()}）。请在己方 1 至 6 行按回车选中并互换棋子；调整完成后按 Tab 移至确认项回车开战，或按 Alt 打开游戏菜单确认开战。当前位于 {_boardControl.GetCurrentCellSpeech()}",
                    interrupt: true);
            }
            else if (mode == GameMode.Flip)
            {
                _audio.Play("game_start");
                _speech.Speak(
                    $"新游戏开始，翻棋模式，难度{_state.Difficulty.ToLevelDisplayText()}。在未翻棋子上按回车翻开，在己方已翻棋子上按回车选子走棋，排完敌方地雷可夺军旗。轮到你行动，当前位于 {_boardControl.GetCurrentCellSpeech()}",
                    interrupt: true);
            }
            else if (mode == GameMode.Dark)
            {
                _audio.Play("game_start");
                _speech.Speak(
                    $"新游戏开始，暗棋模式，{formation.ToChineseName()}，难度{_state.Difficulty.ToLevelDisplayText()}。敌方棋子身份保密，轮到你走棋，当前位于 {_boardControl.GetCurrentCellSpeech()}",
                    interrupt: true);
            }
            else
            {
                _audio.Play("game_start");
                _speech.Speak(
                    $"新游戏开始，明棋模式，{formation.ToChineseName()}，难度{_state.Difficulty.ToLevelDisplayText()}。轮到你走棋，当前位于 {_boardControl.GetCurrentCellSpeech()}",
                    interrupt: true);
            }
        }
    }

    private void StartDemoMode()
    {
        _gameSessionId++;
        _demoComputeVersion++;
        _isDemoComputing = false;
        _isComputerTurnRunning = false;

        Dictionary<string, PieceType>? customLayout = _save.LoadCustomFormation();
        _demoSession = DemoSession.StartNew(
            _settings.PreferredMode,
            _settings.PreferredDifficulty,
            _settings.PreferredFormation,
            customLayout);

        _state = _demoSession.CurrentState;
        _boardControl.SetComputerThinking(false);
        _boardControl.BindGameState(_state, restoreSavedCursor: false);
        _lastActiveZone = _boardControl;

        RefreshHistoryList(forceRebuild: true);
        UpdateMenuChecks();
        UpdateStatusBanner();

        _boardControl.SuppressNextFocusAnnouncement();
        _boardControl.Focus();
        SyncQuickJumpHookState();

        _audio.Play("game_start");
        _speech.Speak(
            $"已进入电脑对决推演演示模式，{_state.Mode.ToChineseName()}，难度{_state.Difficulty.ToLevelDisplayText()}，蓝方先行。可用方向键浏览棋盘，按行尾键 End 推演下一步，按行首键 Home 返回上一步。当前位于 {_boardControl.GetCurrentCellSpeech()}",
            interrupt: true);
    }

    private void ResumeSavedGame()
    {
        GameState? loaded = _save.LoadAutoSave();
        if (loaded == null)
        {
            _audio.Play("action_invalid");
            _speech.Speak("未找到本地自动存档，请开始新游戏", interrupt: true);
            return;
        }

        _gameSessionId++;
        _demoComputeVersion++;
        _isDemoComputing = false;
        _isComputerTurnRunning = false;
        _demoSession = null;

        _state = loaded;
        _settings.PreferredDifficulty = loaded.Difficulty;
        _settings.PreferredMode = loaded.Mode;
        _settings.PreferredFormation = loaded.PlayerFormation;

        _boardControl.SetComputerThinking(false);
        _boardControl.BindGameState(_state, restoreSavedCursor: true);
        _lastActiveZone = _boardControl;

        RefreshHistoryList(forceRebuild: true);
        UpdateMenuChecks();
        UpdateStatusBanner();

        _boardControl.SuppressNextFocusAnnouncement();
        _boardControl.Focus();
        _audio.Play("game_start");

        if (_state.Phase == GamePhase.GameOver)
        {
            _speech.Speak(
                $"已读取终局存档（{_state.Mode.ToChineseName()}），共 {_state.History.Count} 步。{_state.GameOverReason}。当前位于 {_boardControl.GetCurrentCellSpeech()}",
                interrupt: true);
        }
        else if (_state.Phase == GamePhase.Deploying)
        {
            _speech.Speak(
                $"已继续上次手动布阵（{_state.Mode.ToChineseName()}），请在己方 1 至 6 行调整棋子，按 Tab 切至列表或按 Alt 打开游戏菜单确认开战。当前位于 {_boardControl.GetCurrentCellSpeech()}",
                interrupt: true);
        }
        else if (_state.Phase == GamePhase.FlippingAll)
        {
            int left = BoardTopology.CountUnflippedPieces(_state.Board);
            if (_state.CurrentTurn == Side.Computer)
            {
                _speech.Speak($"已继续先翻后战对局，还剩 {left} 枚未翻，轮到电脑翻棋，请稍候", interrupt: true);
                TriggerComputerTurnAsync(_gameSessionId, "继续翻棋", isQuickFlipTurn: true);
            }
            else
            {
                _speech.Speak($"已继续先翻后战对局，还剩 {left} 枚未翻，请继续翻棋。当前位于 {_boardControl.GetCurrentCellSpeech()}", interrupt: true);
            }
        }
        else if (_state.CurrentTurn == Side.Computer)
        {
            _speech.Speak(
                $"已继续上次对局（{_state.Mode.ToChineseName()}），当前共 {_state.History.Count} 步，轮到电脑行动，请稍候",
                interrupt: true);
            TriggerComputerTurnAsync(_gameSessionId, "继续上次对局", isQuickFlipTurn: false);
        }
        else
        {
            _speech.Speak(
                $"已继续上次对局（{_state.Mode.ToChineseName()}），当前共 {_state.History.Count} 步，轮到你行动。当前位于 {_boardControl.GetCurrentCellSpeech()}",
                interrupt: true);
        }
    }

    private void ApplyDeploymentTemplate(FormationPreset preset)
    {
        if (_state.Phase != GamePhase.Deploying)
            return;

        GameEngine.ApplyPlayerTemplateDuringDeployment(_state, preset);
        _boardControl.ClearSelection();
        _boardControl.Invalidate();
        _audio.Play("menu_confirm");
        _speech.Speak($"已套用{preset.ToChineseName()}，可按 Tab 切回棋盘继续微调，或按回车确认开战", interrupt: true);
    }

    private void OnDeploymentSwapRequested(Position p1, Position p2)
    {
        if (GameEngine.TrySwapDeploymentPieces(_state, p1, p2, out string message))
        {
            _audio.Play("move_normal");
            _boardControl.Invalidate();
            _speech.Speak(message, interrupt: true);
        }
        else
        {
            _audio.Play("action_invalid");
            _speech.Speak(message, interrupt: true);
        }
    }

    private void ConfirmManualDeployment()
    {
        if (!GameEngine.TryConfirmDeployment(_state, out string message))
        {
            _audio.Play("action_invalid");
            _speech.Speak(message, interrupt: true);
            return;
        }

        _save.SaveCustomFormation(DeploymentValidator.ExportPlayerLayout(_state.Board));
        _save.SaveAutoSave(_state);

        _boardControl.ClearSelection();
        _lastActiveZone = _boardControl;
        _boardControl.SuppressNextFocusAnnouncement();
        _boardControl.Focus();

        RefreshHistoryList();
        UpdateMenuChecks();
        UpdateStatusBanner();

        _audio.Play("game_start");
        _speech.Speak($"{message}。当前位于 {_boardControl.GetCurrentCellSpeech()}", interrupt: true);
    }

    private void FlipAllRemainingAndStart()
    {
        if (_demoSession != null)
        {
            _demoComputeVersion++;
            _isDemoComputing = false;
            _boardControl.SetComputerThinking(false);

            if (!_demoSession.TryApplyOneClickFlipAll(out DemoStepEntry flippedEntry, out string demoMsg))
            {
                _audio.Play("action_invalid");
                _speech.Speak(demoMsg, interrupt: true);
                return;
            }

            _state = flippedEntry.StateSnapshot;
            _boardControl.UpdateStatePreservingCursor(_state);
            _lastActiveZone = _boardControl;
            _boardControl.SuppressNextFocusAnnouncement();
            _boardControl.Focus();
            SyncQuickJumpHookState();

            RefreshHistoryList(forceRebuild: true);
            UpdateMenuChecks();
            UpdateStatusBanner();

            _audio.Play("game_start");
            _speech.Speak($"{demoMsg}。当前位于 {_boardControl.GetCurrentCellSpeech()}", interrupt: true);
            return;
        }

        if (!GameEngine.TryFlipAllRemainingAndStart(_state, out string message))
        {
            _audio.Play("action_invalid");
            _speech.Speak(message, interrupt: true);
            return;
        }

        _gameSessionId++; // 取消可能正在等待中的异步翻棋任务
        _isComputerTurnRunning = false;
        _boardControl.SetComputerThinking(false);
        _boardControl.ClearSelection();
        _boardControl.Invalidate();
        _lastActiveZone = _boardControl;
        _boardControl.SuppressNextFocusAnnouncement();
        _boardControl.Focus();

        RefreshHistoryList();
        UpdateMenuChecks();
        UpdateStatusBanner();
        _save.SaveAutoSave(_state);

        _audio.Play("game_start");
        _speech.Speak($"{message}。当前位于 {_boardControl.GetCurrentCellSpeech()}", interrupt: true);
    }

    private async void OnDemoStepRequested(int delta)
    {
        if (_demoSession == null)
            return;

        if (delta < 0)
        {
            _demoComputeVersion++;
            _isDemoComputing = false;
            _boardControl.SetComputerThinking(false);

            if (!_demoSession.TryStepBackward(out DemoStepEntry prev))
            {
                _audio.Play("action_invalid");
                _speech.Speak("已在开局第 0 步，没有上一步了", interrupt: true);
                return;
            }

            _state = prev.StateSnapshot;
            _boardControl.UpdateStatePreservingCursor(_state);
            RefreshHistoryList();
            UpdateMenuChecks();
            UpdateStatusBanner();

            _audio.Play("piece_deselect");
            string backSpeech = _demoSession.CurrentIndex == 0
                ? "已退回开局第 0 步"
                : $"已退回{prev.SpeechReport}";
            _speech.Speak(backSpeech, interrupt: true);
            return;
        }

        if (_isDemoComputing)
        {
            _audio.Play("action_invalid");
            _speech.Speak("正在推演下一步，请稍候", interrupt: true);
            return;
        }

        if (_demoSession.TryStepForwardExisting(out DemoStepEntry existing))
        {
            _state = existing.StateSnapshot;
            _boardControl.UpdateStatePreservingCursor(_state);
            RefreshHistoryList();
            UpdateMenuChecks();
            UpdateStatusBanner();

            PlayDemoStepAudio(existing);
            _speech.Speak(existing.SpeechReport, interrupt: true);
            return;
        }

        if (_demoSession.IsAtGameOverFrontier)
        {
            _audio.Play("action_invalid");
            _speech.Speak($"已到推演终局，共 {_demoSession.TotalComputedSteps} 步。{_state.GameOverReason}。可按行首键 Home 回退查看", interrupt: true);
            return;
        }

        int session = _gameSessionId;
        int computeVer = ++_demoComputeVersion;
        _isDemoComputing = true;
        _boardControl.SetComputerThinking(true);
        UpdateStatusBanner();

        try
        {
            GameState baseSnapshot = _demoSession.CurrentState.CloneFull();
            DemoStepEntry? computed = await Task.Run(() => DemoSession.ComputeNextStepFrom(baseSnapshot, _ai));

            if (IsDisposed || session != _gameSessionId || computeVer != _demoComputeVersion || _demoSession == null)
                return;

            if (computed == null)
            {
                _audio.Play("action_invalid");
                _speech.Speak("推演已结束", interrupt: true);
                return;
            }

            _demoSession.AppendAndAdvance(computed);
            _state = computed.StateSnapshot;
            _boardControl.UpdateStatePreservingCursor(_state);
            RefreshHistoryList();
            UpdateMenuChecks();
            UpdateStatusBanner();

            PlayDemoStepAudio(computed);
            _speech.Speak(computed.SpeechReport, interrupt: true);
        }
        finally
        {
            if (!IsDisposed && session == _gameSessionId && computeVer == _demoComputeVersion)
            {
                _isDemoComputing = false;
                _boardControl.SetComputerThinking(false);
                UpdateStatusBanner();
            }
        }
    }

    private void OnPlayerFlipRequested(Position pos)
    {
        if (_demoSession != null || _state.CurrentTurn != Side.Player || _isComputerTurnRunning)
            return;

        int session = _gameSessionId;
        if (!GameEngine.TryFlipPiece(_state, pos, out MoveExecutionResult result))
        {
            _audio.Play("action_invalid");
            _speech.Speak(result.ErrorMessage, interrupt: true);
            return;
        }

        _boardControl.ClearSelection();
        _boardControl.Invalidate();
        RefreshHistoryList();
        UpdateMenuChecks();
        UpdateStatusBanner();
        _save.SaveAutoSave(_state);

        _audio.Play(result.SoundKey);
        _speech.Speak(result.SpeechReport, interrupt: true);

        if (result.GameEnded)
        {
            _baselineAutoSaveJson = _save.ReadRawAutoSaveJson();
            ScheduleVictoryOrDefeatAudio(result.Winner, session);
            return;
        }

        TriggerComputerTurnAsync(session, result.SpeechReport, isQuickFlipTurn: true);
    }

    private void OnPlayerMoveRequested(Position from, Position to)
    {
        if (_demoSession != null || _state.CurrentTurn != Side.Player || _isComputerTurnRunning)
            return;

        int session = _gameSessionId;
        if (!GameEngine.TryExecuteMove(_state, from, to, out MoveExecutionResult result))
        {
            _audio.Play("action_invalid");
            _speech.Speak(result.ErrorMessage, interrupt: true);
            return;
        }

        _boardControl.ClearSelection();
        _boardControl.Invalidate();
        RefreshHistoryList();
        UpdateStatusBanner();
        _save.SaveAutoSave(_state);

        PlayMoveFeedbackAudio(result);
        _speech.Speak(result.SpeechReport, interrupt: true);

        if (result.GameEnded)
        {
            _baselineAutoSaveJson = _save.ReadRawAutoSaveJson();
            ScheduleVictoryOrDefeatAudio(result.Winner, session);
            return;
        }

        TriggerComputerTurnAsync(session, result.SpeechReport, isQuickFlipTurn: false);
    }

    private async void TriggerComputerTurnAsync(int sessionId, string lastPlayerSpeech, bool isQuickFlipTurn)
    {
        _isComputerTurnRunning = true;
        _boardControl.SetComputerThinking(true);
        UpdateStatusBanner();

        try
        {
            GameState snapshotForAi = _state.CloneFull();
            AiDifficulty difficulty = _state.Difficulty;

            Task<AiTurnDecision?> aiTask = Task.Run(() => _ai.ChooseTurnAction(snapshotForAi, difficulty));
            Task speechWaitTask = WaitForPlayerSpeechToSettleAsync(lastPlayerSpeech, sessionId, isQuickFlipTurn);

            await Task.WhenAll(aiTask, speechWaitTask);

            if (IsDisposed || sessionId != _gameSessionId ||
                _state.Phase is not (GamePhase.Playing or GamePhase.FlippingAll))
            {
                return;
            }

            AiTurnDecision? decision = aiTask.Result;
            if (!decision.HasValue)
            {
                _state.Phase = GamePhase.GameOver;
                _state.Winner = Side.Player;
                _state.GameOverReason = "敌方已无子可走，己方获得胜利！";
                _save.SaveAutoSave(_state);
                _baselineAutoSaveJson = _save.ReadRawAutoSaveJson();
                UpdateStatusBanner();
                _audio.Play("game_victory");
                _speech.Speak(_state.GameOverReason, interrupt: false);
                return;
            }

            MoveExecutionResult aiResult;
            if (decision.Value.IsFlip)
            {
                if (!GameEngine.TryFlipPiece(_state, decision.Value.FlipPos, out aiResult))
                    return;
            }
            else
            {
                if (!GameEngine.TryExecuteMove(_state, decision.Value.Move.From, decision.Value.Move.To, out aiResult))
                    return;
            }

            _boardControl.Invalidate();
            RefreshHistoryList();
            UpdateMenuChecks();
            UpdateStatusBanner();
            _save.SaveAutoSave(_state);

            PlayMoveFeedbackAudio(aiResult);

            if (aiResult.AllPiecesFlippedTransition)
            {
                await Task.Delay(260);
                if (IsDisposed || sessionId != _gameSessionId)
                    return;

                _audio.Play("game_start");
                _speech.Speak(aiResult.SpeechReport, interrupt: false);
                return;
            }

            if (aiResult.GameEnded)
            {
                _baselineAutoSaveJson = _save.ReadRawAutoSaveJson();
                string endSpeech = decision.Value.IsFlip || aiResult.SpeechReport.StartsWith("电脑")
                    ? aiResult.SpeechReport
                    : $"电脑：{aiResult.SpeechReport}";
                _speech.Speak(endSpeech, interrupt: false);
                ScheduleVictoryOrDefeatAudio(aiResult.Winner, sessionId);
            }
            else if (decision.Value.IsFlip)
            {
                await Task.Delay(140);
                if (IsDisposed || sessionId != _gameSessionId)
                    return;

                if (_state.Phase != GamePhase.FlippingAll)
                {
                    _audio.Play("turn_player");
                    _speech.Speak($"{aiResult.SpeechReport}。轮到你行动", interrupt: false);
                }
                else
                {
                    _speech.Speak(aiResult.SpeechReport, interrupt: false);
                }
            }
            else
            {
                await Task.Delay(180);
                if (IsDisposed || sessionId != _gameSessionId)
                    return;

                _audio.Play("turn_player");
                string turnText = _state.Mode == GameMode.Flip ? "轮到你行动" : "轮到你走棋";
                string moveSpeech = aiResult.SpeechReport.StartsWith("电脑")
                    ? aiResult.SpeechReport
                    : $"电脑：{aiResult.SpeechReport}";
                _speech.Speak($"{moveSpeech}。{turnText}", interrupt: false);
            }
        }
        finally
        {
            if (!IsDisposed && sessionId == _gameSessionId)
            {
                _isComputerTurnRunning = false;
                _boardControl.SetComputerThinking(false);
                UpdateStatusBanner();
            }
        }
    }

    private async Task WaitForPlayerSpeechToSettleAsync(string spokenText, int sessionId, bool isQuickFlipTurn)
    {
        int minDelay = isQuickFlipTurn ? 460 : 750;
        await Task.Delay(minDelay);

        if (_speech.IsZdsrAvailable)
        {
            int waited = minDelay;
            int maxWait = isQuickFlipTurn ? 2200 : 4000;
            while (waited < maxWait)
            {
                if (IsDisposed || sessionId != _gameSessionId)
                    return;
                if (!_speech.IsZdsrSpeaking())
                    break;

                await Task.Delay(70);
                waited += 70;
            }
            await Task.Delay(100);
        }
        else
        {
            int targetMs = isQuickFlipTurn
                ? Math.Clamp(spokenText.Length * 115 + 240, 520, 1250)
                : Math.Clamp(spokenText.Length * 155 + 350, 950, 3200);
            int remaining = targetMs - minDelay;
            if (remaining > 0)
            {
                await Task.Delay(remaining);
            }
        }
    }

    private void PlayMoveFeedbackAudio(MoveExecutionResult result)
    {
        _audio.Play(result.SoundKey);
        if (result.FlagRevealedEvent)
        {
            Task.Delay(260).ContinueWith(_ =>
            {
                if (!IsDisposed) _audio.Play("flag_reveal");
            });
        }
    }

    private void ScheduleVictoryOrDefeatAudio(Side? winner, int sessionId)
    {
        string key = winner == Side.Player ? "game_victory" : "game_defeat";
        Task.Delay(550).ContinueWith(_ =>
        {
            if (!IsDisposed && sessionId == _gameSessionId)
                _audio.Play(key);
        });
    }

    private void PlayDemoStepAudio(DemoStepEntry entry)
    {
        int session = _gameSessionId;
        _audio.Play(entry.SoundKey);
        if (entry.FlagRevealedEvent)
        {
            Task.Delay(260).ContinueWith(_ =>
            {
                if (!IsDisposed && session == _gameSessionId)
                    _audio.Play("flag_reveal");
            });
        }
        if (entry.GameEnded)
        {
            string endKey = entry.Winner == Side.Player ? "game_victory" : "game_defeat";
            Task.Delay(550).ContinueWith(_ =>
            {
                if (!IsDisposed && session == _gameSessionId)
                    _audio.Play(endKey);
            });
        }
    }

    private void RefreshHistoryList(bool forceRebuild = false)
    {
        bool listFocused = _historyListBox.Focused;
        _historyListBox.BeginUpdate();
        try
        {
            if (_demoSession != null)
            {
                IReadOnlyList<DemoStepEntry> entries = _demoSession.Entries;
                if (_historyShowingRecords && !forceRebuild && _historyListBox.Items.Count == entries.Count - 1 && entries.Count > 0)
                {
                    _historyListBox.Items.Add(entries[^1].StepSummary);
                }
                else if (forceRebuild || !_historyShowingRecords || _historyListBox.Items.Count != entries.Count)
                {
                    _historyListBox.Items.Clear();
                    foreach (DemoStepEntry entry in entries)
                    {
                        _historyListBox.Items.Add(entry.StepSummary);
                    }
                }
                _historyShowingRecords = true;

                if (listFocused && _historyListBox.Items.Count > 0)
                {
                    _historyListBox.SelectedIndex = Math.Clamp(_demoSession.CurrentIndex, 0, _historyListBox.Items.Count - 1);
                    _historyPendingSelectLatest = false;
                }
                else
                {
                    _historyPendingSelectLatest = true;
                }
                return;
            }

            if (_state.Phase is GamePhase.Playing or GamePhase.FlippingAll or GamePhase.GameOver && _state.History.Count > 0)
            {
                if (_historyShowingRecords && !forceRebuild && _historyListBox.Items.Count == _state.History.Count - 1)
                {
                    _historyListBox.Items.Add(_state.History[^1].Summary);
                }
                else
                {
                    _historyListBox.Items.Clear();
                    foreach (MoveRecord rec in _state.History)
                    {
                        _historyListBox.Items.Add(rec.Summary);
                    }
                }
                _historyShowingRecords = true;

                if (listFocused && _historyListBox.Items.Count > 0)
                {
                    _historyListBox.SelectedIndex = _historyListBox.Items.Count - 1;
                    _historyPendingSelectLatest = false;
                }
                else
                {
                    _historyPendingSelectLatest = true;
                }
                return;
            }

            _historyShowingRecords = false;
            _historyListBox.Items.Clear();
            if (_state.Phase == GamePhase.NotStarted)
            {
                _historyListBox.Items.Add("尚未开始对局：请按 Alt 键打开【游戏】菜单，选择【开始新游戏】、【电脑对决】或【继续游戏】");
            }
            else if (_state.Phase == GamePhase.Deploying)
            {
                _historyListBox.Items.Add(DeployConfirmItemText);
                _historyListBox.Items.Add(DeployTemplateBalancedText);
                _historyListBox.Items.Add(DeployTemplateTriangleText);
                _historyListBox.Items.Add(DeployTemplateBlitzText);
            }
            else
            {
                string emptyMsg = _state.Phase == GamePhase.FlippingAll
                    ? "先翻后战阶段：请按回车轮流翻开棋子，全部翻完自动开战"
                    : _state.Mode == GameMode.Flip
                        ? "翻棋模式：在未翻棋子上按回车翻棋，在己方已翻棋子上按回车走棋"
                        : "尚无走棋记录（游戏已开局，请走棋）";
                _historyListBox.Items.Add(emptyMsg);
            }

            if (listFocused && _historyListBox.Items.Count > 0)
            {
                _historyListBox.SelectedIndex = 0;
                _historyPendingSelectLatest = false;
            }
            else
            {
                _historyPendingSelectLatest = true;
            }
        }
        finally
        {
            _historyListBox.EndUpdate();
        }
    }

    private void UpdateMenuChecks()
    {
        _confirmDeployMenuItem.Visible = _state.Phase == GamePhase.Deploying;
        _flipAllNowMenuItem.Visible = _state.Phase == GamePhase.FlippingAll;
        _resumeGameMenuItem.Enabled = _save.HasAutoSaveFile();

        _formBalancedItem.Checked = _settings.PreferredFormation == FormationPreset.Balanced;
        _formTriangleItem.Checked = _settings.PreferredFormation == FormationPreset.TriangleDefense;
        _formBlitzItem.Checked = _settings.PreferredFormation == FormationPreset.TwinWingBlitz;
        _formManualItem.Checked = _settings.PreferredFormation == FormationPreset.CustomManual;

        _modeOpenItem.Checked = _settings.PreferredMode == GameMode.Open;
        _modeDarkItem.Checked = _settings.PreferredMode == GameMode.Dark;
        _modeFlipItem.Checked = _settings.PreferredMode == GameMode.Flip;
        _modeFlipAllItem.Checked = _settings.PreferredMode == GameMode.FlipAllThenPlay;

        foreach (var (diff, item) in _difficultyItems)
        {
            item.Checked = _settings.PreferredDifficulty == diff;
        }
    }

    private void UpdateStatusBanner()
    {
        string phaseText;
        if (_demoSession != null)
        {
            if (_isDemoComputing)
            {
                phaseText = "推演演示模式：正在计算下一步...";
            }
            else if (_state.Phase == GamePhase.GameOver && !_demoSession.HasComputedNext)
            {
                phaseText = $"推演演示终局（第 {_demoSession.CurrentIndex}/{_demoSession.TotalComputedSteps} 步）：{_state.GameOverReason}";
            }
            else
            {
                phaseText = $"推演演示模式：第 {_demoSession.CurrentIndex}/{_demoSession.TotalComputedSteps} 步（Home上一步 / End下一步）";
            }

            _statusBanner.Text =
                $"状态：{phaseText} | 模式：{_state.Mode.ToChineseName()} | 难度：{_state.Difficulty.ToLevelDisplayText()} | Alt菜单 / Tab列表 / 数字行跳蓝方(Shift红方)";
            return;
        }

        phaseText = _state.Phase switch
        {
            GamePhase.NotStarted => "等待开始（请按 Alt 打开游戏菜单，选择开始新游戏、电脑对决或继续游戏）",
            GamePhase.Deploying => "手动布阵阶段（己方1~6行回车选子互换，Tab去列表或Alt游戏菜单确认开战）",
            GamePhase.FlippingAll =>
                $"轮流翻棋阶段（还剩 {BoardTopology.CountUnflippedPieces(_state.Board)} 枚未翻，Alt游戏菜单可一键全翻）",
            GamePhase.GameOver => $"对局已结束：{_state.GameOverReason}",
            _ => _state.CurrentTurn == Side.Player ? "轮到玩家行动" : "电脑正在思考..."
        };

        _statusBanner.Text =
            $"状态：{phaseText} | 模式：{_state.Mode.ToChineseName()} | 难度：{_state.Difficulty.ToLevelDisplayText()} | 步数：{_state.History.Count} | Alt菜单 / Tab列表 / 主键盘 1~9/0/-/= 跳己方，Shift+同键定位敌方";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel)
            return;

        if (_demoSession == null && _state.Phase is GamePhase.Playing or GamePhase.Deploying or GamePhase.FlippingAll)
        {
            _quickJumpHook.Uninstall();
            _boardControl.IsLowLevelQuickJumpHookActive = false;

            DialogResult choice = MessageBox.Show(
                this,
                "当前对局尚未结束，是否在退出前保存游戏进度？",
                "退出保存确认",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button1);

            if (choice == DialogResult.Cancel)
            {
                e.Cancel = true;
                BeginInvoke(() =>
                {
                    if (IsDisposed) return;
                    Control target = _lastActiveZone is { IsDisposed: false } ? _lastActiveZone : _boardControl;
                    if (target == _boardControl)
                        _boardControl.SuppressNextFocusAnnouncement();
                    target.Focus();
                    SyncQuickJumpHookState();
                    _speech.Speak("已取消退出，继续当前对局", interrupt: true);
                });
                return;
            }

            if (choice == DialogResult.Yes)
            {
                _state.SavedCursor = _boardControl.CursorPosition;
                if (_state.Phase == GamePhase.Deploying &&
                    DeploymentValidator.ValidateSideDeployment(_state.Board, Side.Player, out _))
                {
                    _save.SaveCustomFormation(DeploymentValidator.ExportPlayerLayout(_state.Board));
                }
                _save.SaveAutoSave(_state);
                _save.SaveSettings(_settings);
            }
            else if (choice == DialogResult.No)
            {
                _save.RestoreRawAutoSaveJson(_baselineAutoSaveJson);
                _save.SaveSettings(_settings);
            }
        }
        else
        {
            _save.SaveSettings(_settings);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        _quickJumpHook.Dispose();
        _audio.Dispose();
        _speech.Dispose();
    }
}
