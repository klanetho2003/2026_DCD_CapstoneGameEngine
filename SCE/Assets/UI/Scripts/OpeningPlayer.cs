using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#endif

// 타이틀 인트로 (Pixel/10_Opening). opening_sequence.json 대로 그림을 바꾸고 소리를 낸다.
// - 켜질 때(OnEnable) 처음부터 재생. 1초 12프레임, 시계 기준(unscaled)이라 timeScale 0 에도 재생된다
// - 소리는 같은 시계로 미리 예약(PlayScheduled)해서 그림과 어긋나지 않는다. 시작 시각은 cue.sec (가장 큰 순간이 frame 에 오게 앞당긴 값)
// - 발사 소리(launch)는 하나로 연기부터 우주까지 이어지고, 크기는 json launch_gain 곡선을 따른다 (0 이 되면 멈춤)
// - 경보음은 미리보기(opening_preview.html)와 똑같이 미리 가공해 둔다: 1400Hz 아래만 + 짧게 자르고 줄임 + 약간 울림
// - 아무 키(마우스 클릭, 패드 버튼 포함)나 누르면 멈춘다. 끝까지 재생돼도, 건너뛰어도 onFinished 를 한 번 보낸다
// 다음 화면으로 넘어가는 연결은 여기서 하지 않는다 (팀 프로젝트의 Panel_Opening_Game 에서 onFinished 에 붙인다).
public class OpeningPlayer : MonoBehaviour
{
    [SerializeField] Image frameImage;
    [Tooltip("opening_u000 ~ opening_u127 (이름 순). json 의 order 숫자가 이 순서다")]
    [SerializeField] Sprite[] frames;
    [Tooltip("opening_sequence.json")]
    [SerializeField] TextAsset sequence;
    [Tooltip("Sounds/Opening 의 소리들. json cue 의 file 이름(확장자 빼고)으로 찾는다")]
    [SerializeField] AudioClip[] sounds;
    [Tooltip("비워 두면 json 에 적힌 경보음 파일을 쓴다. 넣으면 이 소리를 경보음으로 쓴다 (경보음 후보 바꿔 보기용)")]
    [SerializeField] AudioClip alarmOverride;
    [Tooltip("전체 크기에 곱한다 (나중에 설정창 효과음 크기를 연결할 자리)")]
    [Range(0f, 1f)] public float volume = 1f;
    public bool skippable = true;

    /// <summary>끝까지 재생됐거나 건너뛰었을 때 한 번</summary>
    public UnityEvent onFinished = new UnityEvent();

    [Header("타이틀로 넘겨주기")]
    [Tooltip("켜면 로고 장면에서 그림을 감추고 onHandoff 를 보낸다 (그 뒤 로고는 타이틀 화면이 직접 떨어뜨린다). 소리와 건너뛰기는 끝까지 그대로")]
    public bool handoffToTitle;
    [Tooltip("로고 장면 시작(json scenes.logo)에서 몇 프레임 뒤에 넘길지. 6 = 흰 화면 6장이 끝나는 장 (그 장부터 타이틀이 로고를 떨어뜨린다)")]
    public int handoffAfterLogo = 6;
    /// <summary>handoffToTitle 일 때, 넘겨주는 순간 한 번 (건너뛰면 오지 않고 onFinished 만 온다)</summary>
    public UnityEvent onHandoff = new UnityEvent();

    public bool IsFinished => _finished;
    /// <summary>재생 시작부터 지난 시간 (초, 시계 기준). 넘겨받은 쪽이 같은 박자로 움직이는 데 쓴다</summary>
    public double ElapsedSeconds => Time.unscaledTimeAsDouble - _startTime;
    /// <summary>넘겨주는 시각 (초). 없으면 -1</summary>
    public double HandoffSeconds => _handoffFrame >= 0 ? (double)_handoffFrame / _seq.fps : -1;
    public int Fps => _seq != null ? _seq.fps : 12;

    const double StartLead = 0.1;   // 첫 소리를 예약할 여유 (초)
    const double LookAhead = 0.2;   // 이만큼 앞의 소리를 미리 예약
    const int MinSources = 8;       // 0번 = 발사 소리, 나머지 = 효과음
    // 그림 건너뜀 막기: 게임을 켠 직후에는 씬 로드·데이터 로드로 화면이 잠깐씩 멈춘다.
    // 시계로 프레임을 정하니 멈춘 동안의 그림(특히 초반 한 장씩 바뀌는 부분)이 통째로 빠진다
    const double MaxFrameGap = 0.1;     // 이보다 길게 멈추면 멈춘 만큼 시계를 늦춘다 (1/12초 ≈ 0.083)
    const int SettleFrames = 3;         // 시작 전에 이만큼 연속으로 매끄러운 프레임을 기다린다
    const double MaxSettleWait = 1.0;   // 그래도 이 시간이 지나면 시작 (느린 PC)

