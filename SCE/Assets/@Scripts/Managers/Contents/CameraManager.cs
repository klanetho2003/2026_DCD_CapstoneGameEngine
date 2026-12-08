using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// Scene의 CinemachineCamera에서 스스로 등록
/// </summary>
public class CameraManager
{
    public Camera MainCamera { get { return Camera.main; } }
    private CinemachineCamera _followCamera = null;
    public CinemachineCamera FollowCamera
    {
        get { return _followCamera; }
        private set { _followCamera = value; }
    
    }
    private CinemachineImpulseSource _impulseSource;
    private bool _impulseTimeScaleSet;

    /// <summary>화면 크기 덮어쓰기 — 켠 주체(token)마다 하나이며 가장 나중 값을 쓴다. 비어 있으면 카메라의 원래 크기를 쓴다.</summary>
    private readonly OverrideStack<float> _orthographicSizes = new(4);

    /// <summary>등록된 카메라의 원래(씬에 저장된) 화면 크기다. 해제할 때 카메라에 되돌려 둔다.</summary>
    private float _defaultOrthographicSize;

    public void Register(CinemachineCamera cam)
    {
        if (_followCamera != cam)
        {
            if (_followCamera != null)
                SetLensOrthographicSize(_followCamera, _defaultOrthographicSize); // 바뀌는 앞 카메라는 원래 크기로 돌려 둔다
            _followCamera = cam;
            _defaultOrthographicSize = cam.Lens.OrthographicSize; // 해제할 때 되돌려 두므로 늘 씬에 저장된 값이다
        }
        ApplyOrthographicSize(); // 카메라가 등록되기 전에 켜진 덮어쓰기도 바로 적용한다
        Util.GetOrAddComponent<CinemachineAreaConfiner>(cam.gameObject); // 라운드 영역 경계 — 코드가 붙인다

        _impulseSource = cam.GetComponent<CinemachineImpulseSource>();

        // 히트스톱(timeScale=0) 중에도 셰이크가 감쇠하도록
        if (_impulseTimeScaleSet == false)
        {
            CinemachineImpulseManager.Instance.IgnoreTimeScale = true;
            _impulseTimeScaleSet = true;
        }
    }

    public void Unregister(CinemachineCamera cam)
    {
        if (FollowCamera != cam)
            return;

        SetLensOrthographicSize(cam, _defaultOrthographicSize); // 다시 등록될 때 원래 크기를 읽도록 되돌린다
        FollowCamera = null;
    }

    /// <summary>
    /// token이 끌 때까지 화면 크기(Orthographic Size)를 덮어쓴다. 같은 token이 다시 켜면 값을 바꾸고 가장 나중으로 옮긴다.
    /// 여러 개가 켜져 있으면 가장 나중에 켠 값을 쓴다. 덮어쓰기가 4개를 넘을 때만 목록이 늘어난다.
    /// </summary>
    /// <param name="token">켜고 끄는 주체다 (같은 참조로 PopOrthographicSize를 부른다).</param>
    /// <param name="size">쓸 Orthographic Size (화면 세로의 절반, 월드 단위)다.</param>
    public void PushOrthographicSize(object token, float size)
    {
        _orthographicSizes.Push(token, size);
        ApplyOrthographicSize();
    }

    /// <summary>token이 켠 화면 크기를 끈다 — 남은 것 중 가장 나중 값, 없으면 카메라의 원래 크기로 돌아간다. 켠 적이 없으면 아무 일도 하지 않는다.</summary>
    /// <param name="token">PushOrthographicSize에 넘긴 주체다.</param>
    public void PopOrthographicSize(object token)
    {
        if (_orthographicSizes.Remove(token))
            ApplyOrthographicSize();
    }

    /// <summary>가장 나중 덮어쓰기, 없으면 원래 크기를 등록된 카메라에 쓴다. 카메라가 없으면 등록될 때 쓴다.</summary>
    private void ApplyOrthographicSize()
    {
        if (_followCamera == null)
            return;

        SetLensOrthographicSize(_followCamera, _orthographicSizes.TryPeek(out float size) ? size : _defaultOrthographicSize);
    }

    /// <summary>렌즈의 화면 크기만 바꾼다. 이미 같은 값이면 손대지 않는다.</summary>
    private static void SetLensOrthographicSize(CinemachineCamera cam, float size)
    {
        LensSettings lens = cam.Lens;
        if (lens.OrthographicSize == size)
            return;

        lens.OrthographicSize = size;
        cam.Lens = lens;
    }

    /// <summary>Player 스폰/리스폰 시 호출 — 풀 재사용으로 Transform이 바뀌어도 재주입으로 해결.</summary>
    public void SetFollowTarget(Transform target)
    {
        if (FollowCamera == null)
        {
            LogPrinter.Log("[CameraManager] CinemachineCamera 미등록 — Scene 구성 확인");
            return;
        }

        FollowCamera.Target.TrackingTarget = target;
    }

    /// <summary>
    /// 타격 셰이크 — worldPos에서 direction 방향으로 strength 크기의 충격.
    /// direction이 zero면 아래 방향 기본 충격
    /// </summary>
    public void Shake(float strength, Vector3 worldPos, Vector3 direction)
    {
        if (_impulseSource == null || strength <= 0f) return;

        Vector3 velocity = direction.sqrMagnitude > 0.0001f
            ? direction.normalized * strength
            : Vector3.down * strength;

        _impulseSource.GenerateImpulseAt(worldPos, velocity);
    }
}