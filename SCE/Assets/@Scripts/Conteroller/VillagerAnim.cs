using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using static Define;

/// <summary>
/// villager 전용 anim
/// villager의 경우 다른 creature 보다 animation이 많을 것으로
/// 예상되기에 별도로 anim을 구현
/// </summary>
public class VillagerAnim : BaseCreatureAnim, IAnimationEventInvoker
{
    public Villager GetOwnerAsVillger => Owner as Villager;

    public override Dictionary<int, int> AnimationHash => _animationHash;
    private Dictionary<int, int> _animationHash = new Dictionary<int, int>()
    {
        { (int)EUserbleAnimState.Locomotion, Animator.StringToHash("Locomotion")},
        { (int)EUserbleAnimState.Idle, Animator.StringToHash("Idle")},
        { (int)EUserbleAnimState.Attack, Animator.StringToHash("Attack")},
        { (int)EUserbleAnimState.Damaged, Animator.StringToHash("Damaged")},
    };

    // 시선 방향
    private readonly int _hashLookX = Animator.StringToHash("LookX");
    private readonly int _hashLookY = Animator.StringToHash("LookY");

    // 이동 방향
    private readonly int _hashMoveX = Animator.StringToHash("MoveX");
    private readonly int _hashMoveY = Animator.StringToHash("MoveY");

    // 바라보는 방향
    public Vector2 FrontDirection { get; private set; } = new Vector2(-999, -999);
    private Vector2 _lastMove = new Vector2(-999, -999);

    /// <summary>
    /// 매 프레임 방향키 입력으로 Idle · Locomotion을 고르고 이동 방향을 Animator에 전달한다 — 누르고 있으면 (칸에 도착한 뒤 멈춤 · 막힘 중에도) Locomotion,
    /// 떼었거나 반대 방향끼리 상쇄되어 입력이 0이면 Idle이다. 실제로 한 칸을 가고 있는지는 보지 않는다.
    /// 강제 이동 · 스킬 · 기절 중에는 덮어쓰지 않는다 — 기절 동안은 기절 애니메이션 (CreatureStunAnimation)이 재생하고 풀리면 되돌린다.
    /// </summary>
    public void UpdateLocomotion()
    {
        // 특정 상태일 경우 Locomotion을 덮어쓰지 않음
        if (_owner.HasTag(ECreatureTag.ForceMoving | ECreatureTag.UsingSkill | ECreatureTag.Stunned))
            return;

        var villager = GetOwnerAsVillger;
        // 지금 이동에 쓰는 상하좌우 방향키 입력이며 떼거나 상쇄되면 0이다.
        Vector2 moveDir = villager.Movement.InputDirection;
        if (moveDir == Vector2.zero)
        {
            _animationHash.TryGetValue((int)EUserbleAnimState.Idle, out var hash);
            PlayState(hash);
        }
        else
        {
            _animationHash.TryGetValue((int)EUserbleAnimState.Locomotion, out var hash);
            PlayState(hash);
        }

        if (moveDir != _lastMove)
        {
            _animator.SetFloat(_hashMoveX, moveDir.x);
            _animator.SetFloat(_hashMoveY, moveDir.y);
            _lastMove = moveDir;
        }
    }

    public void RefreshLookAnim(Vector2 lookDir)
    {
        if (VectorUtil.Equals(lookDir, Vector2.zero))
            return;

        if (lookDir != FrontDirection)
        {
            _animator.SetFloat(_hashLookX, lookDir.x);
            _animator.SetFloat(_hashLookY, lookDir.y);
            FrontDirection = lookDir;
            _spriteRenderer.flipX = (lookDir.x > 0);
        }
    }

    public override void OnDamagedAnimationEnd()
    {
        GetOwnerAsVillger.StateMachine.CurrentInputHandler.OnAnimationEnd(GetOwnerAsVillger);
    }

    #region IAnimationEventInvoker
    public BaseCreatureAnim Anim => GetOwnerAsVillger.Anim;

    void IAnimationEventInvoker.OnSkillStart()
    {
        _owner.AddTag(ECreatureTag.UsingSkill);
    }

    void IAnimationEventInvoker.OnSkillEnd()
    {
        var villager = GetOwnerAsVillger;
        villager.RemoveTag(ECreatureTag.UsingSkill);
        villager.SkillBook.InterruptRunningSkill();
    }

    void IAnimationEventInvoker.OnAttackHitboxOn()
    {
        if (GetOwnerAsVillger == null)
            return;

        if (GetOwnerAsVillger.ActivaedHitboxGroup == null)
        {
            LogPrinter.LogWarning(this, $"[{gameObject.name}] OnAttackHitboxOn — CurrentActiveHitbox 없음 (Skill 시전 안 됨?)");
            return;
        }

        GetOwnerAsVillger.ActivaedHitboxGroup.SetActive(true);
    }

    void IAnimationEventInvoker.OnAttackHitboxOff()
    {
        GetOwnerAsVillger?.ActivaedHitboxGroup?.SetActive(false);
    }

    void IAnimationEventInvoker.OnHurtboxLayoutRevert()
    {
        GetOwnerAsVillger?.RevertToDefaultHurtboxLayout();
    }

    void IAnimationEventInvoker.OnHurtboxLayoutChange(string layoutKey)
    {
        if (string.IsNullOrEmpty(layoutKey))
        {
            LogPrinter.LogError($"[{gameObject.name}] OnHurtboxLayoutChange: layoutKey가 비어있습니다.");
            return;
        }

        GetOwnerAsVillger?.SwitchHurtboxLayout(layoutKey);
    }
    #endregion
}