    Sequence _seq;
    readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
    AudioClip _alarm;               // 가공한 경보음
    AudioSource[] _sources;
    double[] _busyUntil;            // 효과음 소스마다 dsp 기준으로 언제까지 쓰는지

    double _startTime, _startDsp;
    bool _clockStarted;
    int _smoothFrames;
    double _lastNow, _waitSince;
    int _nextCue, _shownFrame;
    bool _finished, _handedOff;
    int _handoffFrame = -1;
    // 발사 소리 크기 곡선 (json launch_gain = [[영상 초, 배율], ...], 사이는 직선)
    readonly List<double> _gainSec = new List<double>();
    readonly List<float> _gainValue = new List<float>();
    bool _launchActive;
    double _launchAt;
    float _launchVolume;

    #region json
#pragma warning disable 0649 // JsonUtility 가 채운다

    [Serializable]
    class Sequence
    {
        public int fps = 12;
        public int frames;
        public int[] order;
        public float master_volume = 0.5f;
        public Cue[] cues;
        // launch_gain 은 배열 안 배열이라 JsonUtility 가 못 읽는다 → ReadLaunchGain 에서 따로 읽음
        public AlarmShaping alarm_shaping;
        public string skip_text;
        public Scenes scenes;
    }

    [Serializable]
    class Scenes
    {
        public int logo = -1;
    }

    [Serializable]
    class Cue
    {
        public int frame;
        /// <summary>소리 시작 시각 (초). 없으면(0) frame / fps</summary>
        public float sec;
        public string cue;
        public string file;
        public float volume = 1f;
    }

    [Serializable]
    class AlarmShaping
    {
        public float lowpass_hz = 1400f;
        public float lowpass_q = 0.5f;
        public float attack_sec = 0.015f;
        public float hold_until_sec = 0.55f;
        public float release_end_sec = 0.65f;
        public float play_length_sec = 0.7f;
        public float reverb_wet = 0.35f;
        public float reverb_tail_sec = 0.9f;
    }

#pragma warning restore 0649
    #endregion

    void Awake()
    {
        _seq = sequence != null ? JsonUtility.FromJson<Sequence>(sequence.text) : null;
        if (_seq == null || _seq.order == null || _seq.order.Length == 0)
        {
            Debug.LogError("[OpeningPlayer] opening_sequence.json 이 없거나 비어 있습니다", this);
            _seq = null;
            return;
        }
        if (_seq.fps <= 0) _seq.fps = 12;
        if (_seq.cues == null) _seq.cues = new Cue[0];
        // 앞당긴 소리(sec)가 있어서 시작 시각 순으로 다시 줄 세운다 (예약은 앞에서부터 차례로)
        Array.Sort(_seq.cues, (a, b) => CueSeconds(a).CompareTo(CueSeconds(b)));
        if (_seq.alarm_shaping == null) _seq.alarm_shaping = new AlarmShaping();
        ReadLaunchGain(sequence.text, _gainSec, _gainValue);

        if (sounds != null)
            foreach (var clip in sounds)
                if (clip != null)
                    _clips[clip.name] = clip;

        var alarmSource = alarmOverride;
        if (alarmSource == null)
            foreach (var c in _seq.cues)
                if (c.cue == "alarm" && (alarmSource = FindClip(c.file)) != null)
                    break;
        if (alarmSource != null)
            _alarm = BakeAlarm(alarmSource, _seq.alarm_shaping);

        var list = new List<AudioSource>(GetComponents<AudioSource>());
        while (list.Count < MinSources)
            list.Add(gameObject.AddComponent<AudioSource>());
        foreach (var s in list)
        {
            s.playOnAwake = false;
            s.loop = false;
            s.spatialBlend = 0f;
            s.ignoreListenerPause = true;
        }
        _sources = list.ToArray();
        _busyUntil = new double[_sources.Length];
    }

    void OnEnable()
    {
        Restart();
    }

    void OnDisable()
    {
        StopAll();
    }

