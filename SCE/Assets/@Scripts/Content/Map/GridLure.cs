using System;
using UnityEngine;

/// <summary>
/// 유인 객체의 활성 상태와 그림, 몬스터가 따라갈 거리 지도. 상호작용 보유자(유인 NPC)에 붙인다 — 짝 버튼의 Set(유인 켜기)이 Activate를, 자기 Set(유인 끄기)이 Deactivate를 부른다.
/// 켜지는 순간 있던 모든 몬스터가 이 칸으로 한 칸씩 걸어오고 (MonsterLureFollower), 꺼지면 이 객체로 오던 몬스터는 모두 원래 행동 트리로 돌아간다.
/// 켤 때 사라짐 시간을 받았으면 그만큼 (라운드 시간) 뒤 저절로 꺼진다 — 적이 도착해 끈 것과 같은 소멸 연출이다. 라운드가 바뀌면 꺼진 상태로 돌아간다.
/// 그림(SpriteRenderer)과 등장 · 소멸 연출(BoxAppearFx)은 자식 Visual에 둔다 — 연출이 그림만 움직여 칸 계산 · 충돌체는 흔들리지 않는다.
/// </summary>
[DisallowMultipleComponent]
public sealed class GridLure : MonoBehaviour
{
    /// <summary>활성 상태 그림이다. 비어 있으면 SpriteRenderer의 처음 그림을 유지한다.</summary>
    [SerializeField, Tooltip("활성 상태 그림. 비우면 SpriteRenderer의 처음 그림을 유지")]
    private Sprite _activeSprite;

    /// <summary>칸 계산과 라운드 알림을 받는 맵이며 비활성화 중 전역 매니저를 다시 만들지 않도록 보관한다.</summary>
    private MapManager _map;
    /// <summary>몬스터 목록을 제공하며 비활성화 중 전역 매니저를 다시 만들지 않도록 보관한다.</summary>
    private ObjectManager _objects;
    /// <summary>상태 그림을 보여 주는 렌더러다 (자기 또는 자식 Visual).</summary>
    private SpriteRenderer _renderer;
    /// <summary>켜질 때 등장 · 적이 도착한 뒤 소멸을 맡는 선택 연출이며 없을 수 있다.</summary>
    private BoxAppearFx _fx;
    /// <summary>비활성 상태에 보여 줄 저작 그림이다.</summary>
    private Sprite _inactiveSprite;
    /// <summary>라운드 알림 구독 · 해제에 같은 인스턴스를 쓰도록 1회 만든 처리기다.</summary>
    private Action _onRoundChanged;
    /// <summary>이 객체의 칸까지 몬스터가 따라갈 거리 지도다.</summary>
    private readonly TileDistanceField _field = new TileDistanceField();
    /// <summary>사라질 시각을 재는 라운드 시계이며 비활성화 중 전역 매니저를 다시 만들지 않도록 보관한다.</summary>
    private StageManager _stage;
    /// <summary>저절로 꺼질 라운드 시각(초)이며 저절로 꺼지지 않으면 음수다.</summary>
    private float _despawnAt = -1f;

    /// <summary>켜져 있는 유인 객체 수다. 하나라도 켜져 있는 동안 츄르 테마를 반복한다.</summary>
    private static int s_activeCount;
    /// <summary>등장 효과음이 거의 끝날 즈음 테마를 시작한다 (등장 소리 1.2초).</summary>
    private const float ThemeDelay = 1.0f;

