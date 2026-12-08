using System.Collections.Concurrent;
using NAudio.Wave;

namespace JunqiGame.Services;

/// <summary>
/// 外部 sounds/ 音效加载与多通道非阻塞播放服务。
/// 规则：优先读取 .wav，其次读取 .mp3；将字节缓存于内存，不锁死外部音频文件；任何文件暂缺或损坏均静默跳过不报错。
/// </summary>
public sealed class AudioService : IDisposable
{
    private readonly record struct CachedSound(byte[] Data, bool IsMp3);

    private static readonly IReadOnlyDictionary<string, string> FallbackKeys =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["move_camp"] = "move_normal",
            ["mine_defuse"] = "battle_win"
        };

    private readonly string _soundsDirectory;
    private readonly ConcurrentDictionary<string, CachedSound?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _cursorLock = new();
    private WaveOutEvent? _activeCursorPlayer;
    private readonly List<WaveOutEvent> _activeEffects = [];
    private readonly object _effectsLock = new();
    private bool _disposed;

    public string SoundsDirectory => _soundsDirectory;

    public AudioService(string? customSoundsDirectory = null)
    {
        _soundsDirectory = customSoundsDirectory ?? ResolveSoundsDirectory();
    }

    private static string ResolveSoundsDirectory()
    {
        string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrEmpty(exeDir))
        {
            string besideExe = Path.Combine(exeDir, "sounds");
            if (Directory.Exists(besideExe))
                return besideExe;
        }

        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
        {
            string candidate = Path.Combine(dir, "sounds");
            if (Directory.Exists(candidate))
                return candidate;
            dir = Directory.GetParent(dir)?.FullName;
        }

        return Path.Combine(exeDir ?? AppContext.BaseDirectory, "sounds");
    }

    public bool HasSoundFile(string key) => ResolveAudioData(key) is not null;

    public void Play(string key)
    {
        if (_disposed || string.IsNullOrWhiteSpace(key))
            return;

        CachedSound? sound = ResolveAudioData(key);
        if (sound is null)
            return;

        bool isCursorSound = key.StartsWith("cursor_", StringComparison.OrdinalIgnoreCase) ||
                             key.Equals("menu_nav", StringComparison.OrdinalIgnoreCase);

        try
        {
            var memStream = new MemoryStream(sound.Value.Data, writable: false);
            WaveStream reader = sound.Value.IsMp3
                ? new Mp3FileReader(memStream)
                : new WaveFileReader(memStream);

            var player = new WaveOutEvent();
            player.Init(reader);

            if (isCursorSound)
            {
                lock (_cursorLock)
                {
                    if (_activeCursorPlayer != null)
                    {
                        try { _activeCursorPlayer.Stop(); } catch { }
                    }
                    _activeCursorPlayer = player;
                }
            }
            else
            {
                lock (_effectsLock)
                {
                    _activeEffects.Add(player);
                }
            }

            player.PlaybackStopped += (_, _) =>
            {
                if (isCursorSound)
                {
                    lock (_cursorLock)
                    {
                        if (ReferenceEquals(_activeCursorPlayer, player))
                            _activeCursorPlayer = null;
                    }
                }
                else
                {
                    lock (_effectsLock)
                    {
                        _activeEffects.Remove(player);
                    }
                }

                try { player.Dispose(); } catch { }
                try { reader.Dispose(); } catch { }
                try { memStream.Dispose(); } catch { }
            };

            player.Play();
        }
        catch
        {
            // 按要求：缺失或无法解码的外部音频文件静默跳过，绝不弹出报错中断游戏
        }
    }

    private CachedSound? ResolveAudioData(string key)
    {
        CachedSound? primary = LoadOrGetCached(key);
        if (primary is not null)
            return primary;

        if (FallbackKeys.TryGetValue(key, out string? fallbackKey))
            return LoadOrGetCached(fallbackKey);

        return null;
    }

    private CachedSound? LoadOrGetCached(string key)
    {
        if (_cache.TryGetValue(key, out CachedSound? cached))
            return cached;

        CachedSound? loaded = TryLoadFromDisk(key);
        _cache[key] = loaded;
        return loaded;
    }

    private CachedSound? TryLoadFromDisk(string key)
    {
        if (!Directory.Exists(_soundsDirectory))
            return null;

        string wavPath = Path.Combine(_soundsDirectory, $"{key}.wav");
        if (File.Exists(wavPath))
        {
            try
            {
                return new CachedSound(File.ReadAllBytes(wavPath), IsMp3: false);
            }
            catch
            {
                // 忽略读取异常
            }
        }

        string mp3Path = Path.Combine(_soundsDirectory, $"{key}.mp3");
        if (File.Exists(mp3Path))
        {
            try
            {
                return new CachedSound(File.ReadAllBytes(mp3Path), IsMp3: true);
            }
            catch
            {
                // 忽略读取异常
            }
        }

        return null;
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_cursorLock)
        {
            if (_activeCursorPlayer != null)
            {
                try { _activeCursorPlayer.Stop(); } catch { }
                try { _activeCursorPlayer.Dispose(); } catch { }
                _activeCursorPlayer = null;
            }
        }

        lock (_effectsLock)
        {
            foreach (WaveOutEvent player in _activeEffects.ToArray())
            {
                try { player.Stop(); } catch { }
                try { player.Dispose(); } catch { }
            }
            _activeEffects.Clear();
        }
    }
}