    /// <summary>처음부터 다시 재생</summary>
    public void Restart()
    {
        StopAll();
        _finished = _seq == null;
        if (_handedOff)
            SetVisuals(true);
        _handedOff = false;
        _handoffFrame = _seq != null && _seq.scenes != null && _seq.scenes.logo >= 0 ? _seq.scenes.logo + handoffAfterLogo : -1;
        _nextCue = 0;
        _shownFrame = -1;
        _launchActive = false;
        // 시계는 화면이 안정된 뒤 Update 에서 시작한다 (그동안 첫 그림)
        _clockStarted = false;
        _smoothFrames = 0;
        _lastNow = _waitSince = Time.unscaledTimeAsDouble;
        ShowFrame(0);
    }

    void StartClock(double now)
    {
        _clockStarted = true;
        _startTime = now + StartLead;
        _startDsp = AudioSettings.dspTime + StartLead;
    }

    /// <summary>바로 멈추고 끝났다고 알린다</summary>
    public void Skip()
    {
        if (_finished)
            return;
        StopAll();
        Finish();
    }

    void Update()
    {
        if (_finished)
            return;

        double now = Time.unscaledTimeAsDouble;
        double gap = now - _lastNow;
        _lastNow = now;

        if (!_clockStarted)
        {
            _smoothFrames = gap <= MaxFrameGap ? _smoothFrames + 1 : 0;
            if (_smoothFrames < SettleFrames && now - _waitSince < MaxSettleWait)
                return;
            StartClock(now);
        }
        else if (gap > MaxFrameGap)
        {
            // 멈춘 동안은 한 프레임만 지난 것으로 친다 (뒤에 남은 소리 예약도 같이 밀림)
            double lost = gap - 1.0 / _seq.fps;
            _startTime += lost;
            _startDsp += lost;
        }

        double t = now - _startTime;

        if (skippable && t > 0 && AnyInputPressed())
        {
            Skip();
            return;
        }

        // 그림
        int f = (int)Math.Floor(Math.Max(0, t) * _seq.fps);
        if (f >= _seq.order.Length)
        {
            Finish();
            return;
        }
        ShowFrame(f);

        // 타이틀로 넘겨주기: 그림만 감추고 (소리·시계는 계속) 알린다
        if (handoffToTitle && !_handedOff && _handoffFrame >= 0 && f >= _handoffFrame)
        {
            _handedOff = true;
            SetVisuals(false);
            onHandoff.Invoke();
        }

        // 소리 예약
        while (_nextCue < _seq.cues.Length)
        {
            var cue = _seq.cues[_nextCue];
            double at = CueSeconds(cue);
            if (at > t + LookAhead)
                break;
            Schedule(cue, at);
            _nextCue++;
        }

        // 발사 소리 크기 (launch_gain 곡선, 0 이 되면 멈춤)
        if (_launchActive)
        {
            float g = LaunchGain(t);
            if (g <= 0f && t >= _launchAt)
            {
                _sources[0].Stop();
                _launchActive = false;
            }
            else
                _sources[0].volume = _launchVolume * g;
        }
    }

    double CueSeconds(Cue cue) => cue.sec > 0f ? cue.sec : (double)cue.frame / _seq.fps;

    /// <summary>영상 t초의 발사 소리 배율. 곡선이 없으면 1, 처음 점 앞은 처음 값, 끝 점 뒤는 끝 값</summary>
    float LaunchGain(double t)
    {
        int n = _gainSec.Count;
        if (n == 0) return 1f;
        if (t <= _gainSec[0]) return _gainValue[0];
        for (int i = 1; i < n; i++)
        {
            if (t > _gainSec[i]) continue;
            double span = _gainSec[i] - _gainSec[i - 1];
            float k = span > 0 ? (float)((t - _gainSec[i - 1]) / span) : 1f;
            return Mathf.Lerp(_gainValue[i - 1], _gainValue[i], k);
        }
        return _gainValue[n - 1];
    }

    // json 의 "launch_gain": [[13.833, 0.35], [15.583, 1.0], ...] 를 읽는다 (숫자를 두 개씩 짝지음)
    static void ReadLaunchGain(string json, List<double> secs, List<float> values)
    {
        secs.Clear();
        values.Clear();
        int key = json.IndexOf("\"launch_gain\"", StringComparison.Ordinal);
        int start = key >= 0 ? json.IndexOf('[', key) : -1;
        if (start < 0) return;
        int depth = 0, end = start;
        for (; end < json.Length; end++)
        {
            if (json[end] == '[') depth++;
            else if (json[end] == ']' && --depth == 0) break;
        }
        var nums = Regex.Matches(json.Substring(start, end - start), @"-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?");
        for (int i = 0; i + 1 < nums.Count; i += 2)
        {
            secs.Add(double.Parse(nums[i].Value, CultureInfo.InvariantCulture));
            values.Add(float.Parse(nums[i + 1].Value, CultureInfo.InvariantCulture));
        }
    }

