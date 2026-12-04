using System.Collections.Generic;
using UnityEngine;

/// <summary>배경음악 이름 (Assets/UI/Resources/Music/bgm_&lt;이름&gt;.mp3 · .wav)</summary>
public static class Bgm
{
    public const string Title = "title";
    /// <summary>
    /// 행성 선택은 지금 타이틀 곡을 이어서 쓴다 — 같은 곡이라 타이틀 → 행성 선택에서 끊기지 않고 계속 나온다.
    /// 따로 곡을 만들면 "planet_select" 로 바꾸고 Resources/Music/bgm_planet_select 를 넣는다.
    /// </summary>
    public const string PlanetSelect = Title;
    public const string InGame = "ingame";
    /// <summary>츄르 박스가 떠 있는 동안 반복하는 테마 (PlayTheme 으로 브금 위에 겹쳐 튼다)</summary>
    public const string ChuruLure = "churu_lure";
}

/// <summary>
/// 배경음악 재생. UIMusic.Play(Bgm.Title) 한 줄.
/// - 반복 재생, 화면이 바뀌면 크로스페이드 (이전 곡 줄이고 새 곡 키움)
/// - 이미 그 곡이 나오고 있으면 처음부터 다시 틀지 않는다
/// - 파일이 없는 곡이면 지금 곡만 서서히 끈다 (나중에 파일만 넣으면 바로 나옴)
/// - 음량 = 설정창 "배경음" (SoundSettings.Bgm), 바꾸면 바로 반영
/// - timeScale 0 (일시정지) 에도 계속 나온다
/// - 테마 (PlayTheme): 츄르 박스처럼 잠깐 바꿔 트는 반복 곡. 트는 동안 브금은 소리만 꺼졌다가 (곡은 계속 흐름) 테마가 끝나면 다시 들린다
/// </summary>
public static class UIMusic
{
    // 효과음보다 뒤에 깔리게. 설정 가운데(50)일 때 = 예전 값으로 배경음 1칸 · 효과음 가운데 (직접 들어 보고 맞춘 균형)
    private const float BASE_VOLUME = 0.12f;
    private const float DEFAULT_FADE = 1.0f;
    // 츄르 테마: 브금 대신 나오는 이벤트 곡이라 브금보다 조금 크게 (가운데 설정에서 브금 0.06 · 테마 0.15 · 효과음 약 0.35~0.4)
    private const float THEME_VOLUME = 0.3f;
    private const float THEME_DUCK = 0f;      // 테마가 나오는 동안 브금 크기 비율 — 0 = 완전히 꺼서 겹쳐 들리지 않게 (테마가 끝나면 다시 커짐)
    private const float THEME_FADE_IN = 0.3f;

    private static readonly Dictionary<string, AudioClip> s_clips = new Dictionary<string, AudioClip>();
    private static Player s_player;

    /// <summary>지금 틀고 있는 (또는 틀려고 한) 곡 이름</summary>
    public static string Current { get; private set; }

    /// <summary>지금 겹쳐 틀고 있는 테마 이름 (없으면 null)</summary>
    public static string Theme { get; private set; }

    public static void Play(string name, float fade = DEFAULT_FADE)
    {
        if (string.IsNullOrEmpty(name) || name == Current)
            return;
        Current = name;

        AudioClip clip = GetClip(name);
        EnsurePlayer().CrossFade(clip, fade);
    }

    public static void Stop(float fade = DEFAULT_FADE)
    {
        Current = null;
        if (s_player != null)
            s_player.CrossFade(null, fade);
    }

    /// <param name="delay">이 시간(초) 뒤에 테마가 시작한다 (등장 효과음이 끝날 즈음). 브금은 바로 작아지기 시작</param>
    public static void PlayTheme(string name, float delay = 0f)
    {
        if (string.IsNullOrEmpty(name) || name == Theme)
            return;
        AudioClip clip = GetClip(name);
        if (clip == null)
            return;
        Theme = name;
        EnsurePlayer().StartTheme(clip, delay);
    }

