using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Astetrisk.App.Audio;

/// <summary>
/// 音效池。
///
/// 不用 System.Media.SoundPlayer：它底层是 winmm 的 PlaySound，整个进程同一时间
/// 只能播一个声音，新音效一响就把上一个掐断（长音听着像被截断、多键同按丢音）。
/// 也不用 WPF 的 MediaPlayer：它的 Open 是异步的，启动后要一两秒才能就绪，
/// 开局倒计时这种"启动后立刻要响"的音效会直接没声。
///
/// 这里用 NAudio 自己混音：所有音效预解码成 44.1kHz 立体声 float 缓冲，
/// 一个 WaveOutEvent 持续输出，Play 只是把一段缓冲挂到混音器里，延迟约 40ms。
/// </summary>
public static class SoundPool
{
    private const int SampleRate = 44100;
    private const int MaxVoices = 48;
    private const float MasterVolume = 0.85f;

    /// <summary>音效名 → 同时可叠加的声部数。</summary>
    private static readonly Dictionary<string, int> SoundNames = new()
    {
        ["move"] = 4,
        ["rotate"] = 4,
        ["spin"] = 2,
        ["soft"] = 3,
        ["hdrop"] = 3,
        ["hold"] = 2,
        ["lose"] = 1,
        ["clear_line"] = 3,
        ["clear_tetris"] = 2,
        ["clear_btb"] = 2,
        ["win"] = 1,
        ["countdown"] = 2,
        ["go"] = 1,
    };

    /// <summary>
    /// 文件名不带 se_ 前缀的额外音效，单独列一张表。
    /// ui_hover = button-hover.wav（鼠标掠过按钮），ui_click = button.wav（真的按下），
    /// garbage_rise = garbage_lines.wav（垃圾整批开始往上压，1.6 秒的长音，只播一次）。
    /// </summary>
    private static readonly Dictionary<string, (string File, int Voices)> ExtraSounds = new()
    {
        ["ui_hover"] = ("button-hover.wav", 4),
        ["ui_click"] = ("button.wav", 4),
        // 每压上来一行响一次（滚入间隔 83ms，声音本体约 0.2 秒），留 4 个声部够叠。
        ["garbage_rise"] = ("garbage_lines.wav", 4),
    };

    private static readonly Dictionary<string, float[]> Samples = new();
    private static readonly Dictionary<string, int> VoicesPerSound = new();
    private static readonly Dictionary<string, int> Counters = new();
    private static readonly object Gate = new();

    private static readonly List<Voice> Active = new();
    private static WaveOutEvent? _output;

    /// <summary>已加载的音效数量。</summary>
    public static int LoadedCount => Samples.Count;

    /// <summary>自检用：当前可用的声部上限。</summary>
    public static int ReadyVoices => Samples.Count;

    public static int PlayCount(string name) => Counters.TryGetValue(name, out var count) ? count : 0;

    public static void ResetCounters()
    {
        Counters.Clear();
        lock (Gate) Active.Clear();
    }

    public static void Preload()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Assets", "Sound");

        foreach (var (name, voices) in SoundNames)
        {
            var path = Path.Combine(directory, $"se_{name}.wav");
            if (!File.Exists(path)) continue;

            try
            {
                Samples[name] = Decode(path);
                VoicesPerSound[name] = voices;
            }
            catch
            {
                // 单个音效损坏不影响其它音效。
            }
        }

        foreach (var (name, sound) in ExtraSounds)
        {
            var path = Path.Combine(directory, sound.File);
            if (!File.Exists(path)) continue;

            try
            {
                Samples[name] = Decode(path);
                VoicesPerSound[name] = sound.Voices;
            }
            catch
            {
                // 同上：坏一个不影响别的。
            }
        }