    // 그림·글자(자식 오브젝트)만 켜고 끈다. 소리는 루트에 있어서 그대로
    void SetVisuals(bool on)
    {
        foreach (Transform child in transform)
            child.gameObject.SetActive(on);
    }

    void ShowFrame(int f)
    {
        if (_seq == null || f == _shownFrame || frameImage == null || frames == null)
            return;
        _shownFrame = f;
        int index = _seq.order[Mathf.Clamp(f, 0, _seq.order.Length - 1)];
        if (index >= 0 && index < frames.Length)
            frameImage.sprite = frames[index];
    }

    void Schedule(Cue cue, double at)
    {
        float vol = cue.volume * _seq.master_volume * volume;
        double dsp = _startDsp + at;

        switch (cue.cue)
        {
            case "launch":
            {
                var clip = FindClip(cue.file);
                if (clip == null) return;
                var launch = _sources[0];
                launch.Stop();
                launch.clip = clip;
                _launchVolume = vol;
                _launchAt = at;
                _launchActive = true;
                launch.volume = vol * LaunchGain(at);
                launch.PlayScheduled(dsp);
                return;
            }
            case "alarm":
                PlayAt(_alarm != null ? _alarm : FindClip(cue.file), vol, dsp);
                return;
            default:
                PlayAt(FindClip(cue.file), vol, dsp);
                return;
        }
    }

    void PlayAt(AudioClip clip, float vol, double dsp)
    {
        if (clip == null)
            return;
        // 비어 있는 효과음 소스 (없으면 가장 먼저 끝나는 것)
        int pick = 1;
        for (int i = 1; i < _sources.Length; i++)
            if (_busyUntil[i] < _busyUntil[pick])
                pick = i;
        var s = _sources[pick];
        s.Stop();
        s.clip = clip;
        s.volume = vol;
        s.PlayScheduled(dsp);
        _busyUntil[pick] = dsp + clip.length;
    }

    void StopAll()
    {
        if (_sources == null)
            return;
        for (int i = 0; i < _sources.Length; i++)
        {
            _sources[i].Stop();
            _busyUntil[i] = 0;
        }
        _launchActive = false;
    }

    void Finish()
    {
        if (_finished)
            return;
        _finished = true;
        onFinished.Invoke();
    }

    AudioClip FindClip(string file)
    {
        if (string.IsNullOrEmpty(file))
            return null;
        var key = System.IO.Path.GetFileNameWithoutExtension(file);
        if (_clips.TryGetValue(key, out var clip))
            return clip;
        Debug.LogWarning("[OpeningPlayer] 소리가 없습니다: " + file + " (Sounds/Opening 에 넣고 sounds 목록에 추가)", this);
        _clips[key] = null;
        return null;
    }

    static bool AnyInputPressed()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null && kb.anyKey.wasPressedThisFrame)
            return true;
        var mouse = Mouse.current;
        if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame))
            return true;
        var pad = Gamepad.current;
        if (pad != null)
            foreach (var control in pad.allControls)
                if (control is ButtonControl button && !button.synthetic && button.wasPressedThisFrame)
                    return true;
        return false;
#else
        return Input.anyKeyDown;