    public static void StopTheme(float fade = 0.4f)
    {
        if (Theme == null)
            return;
        Theme = null;
        if (s_player != null)
            s_player.StopTheme(fade);
    }

    private static AudioClip GetClip(string name)
    {
        if (s_clips.TryGetValue(name, out AudioClip clip))
            return clip;
        clip = Resources.Load<AudioClip>("Music/bgm_" + name);
        if (clip == null)
            LogPrinter.Log($"[UIMusic] 아직 없는 곡: Resources/Music/bgm_{name} — 지금 곡만 끈다");
        s_clips[name] = clip;
        return clip;
    }

    private static Player EnsurePlayer()
    {
        if (s_player == null)
        {
            var go = new GameObject("@UIMusic");
            Object.DontDestroyOnLoad(go);
            s_player = go.AddComponent<Player>();
        }
        return s_player;
    }

    /// <summary>AudioSource 두 개를 번갈아 쓰며 크로스페이드 + 테마용 하나</summary>
    private sealed class Player : MonoBehaviour
    {
        private AudioSource _a, _b;   // _a = 지금 곡, _b = 사라지는 곡
        private float _fade = DEFAULT_FADE;
        private float _t = 1f;        // 0 → 1 크로스페이드 진행

        private AudioSource _theme;
        private float _themeT;        // 0 = 테마 없음, 1 = 테마 다 켜짐 (브금은 그만큼 작아짐)
        private float _themeFade = THEME_FADE_IN;
        private int _themeDir;        // +1 켜는 중, -1 끄는 중, 0 그대로

        private void Awake()
        {
            _a = CreateSource();
            _b = CreateSource();
            _theme = CreateSource();
            SoundSettings.Changed += ApplyVolume;
        }

        private void OnDestroy()
        {
            SoundSettings.Changed -= ApplyVolume;
        }

        private AudioSource CreateSource()
        {
            AudioSource s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = true;
            s.spatialBlend = 0f;
            s.ignoreListenerPause = true;
            s.volume = 0f;
            return s;
        }

        public void CrossFade(AudioClip clip, float fade)
        {
            // 지금 곡을 "사라지는 곡" 자리로
            (_a, _b) = (_b, _a);
            _a.Stop();
            _a.clip = clip;
            _a.volume = 0f;
            if (clip != null)
                _a.Play();

            _fade = Mathf.Max(0.01f, fade);
            _t = 0f;
            ApplyVolume();
        }

        public void StartTheme(AudioClip clip, float delay)
        {
            _theme.Stop();
            _theme.clip = clip;
            _theme.PlayScheduled(AudioSettings.dspTime + Mathf.Max(0f, delay));
            _themeFade = THEME_FADE_IN;
            _themeDir = 1;
            ApplyVolume();
        }

        public void StopTheme(float fade)
        {
            _themeFade = Mathf.Max(0.01f, fade);
            _themeDir = -1;
        }

        private void Update()
        {
            bool changed = false;
            if (_t < 1f)
            {
                _t = Mathf.Min(1f, _t + Time.unscaledDeltaTime / _fade);
                changed = true;
                if (_t >= 1f)
                {
                    _b.Stop();
                    _b.clip = null;
                }
            }
            if (_themeDir != 0)
            {
                _themeT = Mathf.Clamp01(_themeT + _themeDir * Time.unscaledDeltaTime / _themeFade);
                changed = true;
                if (_themeDir < 0 && _themeT <= 0f)
                {
                    _theme.Stop();
                    _theme.clip = null;
                    _themeDir = 0;
                }
                else if (_themeDir > 0 && _themeT >= 1f)
                {
                    _themeDir = 0;
                }
            }
            if (changed)
                ApplyVolume();
        }

        private void ApplyVolume()
        {
            float target = BASE_VOLUME * SoundSettings.Bgm01;
            float duck = Mathf.Lerp(1f, THEME_DUCK, _themeT);
            if (_a != null) _a.volume = target * _t * duck;
            if (_b != null) _b.volume = target * (1f - _t) * duck;
            if (_theme != null) _theme.volume = THEME_VOLUME * SoundSettings.Bgm01 * _themeT;
        }
    }
}
