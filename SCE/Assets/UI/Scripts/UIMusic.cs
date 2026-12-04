using System.Collections.Generic;
using UnityEngine;

/// <summary>배경음악 이름 (Assets/UI/Resources/Music/bgm_&lt;이름&gt;.mp3)</summary>
public static class Bgm
{
    public const string Title = "title";
    public const string PlanetSelect = "planet_select";
    public const string InGame = "ingame";
}

/// <summary>
/// 배경음악 재생. UIMusic.Play(Bgm.Title) 한 줄.
/// - 반복 재생, 화면이 바뀌면 크로스페이드 (이전 곡 줄이고 새 곡 키움)
/// - 이미 그 곡이 나오고 있으면 처음부터 다시 틀지 않는다
/// - 파일이 없는 곡이면 지금 곡만 서서히 끈다 (나중에 파일만 넣으면 바로 나옴)
/// - 음량 = 설정창 "배경음" (SoundSettings.Bgm), 바꾸면 바로 반영
/// - timeScale 0 (일시정지) 에도 계속 나온다
/// </summary>
public static class UIMusic
{
    private const float BASE_VOLUME = 0.6f;   // 효과음보다 뒤에 깔리게
    private const float DEFAULT_FADE = 1.0f;

    private static readonly Dictionary<string, AudioClip> s_clips = new Dictionary<string, AudioClip>();
    private static Player s_player;

    /// <summary>지금 틀고 있는 (또는 틀려고 한) 곡 이름</summary>
    public static string Current { get; private set; }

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

    /// <summary>AudioSource 두 개를 번갈아 쓰며 크로스페이드</summary>
    private sealed class Player : MonoBehaviour
    {
        private AudioSource _a, _b;   // _a = 지금 곡, _b = 사라지는 곡
        private float _fade = DEFAULT_FADE;
        private float _t = 1f;        // 0 → 1 크로스페이드 진행

        private void Awake()
        {
            _a = CreateSource();
            _b = CreateSource();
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

        private void Update()
        {
            if (_t >= 1f)
                return;
            _t = Mathf.Min(1f, _t + Time.unscaledDeltaTime / _fade);
            ApplyVolume();
            if (_t >= 1f)
            {
                _b.Stop();
                _b.clip = null;
            }
        }

        private void ApplyVolume()
        {
            float target = BASE_VOLUME * SoundSettings.Bgm01;
            if (_a != null) _a.volume = target * _t;
            if (_b != null) _b.volume = target * (1f - _t);
        }
    }
}
