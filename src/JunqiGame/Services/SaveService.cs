using System.Text.Json;
using JunqiGame.Core;

namespace JunqiGame.Services;

public sealed class UserSettings
{
    public GameMode PreferredMode { get; set; } = GameMode.Open;
    public AiDifficulty PreferredDifficulty { get; set; } = AiDifficulty.Major;
    public FormationPreset PreferredFormation { get; set; } = FormationPreset.Balanced;
}

public sealed class SaveService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _savesDir;
    private readonly string _autoSavePath;
    private readonly string _settingsPath;
    private readonly string _customFormationPath;

    public SaveService(string? customSavesDirectory = null)
    {
        _savesDir = customSavesDirectory ?? ResolveSavesDirectory();
        _autoSavePath = Path.Combine(_savesDir, "autosave.json");
        _settingsPath = Path.Combine(_savesDir, "settings.json");
        _customFormationPath = Path.Combine(_savesDir, "custom_formation.json");
    }

    private static string ResolveSavesDirectory()
    {
        string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
        string baseDir = !string.IsNullOrEmpty(exeDir) ? exeDir : AppContext.BaseDirectory;
        return Path.Combine(baseDir, "saves");
    }

    public bool HasAutoSaveFile() => File.Exists(_autoSavePath);

    public bool HasResumableGame()
    {
        GameState? state = LoadAutoSave();
        return state != null && state.Phase is GamePhase.Playing or GamePhase.Deploying or GamePhase.FlippingAll;
    }

    public string? ReadRawAutoSaveJson()
    {
        try
        {
            return File.Exists(_autoSavePath) ? File.ReadAllText(_autoSavePath) : null;
        }
        catch
        {
            return null;
        }
    }

    public void RestoreRawAutoSaveJson(string? rawJson)
    {
        try
        {
            if (rawJson == null)
            {
                if (File.Exists(_autoSavePath))
                    File.Delete(_autoSavePath);
            }
            else
            {
                Directory.CreateDirectory(_savesDir);
                File.WriteAllText(_autoSavePath, rawJson);
            }
        }
        catch
        {
            // 忽略还原异常
        }
    }

    public void SaveAutoSave(GameState state)
    {
        try
        {
            Directory.CreateDirectory(_savesDir);
            string json = JsonSerializer.Serialize(state, JsonOptions);
            File.WriteAllText(_autoSavePath, json);
        }
        catch
        {
            // 存档失败不影响正在进行的游戏
        }
    }

    public GameState? LoadAutoSave()
    {
        try
        {
            if (!File.Exists(_autoSavePath))
                return null;
            string json = File.ReadAllText(_autoSavePath);
            GameState? loaded = JsonSerializer.Deserialize<GameState>(json, JsonOptions);
            if (loaded != null)
            {
                loaded.Difficulty = NormalizeDifficulty(loaded.Difficulty);
            }
            return loaded;
        }
        catch
        {
            return null;
        }
    }

    public UserSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                string json = File.ReadAllText(_settingsPath);
                UserSettings? loaded = JsonSerializer.Deserialize<UserSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    loaded.PreferredDifficulty = NormalizeDifficulty(loaded.PreferredDifficulty);
                    return loaded;
                }
            }
        }
        catch
        {
            // 返回默认设置
        }
        return new UserSettings();
    }

    private static AiDifficulty NormalizeDifficulty(AiDifficulty difficulty) =>
        Enum.IsDefined(typeof(AiDifficulty), difficulty) ? difficulty : AiDifficulty.Major;

    public void SaveSettings(UserSettings settings)
    {
        try
        {
            Directory.CreateDirectory(_savesDir);
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
            // 忽略写入异常
        }
    }

    public Dictionary<string, PieceType>? LoadCustomFormation()
    {
        try
        {
            if (!File.Exists(_customFormationPath))
                return null;
            string json = File.ReadAllText(_customFormationPath);
            return JsonSerializer.Deserialize<Dictionary<string, PieceType>>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void SaveCustomFormation(Dictionary<string, PieceType> layout)
    {
        try
        {
            Directory.CreateDirectory(_savesDir);
            string json = JsonSerializer.Serialize(layout, JsonOptions);
            File.WriteAllText(_customFormationPath, json);
        }
        catch
        {
            // 忽略写入异常
        }
    }
}
