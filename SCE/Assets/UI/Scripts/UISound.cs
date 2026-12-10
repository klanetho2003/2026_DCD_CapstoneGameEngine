using System.Collections.Generic;
using UnityEngine;

/// <summary>효과음 이름 (Assets/UI/Resources/Sounds/sfx_&lt;이름&gt;.mp3)</summary>
public static class Sfx
{
    public const string UiHover = "ui_hover";
    public const string UiSelect = "ui_select";
    public const string UiBack = "ui_back";
    public const string Locked = "locked";
    public const string PauseOpen = "pause_open";
    public const string Land = "land";
    public const string StageIntro = "stage_intro";
    public const string CountTick = "count_tick";
    public const string CountGo = "count_go";
    public const string TileCapture = "tile_capture";
    public const string BoxPush = "box_push2";      // 프로토타입 08 (예전 소리는 sfx_box_push.mp3 로 남아 있음)
    public const string TimeWarning = "time_warning";
    public const string ClearJingle = "clear_jingle";
    public const string Died = "died";
    public const string Launch = "launch";
    public const string Crack1 = "crack_1";         // 부서지는 발판 처음 밟음 (작은 금)
    public const string Crack2 = "crack_2";         // 두 번째 밟음 (금이 커짐)
    public const string CrackBreak = "crack_break"; // 부서져 사라짐
    public const string ChuruActivate = "churu_activate"; // 츄르 버튼 밟음 → 박스 등장
    public const string ChuruReach = "churu_reach";       // 적이 츄르 박스를 밟음

    // ── 프로토타입(SocoIt v22) 소리 ──
    public const string Hit = "hit";                       // 02 슬라임 돌진이 벽에 부딪혀 기절
    public const string GimmickSpawn = "gimmick_spawn";    // 04 기믹(이속 아이템) 등장
    public const string GimmickTake = "gimmick_take";      // 05 기믹(이속 아이템) 줍기
    public const string SpeedBlock = "speed_block";        // 06 가속 중 막혀 속도가 처음으로
    public const string SpeedMax = "speed_max";            // 07 가속이 최고 속도에 닿음
    public const string DashWarn = "dash_warn";            // 09 돌진 · 눈덩이 예고 시작
    public const string DashGo = "dash_go";                // 10 예고가 끝나고 출발
    public const string DashCrash = "dash_crash";          // 11 돌진이 박스에 막혀 기절 · 눈덩이가 막혀 기절
    public const string LeadPlayer = "lead_player";        // 12 3칸 이상 차이로 플레이어 우세로 바뀜
    public const string LeadMonster = "lead_monster";      // 12 3칸 이상 차이로 몬스터 우세로 바뀜
    public const string RoundWin = "round_win";            // 13 라운드 시간 끝, 플레이어 칸 > 몬스터 칸
    public const string RoundLose = "round_lose";          // 13 라운드 시간 끝, 그 외 (동점 포함)

    // 기믹 · 몬스터 효과음 (2026-12-10 고름 — 쓰는 곳 · 겹침 규칙은 SoundDraft/gimmick/사운드_사용처.md)
    public const string Stun = "stun";                     // 공 · 유성 · 폭탄에 맞아 기절 (몬스터 · 플레이어 공용, StunTracker 에서 냄)
    public const string MeteorWarn = "meteor_warn";        // 유성 떨어질 자리 예고
    public const string MeteorImpact = "meteor_impact";    // 유성 떨어짐 — 누가 맞으면 이것 대신 Stun 만
    public const string BallSpawn = "ball_spawn";          // 공이 생김
    public const string BallKick = "ball_kick";            // 공을 참 (굴러가기 시작)
    public const string PlayerMass = "player_mass";        // 플레이어가 털실을 먹어 여러 칸이 한꺼번에 내 땅이 됨
    public const string YarnEat = "yarn_eat";              // 몬스터가 털실을 먹음

    /// <summary>01 탈환 단계 수 (sfx_reclaim_01 ~ 15, 단계마다 반음씩 높아짐)</summary>
    public const int ReclaimSteps = 15;

    /// <summary>01 탈환 (step = 1 ~ 15)</summary>
    public static string Reclaim(int step) => "reclaim_" + Mathf.Clamp(step, 1, ReclaimSteps).ToString("00");
}

/// <summary>
/// 효과음 재생. 어디서나 UISound.Play(Sfx.UiSelect) 한 줄.
/// - 소리 파일: Resources/Sounds/sfx_&lt;이름&gt; (Addressables 와 무관하게 바로 불러온다)
/// - 씬이 바뀌어도 살아 있는 재생기 하나에 AudioSource 여러 개를 돌려 쓴다 (겹쳐 울려도 끊기지 않게)
/// - timeScale 0 (일시정지, 카운트다운) 에도 재생된다
/// - 전체 음량 Volume 은 나중에 설정창 효과음 칸에 연결한다
/// </summary>
public static class UISound
{
    /// <summary>효과음 전체 음량 (0~1) = 설정창 "효과음" 칸 (SoundSettings 에 저장)</summary>
    public static float Volume => SoundSettings.Sfx01;

    private const int SOURCE_COUNT = 8;
    private const float SAME_SOUND_GAP = 0.03f; // 같은 소리가 이 시간 안에 또 오면 무시 (호버 연타 등)

