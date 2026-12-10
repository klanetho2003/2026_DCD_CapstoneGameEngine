using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.Utilities;


#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// 네 방향 키를 상하좌우 한 방향으로 합성한다 — 같은 축의 반대 방향을 함께 누르면 그 축은 상쇄되고, 가로 · 세로 키를 함께 누르면 나중에 누른 키의 방향만 쓴다 (대각선은 내지 않는다).
/// 나중에 누른 키를 떼면 아직 누르고 있는 키의 방향으로 돌아간다. 키마다 눌린 차례를 이 합성기 인스턴스에 기록한다.
/// </summary>
#if UNITY_EDITOR
[InitializeOnLoad] // 에디터 로드 시 자동 실행 보장
#endif
[DisplayStringFormat("{up}/{left}/{down}/{right}")]
public class SOCDVector2Composite : InputBindingComposite<Vector2>
{
    /// <summary>위쪽 방향 버튼에 연결된 입력 바인딩 번호다.</summary>
    [InputControl(layout = "Button")] public int up = 0;
    /// <summary>아래쪽 방향 버튼에 연결된 입력 바인딩 번호다.</summary>
    [InputControl(layout = "Button")] public int down = 0;
    /// <summary>왼쪽 방향 버튼에 연결된 입력 바인딩 번호다.</summary>
    [InputControl(layout = "Button")] public int left = 0;
    /// <summary>오른쪽 방향 버튼에 연결된 입력 바인딩 번호다.</summary>
    [InputControl(layout = "Button")] public int right = 0;

    /// <summary>위쪽 버튼이 눌린 차례다 — 떼어져 있으면 0이고 클수록 나중에 눌렸다.</summary>
    private int _upOrder;
    /// <summary>아래쪽 버튼이 눌린 차례다 — 떼어져 있으면 0이고 클수록 나중에 눌렸다.</summary>
    private int _downOrder;
    /// <summary>왼쪽 버튼이 눌린 차례다 — 떼어져 있으면 0이고 클수록 나중에 눌렸다.</summary>
    private int _leftOrder;
    /// <summary>오른쪽 버튼이 눌린 차례다 — 떼어져 있으면 0이고 클수록 나중에 눌렸다.</summary>
    private int _rightOrder;
    /// <summary>마지막으로 매긴 눌린 차례다 — 모든 버튼을 떼면 0으로 돌아간다.</summary>
    private int _pressCount;

    /// <summary>기존 입력 에셋이 사용하는 두 이름으로 방향 합성기를 등록한다.</summary>
    static SOCDVector2Composite()
    {
        // 에러를 뿜고 있는 'SOCD' 이름과, 띄어쓰기 없는 안전한 이름을 모두 등록
        InputSystem.RegisterBindingComposite<SOCDVector2Composite>("SOCD");
        InputSystem.RegisterBindingComposite<SOCDVector2Composite>("SOCDVector2");
    }

    /// <summary>런타임 시작 시 정적 생성자를 실행하여 방향 합성기의 등록을 보장한다.</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Init() { }

    /// <summary>
    /// 버튼마다 눌린 차례를 갱신하고 상하좌우 한 방향 또는 0을 반환한다 — 같은 축의 두 버튼을 함께 누르면 그 축은 0이 되고,
    /// 두 축이 모두 남으면 나중에 눌린 버튼의 축만 남긴다. 한 입력 이벤트에서 함께 눌린 버튼은 위 · 아래 · 왼쪽 · 오른쪽 차례로 매긴다.
    /// </summary>
    /// <param name="context">각 방향 버튼의 현재 입력 상태를 읽을 문맥이다.</param>
    public override Vector2 ReadValue(ref InputBindingCompositeContext context)
    {
        _upOrder = TrackPress(context.ReadValueAsButton(up), _upOrder);
        _downOrder = TrackPress(context.ReadValueAsButton(down), _downOrder);
        _leftOrder = TrackPress(context.ReadValueAsButton(left), _leftOrder);
        _rightOrder = TrackPress(context.ReadValueAsButton(right), _rightOrder);
        if (_upOrder == 0 && _downOrder == 0 && _leftOrder == 0 && _rightOrder == 0)
            _pressCount = 0;

        // 좌우 축의 방향이며 두 버튼을 함께 누르면 0이 된다.
        int x = AxisSign(_rightOrder, _leftOrder);
        // 상하 축의 방향이며 두 버튼을 함께 누르면 0이 된다.
        int y = AxisSign(_upOrder, _downOrder);
        if (x != 0 && y != 0)
        {
            // 두 축이 모두 남으면 나중에 눌린 버튼의 축만 남긴다.
            int xOrder = x > 0 ? _rightOrder : _leftOrder;
            int yOrder = y > 0 ? _upOrder : _downOrder;
            if (xOrder > yOrder)
                y = 0;
            else
                x = 0;
        }
        return new Vector2(x, y);
    }

    /// <summary>합성한 방향의 입력 세기를 반환한다 — 한 방향이라도 누르고 있으면 1, 아무것도 누르지 않았거나 반대 방향끼리 상쇄되면 0이다. 같은 이동 동작에 묶인 게임패드 · 조이스틱 입력과 세기를 견줄 때 쓴다.</summary>
    /// <param name="context">각 방향 버튼의 현재 입력 상태를 읽을 문맥이다.</param>
    public override float EvaluateMagnitude(ref InputBindingCompositeContext context)
    {
        return ReadValue(ref context).magnitude;
    }

    /// <summary>버튼 하나의 눌린 차례를 갱신한다 — 떼어져 있으면 0, 이번에 새로 눌렸으면 다음 차례, 계속 눌려 있으면 그대로다.</summary>
    /// <param name="isPressed">버튼이 지금 눌려 있는지 나타낸다.</param>
    /// <param name="order">지금까지 기록한 그 버튼의 눌린 차례다.</param>
    private int TrackPress(bool isPressed, int order)
    {
        if (!isPressed)
            return 0;
        return order != 0 ? order : ++_pressCount;
    }

    /// <summary>한 축의 방향을 반환한다 — 양쪽 버튼이 함께 눌렸거나 둘 다 떼어져 있으면 0, 아니면 눌린 쪽 (양 1 · 음 -1)이다.</summary>
    /// <param name="positiveOrder">양의 방향 (오른쪽 · 위쪽) 버튼의 눌린 차례다.</param>
    /// <param name="negativeOrder">음의 방향 (왼쪽 · 아래쪽) 버튼의 눌린 차례다.</param>
    private static int AxisSign(int positiveOrder, int negativeOrder)
    {
        if (positiveOrder != 0 && negativeOrder != 0)
            return 0;
        if (positiveOrder != 0)
            return 1;
        return negativeOrder != 0 ? -1 : 0;
    }
}
