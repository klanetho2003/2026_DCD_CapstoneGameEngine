using UnityEngine;

/// <summary>
/// 눈덩이 패턴 (PatternSnowball)으로 구르는 동안의 몬스터 그림 — 구르는 방향 (MonsterTileStepper.Facing)의 프레임을 구른 거리(칸)만큼 넘겨 눈덩이 표시에 넣는다.
/// 눈덩이 표시가 켜지고 꺼질 때 MonsterPatternPresentation이 Play · Stop을 부른다. 그 방향의 프레임이 비어 있으면 원래 눈덩이 그림을 쓴다.
/// 방향마다의 프레임과 한 칸에 넘기는 프레임 수는 프리팹의 인스펙터에서 바꿀 수 있다.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonsterRollAnimation : MonoBehaviour
{
    [SerializeField, Tooltip("구르는 방향마다 차례로 넘길 프레임과 한 칸에 넘기는 프레임 수. 방향의 프레임이 비어 있으면 원래 눈덩이 그림")]
    private DirectionalSpriteFrames _frames = new DirectionalSpriteFrames(3.4f);

    /// <summary>구르는 그림을 넣는 눈덩이 표시이며 구르지 않으면 null이다.</summary>
    private SpriteRenderer _target;
    /// <summary>눈덩이 표시의 원래 그림 — 멈출 때 되돌린다.</summary>
    private Sprite _original;
    /// <summary>구르는 방향을 읽는 몬스터의 칸 이동기다.</summary>
    private MonsterTileStepper _stepper;
    /// <summary>칸 한 변의 월드 길이다.</summary>
    private float _cellSize = 1f;
    /// <summary>지난 프레임의 위치다.</summary>
    private Vector3 _lastPosition;
    /// <summary>Play한 뒤 구른 거리(칸)다.</summary>
    private float _cellsRolled;

    /// <summary>target에 구르는 그림을 넣기 시작한다 — 구른 거리를 0부터 세고 지금 방향의 첫 프레임을 바로 넣는다.</summary>
    /// <param name="target">구르는 동안 보일 눈덩이 표시다.</param>
    /// <param name="stepper">구르는 방향 (Facing)을 읽을 몬스터의 칸 이동기다.</param>
    /// <param name="cellSize">칸 한 변의 월드 길이이며 0 이하이면 1로 본다.</param>
    public void Play(SpriteRenderer target, MonsterTileStepper stepper, float cellSize)
    {
        Stop();
        if (target == null || stepper == null)
            return;
        _target = target;
        _original = target.sprite;
        _stepper = stepper;
        _cellSize = cellSize > 0f ? cellSize : 1f;
        _lastPosition = transform.position;
        _cellsRolled = 0f;
        Apply();
    }

    /// <summary>구르는 그림을 멈추고 눈덩이 표시에 원래 그림을 되돌린다.</summary>
    public void Stop()
    {
        if (_target != null)
            _target.sprite = _original;
        _target = null;
        _original = null;
        _stepper = null;
    }

    /// <summary>꺼지면 (풀로 돌아가면) 구르는 그림을 멈춘다.</summary>
    private void OnDisable()
    {
        Stop();
    }

    /// <summary>행동 트리가 이번 프레임의 한 칸을 정한 뒤 (모든 Update 뒤) 이번 프레임에 간 거리를 더하고 구르는 방향의 프레임을 넣는다. O(1)</summary>
    private void LateUpdate()
    {
        if (_target == null)
            return;
        Vector3 position = transform.position;
        _cellsRolled += Vector3.Distance(position, _lastPosition) / _cellSize;
        _lastPosition = position;
        Apply();
    }

    /// <summary>구르는 방향의 지금 프레임을 눈덩이 표시에 넣는다 — 그 방향의 프레임이 없으면 원래 그림이다. 그림이 바뀔 때만 넣는다.</summary>
    private void Apply()
    {
        // frame은 구르는 방향의 지금 프레임이다.
        Sprite frame = _frames.Pick(_stepper.Facing, _cellsRolled);
        Sprite sprite = frame != null ? frame : _original;
        if (_target.sprite != sprite)
            _target.sprite = sprite;
    }
}
