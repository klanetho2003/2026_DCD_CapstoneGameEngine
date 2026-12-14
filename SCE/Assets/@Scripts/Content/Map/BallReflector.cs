using UnityEngine;

/// <summary>맵 프리팹에 배치하는 고정 반사용 박스. 공이 이 칸에 들어가기 전에 꺾인다.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(SpriteRenderer))]
public sealed class BallReflector : MonoBehaviour
{
}