    /// <summary>플레이 모드를 다시 시작할 때(도메인 리로드 없음 포함) 켜진 수를 0으로 돌린다.</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_activeCount = 0;
    }

    /// <summary>몬스터를 끌어당기는 중인지 나타낸다.</summary>
    public bool IsActive { get; private set; }
    /// <summary>마지막으로 켜질 때 계산한 이 객체의 칸이다.</summary>
    public Vector2Int Cell => _field.Goal;

    /// <summary>컴포넌트와 저작 그림을 한 번 캐시한다.</summary>
    private void Awake()
    {
        _renderer = GetComponentInChildren<SpriteRenderer>(true);
        if (_renderer == null)
        {
            LogPrinter.LogError($"[GridLure] '{name}' — SpriteRenderer 없음 (자기 또는 자식 Visual에 필요)");
            enabled = false;
            return;
        }
        _fx = GetComponentInChildren<BoxAppearFx>(true);
        _inactiveSprite = _renderer.sprite;
        _onRoundChanged = ResetToInactive;
    }

    /// <summary>스폰(풀에서 꺼냄 포함)될 때 꺼진 상태로 시작하고 라운드 전환을 구독한다.</summary>
    private void OnEnable()
    {
        _map = Managers.Map;
        _objects = Managers.Object;
        _stage = Managers.Stage;
        _map.RoundChanged += _onRoundChanged;
        IsActive = false;
        _despawnAt = -1f;
        ResetVisual();
    }

    /// <summary>켜진 뒤 정한 시간 (라운드 시간)이 지나면 저절로 끈다. 기다리는 사라짐이 없으면 비교 한 번으로 끝난다.</summary>
    private void Update()
    {
        if (_despawnAt < 0f || _stage == null || _stage.RoundElapsedSeconds < _despawnAt)
            return;
        _despawnAt = -1f;
        LogPrinter.Log($"[유인] {name} 시간이 다 되어 사라짐");
        Deactivate();
    }

    /// <summary>디스폰 시 따라오던 몬스터를 놓아주고 연출 없이 꺼진 모습으로 돌린 뒤 구독을 해제한다. 보관한 매니저만 쓴다.</summary>
    private void OnDisable()
    {
        ResetToInactive();
        if (_map != null)
            _map.RoundChanged -= _onRoundChanged;
    }

    /// <summary>켠다 — 지금 있는 모든 몬스터가 이 칸으로 오기 시작한다. 이미 켜졌으면 아무 일도 없다 (사라질 시각도 그대로). O(몬스터 수)</summary>
    /// <param name="despawnSeconds">0보다 크면 지금부터 그만큼 (라운드 시간) 뒤 저절로 꺼진다. 0이면 적이 도착하거나 라운드가 바뀔 때까지 켜져 있다.</param>
    public void Activate(float despawnSeconds = 0f)
    {
        if (IsActive || _map == null || !_map.IsLoaded)
            return;
        _field.SetGoal(_map.WorldToCell(transform.position));
        if (!_field.TryGetDistance(_map, Cell, out _))
            LogPrinter.LogWarning($"[GridLure] '{name}' — 유인 칸 {Cell}에 갈 수 없어 몬스터가 오지 않음 (벽 · 박스 · 라운드 영역 확인)");
        IsActive = true;
        _despawnAt = despawnSeconds > 0f && _stage != null ? _stage.RoundElapsedSeconds + despawnSeconds : -1f;
        ApplySprite();
        // 그림: 문양 → 박스로 바꾼 뒤 아래 변을 고정한 채 솟아오르는 등장 연출
        if (_fx != null)
            _fx.PlayAppear();
        // 소리: 박스 등장 → (처음 켜진 박스면) 적이 오는 동안 츄르 테마 반복
        UISound.Play(Sfx.ChuruActivate);
        if (s_activeCount++ == 0)
            UIMusic.PlayTheme(Bgm.ChuruLure, ThemeDelay);
        // monster는 켜지는 순간 존재하는 몬스터이며 실제 이동은 각자의 다음 갱신에서 시작한다.
        foreach (MonsterBase monster in _objects.Monsters)
        {
            if (monster != null)
                monster.Lure.Follow(this);
        }
    }

    /// <summary>
    /// 끈다 (적이 유인 칸에 도착하거나 사라질 시각이 됨) — 이 객체로 오던 몬스터는 모두 원래 행동 트리로 돌아간다. 이미 꺼졌으면 아무 일도 없다. O(몬스터 수)
    /// 박스는 소멸 지연(BoxAppearFx의 최솟값~최댓값) 뒤 사라지고, 라운드가 바뀌거나 다시 켜질 때까지 숨겨진다.
    /// </summary>
    public void Deactivate()
    {
        if (!TurnOff())
            return;
        if (_fx != null)
            _fx.PlayVanishAfter(_fx.RandomVanishDelay);
        else
            ApplySprite();
    }

    /// <summary>라운드 전환 · 디스폰 때 연출 없이 바로 꺼진 모습(문양)으로 돌린다. 이미 꺼졌어도 기다리던 소멸은 정리한다.</summary>
    private void ResetToInactive()
    {
        TurnOff();
        ResetVisual();
    }

    /// <summary>켜진 상태를 끄고 기다리던 사라짐 · 테마 · 따라오던 몬스터를 정리한다. 이미 꺼져 있었으면 거짓이다. O(몬스터 수)</summary>
    private bool TurnOff()
    {
        _despawnAt = -1f;
        if (!IsActive)
            return false;
        IsActive = false;
        // 마지막 박스가 꺼지면 테마를 짧게 줄이며 끈다 (적이 밟은 소리는 DeactivateLure 효과가 낸다)
        s_activeCount = Mathf.Max(0, s_activeCount - 1);
        if (s_activeCount == 0)
            UIMusic.StopTheme();
        if (_objects == null)
            return true;
        // monster는 이 객체를 따라오던 몬스터일 수 있으며 다른 유인을 따라가는 몬스터는 그대로 둔다.
        foreach (MonsterBase monster in _objects.Monsters)
        {
            if (monster != null)
                monster.Lure.Release(this);
        }
        return true;
    }

    /// <summary>칸에서 이 객체까지의 걸음 수를 읽는다. 닿을 수 없으면 거짓이다.</summary>
    /// <param name="cell">몬스터가 선점한 현재 칸이다.</param>
    /// <param name="distance">이 객체까지의 걸음 수다.</param>
    public bool TryGetDistance(Vector2Int cell, out int distance)
    {
        return _field.TryGetDistance(_map, cell, out distance);
    }

    /// <summary>이 객체에 한 걸음 더 가까운 이웃 가운데 지금 들어갈 수 있는 칸의 방향을 고른다.</summary>
    /// <param name="cell">몬스터가 선점한 현재 칸이다.</param>
    /// <param name="canEnter">다른 캐릭터의 선점까지 확인할 몬스터의 통행 조회다.</param>
    /// <param name="direction">고른 방향이며 실패하면 0이다.</param>
    public bool TryGetStep(Vector2Int cell, Func<Vector2Int, bool> canEnter, out Vector2Int direction)
    {
        return _field.TryGetStep(_map, cell, canEnter, out direction);
    }

    /// <summary>진행 중인 등장 · 소멸 연출을 멈추고 지금 상태의 그림을 원래 모양으로 보인다.</summary>
    private void ResetVisual()
    {
        if (_fx != null)
            _fx.ResetVisual(true);
        ApplySprite();
    }

    /// <summary>활성 상태에 맞는 그림을 적용한다.</summary>
    private void ApplySprite()
    {
        _renderer.sprite = IsActive && _activeSprite != null ? _activeSprite : _inactiveSprite;
    }
}
