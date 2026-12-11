using System.Collections.Generic;
using UnityEngine;
using static Define;

/// <summary>
/// 몬스터 전용 anim — 한 칸씩 움직이는 동안 Locomotion, 멈춰 있으면 Idle을 재생하고, 바라보는 방향 (MonsterTileStepper.Facing)을 Animator의 이동 · 시선 값과 좌우 뒤집기에 넣는다.
/// 칸 사이의 짧은 쉼 (행동 트리의 순찰 쿨다운 · 패턴 쉼)에 Idle로 깜빡이지 않게, 마지막으로 움직인 뒤 LOCOMOTION_HOLD_SECONDS 동안은 Locomotion을 유지한다.
/// 기절 · 스킬 · 강제 이동 중에는 덮어쓰지 않는다 — 기절 동안은 기절 애니메이션 (CreatureStunAnimation)이 재생하고 풀리면 되돌린다.
/// 프리팹에 애니메이션 컴포넌트가 없으면 MonsterBase.Init이 붙인다.
/// </summary>
public class MonsterAnim : BaseCreatureAnim
{
    /// <summary>
    /// 마지막으로 움직인 뒤에도 Locomotion을 유지하는 시간(초)이다 — 이보다 오래 멈춰 있어야 Idle로 바꾼다.
    /// 행동 트리의 칸 사이 쉼 (순찰 쿨다운 0.1초 · 패턴 쉼 0.2초)보다 길게 둔다.
    /// </summary>
    public const float LOCOMOTION_HOLD_SECONDS = 0.25f;

    public MonsterBase GetOwnerAsMonster => Owner as MonsterBase;

    public override Dictionary<int, int> AnimationHash => _animationHash;
    private readonly Dictionary<int, int> _animationHash = new Dictionary<int, int>()
    {
        { (int)EUserbleAnimState.Locomotion, s_hashLocomotion },
        { (int)EUserbleAnimState.Idle, s_hashIdle },
    };

    private static readonly int s_hashLocomotion = Animator.StringToHash("Locomotion");
    private static readonly int s_hashIdle = Animator.StringToHash("Idle");

    // 시선 방향
    private static readonly int s_hashLookX = Animator.StringToHash("LookX");
    private static readonly int s_hashLookY = Animator.StringToHash("LookY");

    // 이동 방향
    private static readonly int s_hashMoveX = Animator.StringToHash("MoveX");
    private static readonly int s_hashMoveY = Animator.StringToHash("MoveY");

    /// <summary>마지막으로 한 칸을 가고 있던 시각(초)이며 아직 움직이지 않았으면 음의 무한대다.</summary>
    private float _lastMovingTime = float.NegativeInfinity;
    /// <summary>Animator에 마지막으로 넣은 바라보는 방향이다.</summary>
    private Vector2Int _appliedFacing;
    /// <summary>이번 생애에 바라보는 방향을 Animator에 넣었는지다 — 다시 켜지면 Animator 값이 처음으로 돌아가므로 다시 넣는다.</summary>
    private bool _hasAppliedFacing;
    /// <summary>Idle · Locomotion 상태가 있는지 확인한 컨트롤러다.</summary>
    private RuntimeAnimatorController _checkedController;
    /// <summary>확인한 컨트롤러에 Idle · Locomotion 상태가 모두 있는지다.</summary>
    private bool _hasLocomotionStates;

    /// <summary>풀에서 다시 켜질 때 지난 생애의 이동 시각과 넣은 방향을 비운다.</summary>
    private void OnEnable()
    {
        _lastMovingTime = float.NegativeInfinity;
        _hasAppliedFacing = false;
    }

    /// <summary>행동 트리가 이번 프레임의 칸 이동을 정한 뒤 (모든 Update 뒤) 애니메이션 상태를 고른다.</summary>
    private void LateUpdate()
    {
        UpdateLocomotion();
    }

    /// <summary>
    /// 이동 여부로 Idle · Locomotion을 고르고 바라보는 방향을 Animator에 넣는다 — 한 칸을 가고 있거나 마지막으로 간 뒤 LOCOMOTION_HOLD_SECONDS가 지나지 않았으면 Locomotion이다.
    /// 지금 상태와 다를 때만 바꾼다. 기절 · 스킬 · 강제 이동 중이거나 컨트롤러에 두 상태가 없으면 아무것도 하지 않는다. O(1)
    /// </summary>
    public void UpdateLocomotion()
    {
        MonsterBase monster = GetOwnerAsMonster;
        if (monster == null || monster.Movement == null || monster.Stepper == null ||
            _animator == null || !_animator.isActiveAndEnabled || !HasLocomotionStates())
            return;
        // 특정 상태일 경우 Locomotion을 덮어쓰지 않음
        if (monster.HasTag(ECreatureTag.ForceMoving | ECreatureTag.UsingSkill | ECreatureTag.Stunned))
            return;

        bool moving = monster.Movement.IsMoving;
        if (moving)
            _lastMovingTime = Time.time;
        ApplyFacing(monster.Stepper.Facing);

        // state는 이번 프레임에 재생할 상태다.
        int state = moving || Time.time - _lastMovingTime < LOCOMOTION_HOLD_SECONDS ? s_hashLocomotion : s_hashIdle;
        if (_animator.GetCurrentAnimatorStateInfo(0).shortNameHash != state)
            PlayState(state);
    }

    /// <summary>바라보는 방향이 바뀌었으면 이동 · 시선 값과 좌우 뒤집기를 맞춘다 — 왼쪽 그림을 오른쪽에도 쓰므로 오른쪽을 볼 때 뒤집는다 (VillagerAnim과 같음).</summary>
    /// <param name="facing">바라보는 상하좌우 방향이다.</param>
    private void ApplyFacing(Vector2Int facing)
    {
        if (_hasAppliedFacing && facing == _appliedFacing)
            return;
        _animator.SetFloat(s_hashMoveX, facing.x);
        _animator.SetFloat(s_hashMoveY, facing.y);
        _animator.SetFloat(s_hashLookX, facing.x);
        _animator.SetFloat(s_hashLookY, facing.y);
        if (_spriteRenderer != null)
            _spriteRenderer.flipX = facing.x > 0;
        _appliedFacing = facing;
        _hasAppliedFacing = true;
    }

    /// <summary>컨트롤러에 Idle · Locomotion 상태가 모두 있는지 — 컨트롤러가 바뀔 때만 다시 보고, 없으면 편집기에서 컨트롤러마다 한 번 알린다.</summary>
    private bool HasLocomotionStates()
    {
        RuntimeAnimatorController controller = _animator.runtimeAnimatorController;
        if (controller == null)
            return false;
        if (controller != _checkedController)
        {
            _checkedController = controller;
            _hasLocomotionStates = _animator.HasState(0, s_hashLocomotion) && _animator.HasState(0, s_hashIdle);
#if UNITY_EDITOR
            if (!_hasLocomotionStates)
                LogPrinter.LogWarning($"[MonsterAnim] {name}의 Animator 컨트롤러 {controller.name}에 Idle · Locomotion 상태가 없어 이동 애니메이션을 건너뜀");
#endif
        }
        return _hasLocomotionStates;
    }

    /// <summary>몬스터에는 피격 애니메이션 뒤에 돌아갈 입력 상태가 없어 아무것도 하지 않는다.</summary>
    public override void OnDamagedAnimationEnd()
    {
    }
}