    // 소리마다 기본 크기 — 자주 나는 소리는 작게
    private static readonly Dictionary<string, float> s_baseVolume = new Dictionary<string, float>
    {
        { Sfx.UiHover, 0.35f }, { Sfx.UiSelect, 0.7f }, { Sfx.UiBack, 0.6f }, { Sfx.Locked, 0.7f },
        { Sfx.PauseOpen, 0.6f }, { Sfx.Land, 0.8f }, { Sfx.StageIntro, 0.7f }, { Sfx.CountTick, 0.7f },
        { Sfx.CountGo, 0.8f }, { Sfx.TileCapture, 0.45f }, { Sfx.TimeWarning, 0.6f },
        { Sfx.ClearJingle, 0.9f }, { Sfx.Died, 0.9f }, { Sfx.Launch, 0.8f },
        // 발판: 파일마다 크기가 달라서 같은 크기로 맞춘 값 × 단계별 음량(40% · 45% · 50%) — 밟을수록 커지고 부서질 때 가장 크다
        { Sfx.Crack1, 0.35f }, { Sfx.Crack2, 0.75f }, { Sfx.CrackBreak, 0.5f },
        { Sfx.ChuruActivate, 0.8f }, { Sfx.ChuruReach, 0.8f },
        // 프로토타입 소리: 파일끼리 크기 비율이 프로토타입과 같으니 모두 같은 값(PROTO_VOLUME)으로 둔다 — 한꺼번에 조절할 때는 이 값만
        { Sfx.BoxPush, PROTO_VOLUME }, { Sfx.Hit, PROTO_VOLUME }, { Sfx.GimmickSpawn, PROTO_VOLUME }, { Sfx.GimmickTake, PROTO_VOLUME },
        { Sfx.SpeedBlock, PROTO_VOLUME }, { Sfx.SpeedMax, PROTO_VOLUME }, { Sfx.DashWarn, PROTO_VOLUME }, { Sfx.DashGo, PROTO_VOLUME },
        { Sfx.DashCrash, PROTO_VOLUME }, { Sfx.LeadPlayer, PROTO_VOLUME }, { Sfx.LeadMonster, PROTO_VOLUME },
        { Sfx.RoundWin, PROTO_VOLUME }, { Sfx.RoundLose, PROTO_VOLUME },
        // 기믹 소리: 파일을 모두 같은 크기로 맞춰 두었으니 같은 값(GIMMICK_VOLUME)으로 둔다
        { Sfx.Stun, GIMMICK_VOLUME }, { Sfx.MeteorWarn, GIMMICK_VOLUME }, { Sfx.MeteorImpact, GIMMICK_VOLUME },
        { Sfx.BallSpawn, GIMMICK_VOLUME }, { Sfx.BallKick, GIMMICK_VOLUME },
        { Sfx.PlayerMass, GIMMICK_VOLUME }, { Sfx.YarnEat, GIMMICK_VOLUME },
    };

    /// <summary>기믹 소리 기본 크기. 파일은 모두 0.05초 구간 최대 -18dB 로 맞춰 둠 — 0.7 이면 프로토타입 기믹 소리(04 등장)보다 조금 큰 정도</summary>
    private const float GIMMICK_VOLUME = 0.7f;

    /// <summary>프로토타입 소리 기본 크기. 파일은 프로토타입보다 약 3.3배 크게 뽑혀 있다 (0.31 = 프로토타입과 같은 크기)</summary>
    private const float PROTO_VOLUME = 1f;

    static UISound()
    {
        for (int step = 1; step <= Sfx.ReclaimSteps; step++)
            s_baseVolume[Sfx.Reclaim(step)] = PROTO_VOLUME;
    }

    private static readonly Dictionary<string, AudioClip> s_clips = new Dictionary<string, AudioClip>();
    private static readonly Dictionary<string, float> s_lastPlayed = new Dictionary<string, float>();
    private static AudioSource[] s_sources;
    private static int s_next;

    /// <param name="pitchJitter">음 높이를 ±이 비율만큼 무작위로 (예: 0.08 = ±8%). 자주 나는 소리가 덜 반복적으로 들린다</param>
    public static void Play(string name, float pitchJitter = 0f, float volumeScale = 1f)
    {
        if (string.IsNullOrEmpty(name) || Volume <= 0f)
            return;

        float now = Time.unscaledTime;
        if (s_lastPlayed.TryGetValue(name, out float last) && now - last < SAME_SOUND_GAP)
            return;
        s_lastPlayed[name] = now;

        AudioClip clip = GetClip(name);
        if (clip == null)
            return;

        AudioSource source = NextSource();
        if (source == null)
            return;

        float baseVolume = s_baseVolume.TryGetValue(name, out float v) ? v : 0.7f;
        source.pitch = pitchJitter > 0f ? 1f + Random.Range(-pitchJitter, pitchJitter) : 1f;
        source.PlayOneShot(clip, baseVolume * volumeScale * Volume);
    }

    private static AudioClip GetClip(string name)
    {
        if (s_clips.TryGetValue(name, out AudioClip clip))
            return clip;

        clip = Resources.Load<AudioClip>("Sounds/sfx_" + name);
        if (clip == null)
            LogPrinter.LogWarning($"[UISound] 소리 없음: Resources/Sounds/sfx_{name}");
        s_clips[name] = clip; // 없어도 기록해서 매번 찾지 않는다
        return clip;
    }

    private static AudioSource NextSource()
    {
        if (s_sources == null || s_sources[0] == null)
        {
            var go = new GameObject("@UISound");
            Object.DontDestroyOnLoad(go);
            s_sources = new AudioSource[SOURCE_COUNT];
            for (int i = 0; i < SOURCE_COUNT; i++)
            {
                AudioSource s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f;   // 2D
                s.ignoreListenerPause = true;
                s_sources[i] = s;
            }
            s_next = 0;
        }

        AudioSource source = s_sources[s_next];
        s_next = (s_next + 1) % SOURCE_COUNT;
        return source;
    }
}