#endif
    }

    #region 경보음 가공 (미리보기와 같은 계산)

    // 미리보기(Web Audio):
    //   소리(0.7초만) → 로우패스 1400Hz → 크기 0→1 (0.015초) · 유지 (0.55초까지) · 0 (0.65초에) → 그대로 출력
    //                                                                              └→ ×0.35 → 울림(0.9초 동안 줄어드는 잡음) → 출력
    static AudioClip BakeAlarm(AudioClip src, AlarmShaping a)
    {
        int rate = src.frequency;
        int ch = src.channels;
        var raw = new float[src.samples * ch];
        if (!src.GetData(raw, 0))
        {
            Debug.LogWarning("[OpeningPlayer] 경보음 데이터를 못 읽어서 가공 없이 씁니다 (Load Type = Decompress On Load 필요): " + src.name);
            return null;
        }

        int playLen = Mathf.Min(src.samples, Mathf.RoundToInt(a.play_length_sec * rate));
        int irLen = Mathf.Max(1, Mathf.RoundToInt(a.reverb_tail_sec * rate));
        int outLen = playLen + irLen;
        var output = new float[outLen * 2];

        // 울림 잡음 (스테레오, 매번 같은 소리가 나게 고정 시드)
        var rng = new System.Random(1234);
        var ir = new double[2][];
        double power = 0;
        for (int c = 0; c < 2; c++)
        {
            ir[c] = new double[irLen];
            for (int i = 0; i < irLen; i++)
            {
                double v = (rng.NextDouble() * 2 - 1) * Math.Pow(1 - (double)i / irLen, 3);
                ir[c][i] = v;
                power += v * v;
            }
        }
        // Web Audio ConvolverNode 의 normalize 와 같은 크기 맞춤
        double scale = 0.00125 / Math.Sqrt(power / (2.0 * irLen)) * (44100.0 / rate);

        for (int c = 0; c < 2; c++)
        {
            int sc = Mathf.Min(c, ch - 1);
            var dry = new double[playLen];
            for (int i = 0; i < playLen; i++)
                dry[i] = raw[i * ch + sc];

            Lowpass(dry, rate, a.lowpass_hz, a.lowpass_q);

            for (int i = 0; i < playLen; i++)
                dry[i] *= Envelope((double)i / rate, a);

            var wet = Convolve(dry, ir[c]);
            for (int i = 0; i < outLen; i++)
            {
                double d = i < playLen ? dry[i] : 0;
                double w = i < wet.Length ? wet[i] * scale * a.reverb_wet : 0;
                output[i * 2 + c] = (float)(d + w);
            }
        }

        var clip = AudioClip.Create(src.name + "_shaped", outLen, 2, rate, false);
        clip.SetData(output, 0);
        return clip;
    }

    static double Envelope(double t, AlarmShaping a)
    {
        if (t < a.attack_sec) return t / Math.Max(1e-6, a.attack_sec);
        if (t < a.hold_until_sec) return 1;
        if (t < a.release_end_sec) return 1 - (t - a.hold_until_sec) / Math.Max(1e-6, a.release_end_sec - a.hold_until_sec);
        return 0;
    }

    // Web Audio BiquadFilterNode lowpass (Q 는 dB 로 해석)
    static void Lowpass(double[] x, int rate, double freq, double qDb)
    {
        double w0 = 2 * Math.PI * freq / rate;
        double alpha = Math.Sin(w0) / (2 * Math.Pow(10, qDb / 20));
        double cos = Math.Cos(w0);
        double b0 = (1 - cos) / 2, b1 = 1 - cos, b2 = (1 - cos) / 2;
        double a0 = 1 + alpha, a1 = -2 * cos, a2 = 1 - alpha;
        b0 /= a0; b1 /= a0; b2 /= a0; a1 /= a0; a2 /= a0;
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double x0 = x[i];
            double y0 = b0 * x0 + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = x0; y2 = y1; y1 = y0;
            x[i] = y0;
        }
    }

    // FFT 로 길게 섞기 (울림)
    static double[] Convolve(double[] a, double[] b)
    {
        int len = a.Length + b.Length - 1;
        int n = 1;
        while (n < len) n <<= 1;
        var ar = new double[n]; var ai = new double[n];
        var br = new double[n]; var bi = new double[n];
        Array.Copy(a, ar, a.Length);
        Array.Copy(b, br, b.Length);
        Fft(ar, ai, false);
        Fft(br, bi, false);
        for (int i = 0; i < n; i++)
        {
            double re = ar[i] * br[i] - ai[i] * bi[i];
            double im = ar[i] * bi[i] + ai[i] * br[i];
            ar[i] = re; ai[i] = im;
        }
        Fft(ar, ai, true);
        var result = new double[len];
        for (int i = 0; i < len; i++)
            result[i] = ar[i] / n;
        return result;
    }

    static void Fft(double[] re, double[] im, bool inverse)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int size = 2; size <= n; size <<= 1)
        {
            double ang = 2 * Math.PI / size * (inverse ? 1 : -1);
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            int half = size >> 1;
            for (int start = 0; start < n; start += size)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < half; k++)
                {
                    int p = start + k, q = p + half;
                    double tr = re[q] * cr - im[q] * ci;
                    double ti = re[q] * ci + im[q] * cr;
                    re[q] = re[p] - tr; im[q] = im[p] - ti;
                    re[p] += tr; im[p] += ti;
                    double ncr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = ncr;
                }
            }
        }
    }

    #endregion
}