        try
        {
            // 显式转成 16bit PCM 再交给 waveOut：部分声卡/驱动对 32bit float
            // 的 waveOut 支持不好，会播成噪音（听起来就是"崩坏"）。
            _output = new WaveOutEvent { DesiredLatency = 100, NumberOfBuffers = 4 };
            _output.Init(new SampleToWaveProvider16(new Mixer()));
            _output.Play();
        }
        catch
        {
            // 没有音频设备时静默降级。
            _output = null;
        }
    }

    /// <summary>
    /// 播放一个音效。<paramref name="volume"/> 是这一声的独立音量，
    /// 用来把对面 AI 的声音压低（0.3 倍），分清"我"和"对手"。
    /// </summary>
    public static void Play(string name, float volume = 1f)
    {
        Counters[name] = PlayCount(name) + 1;

        if (_output is null) return;
        if (!Samples.TryGetValue(name, out var buffer)) return;

        lock (Gate)
        {
            // 同名声部用满时抢掉最旧的那个，避免同一个音效叠成一团噪音。
            var limit = VoicesPerSound.TryGetValue(name, out var max) ? max : 1;
            var oldest = -1;

            for (var i = 0; i < Active.Count; i++)
            {
                if (Active[i].Name != name) continue;
                if (oldest < 0 || Active[i].StartedAt < Active[oldest].StartedAt) oldest = i;
            }

            var playing = oldest >= 0
                ? Active.Count(voice => voice.Name == name)
                : 0;

            if (oldest >= 0 && playing >= limit) Active.RemoveAt(oldest);
            if (Active.Count >= MaxVoices) Active.RemoveAt(0);

            Active.Add(new Voice(name, buffer, Math.Clamp(volume, 0f, 1f)));
        }
    }

    /// <summary>把音频文件解码成 44.1kHz、立体声、交错排列的 float 缓冲。</summary>
    private static float[] Decode(string path)
    {
        using var reader = new AudioFileReader(path);

        ISampleProvider source = reader;
        if (source.WaveFormat.SampleRate != SampleRate)
            source = new WdlResamplingSampleProvider(source, SampleRate);

        var channels = source.WaveFormat.Channels;
        var pending = new List<float>(SampleRate * 2);
        var chunk = new float[SampleRate];

        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (channels == 1)
            {
                for (var i = 0; i < read; i++)
                {
                    pending.Add(chunk[i]);
                    pending.Add(chunk[i]);
                }
            }
            else
            {
                for (var i = 0; i + 1 < read; i += channels)
                {
                    pending.Add(chunk[i]);
                    pending.Add(chunk[i + 1]);
                }
            }
        }

        return pending.ToArray();
    }

    private sealed class Voice
    {
        public Voice(string name, float[] samples, float volume)
        {
            Name = name;
            Samples = samples;
            Volume = volume;
            StartedAt = Environment.TickCount64;
        }

        public string Name { get; }

        public float Volume { get; }

        public float[] Samples { get; }

        public long StartedAt { get; }

        public int Position { get; set; }

        public bool Finished => Position >= Samples.Length;

        public void Stop() => Position = Samples.Length;
    }

    /// <summary>把当前所有声部叠加成一个立体声输出。</summary>
    private sealed class Mixer : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);

            lock (Gate)
            {
                for (var v = Active.Count - 1; v >= 0; v--)
                {
                    var voice = Active[v];
                    if (voice.Finished)
                    {
                        Active.RemoveAt(v);
                        continue;
                    }

                    var position = voice.Position;
                    var samples = voice.Samples;
                    var limit = Math.Min(count, samples.Length - position);

                    var gain = MasterVolume * voice.Volume;
                    for (var i = 0; i < limit; i++)
                        buffer[offset + i] += samples[position + i] * gain;

                    voice.Position = position + limit;

                    if (voice.Finished) Active.RemoveAt(v);
                }
            }

            for (var i = 0; i < count; i++)
            {
                var value = buffer[offset + i];
                if (value > 1f) buffer[offset + i] = 1f;
                else if (value < -1f) buffer[offset + i] = -1f;
            }

            return count;
        }
    }
}
