using UnityEngine;

/// <summary>
/// 상하좌우 방향마다 차례로 넘길 그림 프레임 — 간 거리(칸)만큼 넘긴다 (한 칸에 FramesPerCell장, 끝까지 넘기면 처음으로).
/// 굴러가는 공 (BallView) · 눈덩이로 구르는 몬스터 (MonsterRollAnimation)가 인스펙터에서 방향별 프레임을 받는 데 쓴다.
/// </summary>
[System.Serializable]
public sealed class DirectionalSpriteFrames
{
    [SerializeField, Tooltip("오른쪽으로 갈 때 차례로 넘길 프레임")]
    private Sprite[] _right = System.Array.Empty<Sprite>();

    [SerializeField, Tooltip("왼쪽으로 갈 때 차례로 넘길 프레임")]
    private Sprite[] _left = System.Array.Empty<Sprite>();

    [SerializeField, Tooltip("위로 갈 때 차례로 넘길 프레임")]
    private Sprite[] _up = System.Array.Empty<Sprite>();

    [SerializeField, Tooltip("아래로 갈 때 차례로 넘길 프레임")]
    private Sprite[] _down = System.Array.Empty<Sprite>();

    [SerializeField, Min(0f), Tooltip("한 칸 갈 때 넘기는 프레임 수. 클수록 빨리 돈다. 0이면 첫 프레임만 보인다")]
    private float _framesPerCell = 1f;

    /// <summary>프레임이 빈 묶음이다 (인스펙터 · 직렬화가 쓴다).</summary>
    public DirectionalSpriteFrames()
    {
    }

    /// <summary>프레임이 빈 묶음을 한 칸에 넘기는 프레임 수와 함께 만든다.</summary>
    /// <param name="framesPerCell">한 칸 갈 때 넘기는 프레임 수다.</param>
    public DirectionalSpriteFrames(float framesPerCell)
    {
        _framesPerCell = framesPerCell;
    }

    /// <summary>
    /// direction 쪽 프레임 가운데 cells칸 간 때의 프레임 — 첫 프레임에서 시작해 한 칸에 FramesPerCell장씩 넘기고, 끝까지 넘기면 처음으로 돈다.
    /// 그 방향의 프레임이 없거나 방향이 없으면 (0, 0) null이다. O(1)
    /// </summary>
    /// <param name="direction">가는 상하좌우 방향이다.</param>
    /// <param name="cells">간 거리(칸)다.</param>
    public Sprite Pick(Vector2Int direction, float cells)
    {
        // frames는 direction 쪽 프레임이다.
        Sprite[] frames = direction.x > 0 ? _right
            : direction.x < 0 ? _left
            : direction.y > 0 ? _up
            : direction.y < 0 ? _down
            : null;
        if (frames == null || frames.Length == 0)
            return null;
        // step은 첫 프레임부터 넘긴 프레임 수다.
        float step = cells * _framesPerCell;
        int index = step > 0f && !float.IsInfinity(step) ? (int)(step % frames.Length) : 0;
        return frames[Mathf.Min(index, frames.Length - 1)];
    }
}
