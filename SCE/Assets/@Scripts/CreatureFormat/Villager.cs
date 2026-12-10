using Data;
using System;
using Unity.Burst.Intrinsics;
using UnityEngine;
using static Define;

public class Villager : CombatCreature, IMovable
{
    public VillagerData Data { get; private set; }

    public VillagerStateMachine StateMachine { get; private set; }
    public CreatureMovement Movement { get; private set; }
    /// <summary>방향키 입력으로 박스와 함께 한 칸을 이동시키는 실행기다.</summary>
    public BoxPushController BoxPush { get; private set; }
    public VillagerAnim Anim { get; private set; }
    public override BaseCreatureAnim CreatureAnim => Anim;
    public UserAim UserAim { get; private set; }

    public bool IsPossessed { get { return Managers.Object.PossessedTarget == this; } }

    public override Vector2 LookDirection => (Anim != null) ? Anim.FrontDirection: Vector2.right;

    // skill
    public SkillSlots SkillSlots { get; private set; }

    /// <summary>이동, 박스 밀기, 애니메이션과 입력 관련 컴포넌트를 최초 한 번 연결한다.</summary>
    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        // 1. Component Cache
        StateMachine = GetComponent<VillagerStateMachine>();
        Movement = GetComponent<CreatureMovement>();
        BoxPush = GetComponent<BoxPushController>();
        if (BoxPush == null)
            BoxPush = gameObject.AddComponent<BoxPushController>();
        Anim = GetComponent<VillagerAnim>();
        UserAim = GetComponent<UserAim>();

        SkillSlots = new SkillSlots();

        return true;
    }

    /// <summary>캐릭터 데이터를 적용하고 이동기와 박스 밀기 등 플레이어 기능의 소유자를 설정한다.</summary>
    /// <param name="objectID">플레이어 데이터 표에서 조회할 캐릭터 식별자다.</param>
    public override void SetInfo(int objectID)
    {
        base.SetInfo(objectID);

        Data = GetCreatureData<VillagerData>();

        StateMachine.SetInfo(this);
        Movement.SetInfo(this);
        BoxPush.SetInfo(this);
        Anim.SetInfo(this);
        UserAim.SetInfo(this);

        SkillSlots.SetInfo(this);

        ApplyPossessionHurtbox();
    }

    #region Possession
    /// <summary>ObjectManager.SetPossession이 호출하는 콜백, 직접 호출 금지.</summary>
    public void OnPossessed()
    {
        LogPrinter.Log($"Target >> {gameObject.name} Connected!");
        StateMachine.OnPossessed();
        ApplyPossessionHurtbox();
    }

    /// <summary>ObjectManager.SetPossession이 호출하는 콜백, 직접 호출 금지.</summary>
    public void OnUnpossessed()
    {
        LogPrinter.Log($"Target >> {gameObject.name} Unconnected!");
        StateMachine.OnUnpossessed();
        ApplyPossessionHurtbox();
    }

    /// <summary>
    /// 빙의 상태에 따른 피격 판정 전환.
    /// IsValidTarget, Hurtbox까지 끄기 2중 check
    /// </summary>
    private void ApplyPossessionHurtbox()
    {
        if (IsPossessed)
            RevertToDefaultHurtboxLayout();
        else
            SwitchHurtboxLayout("None");
    }
    #endregion

    #region CombatCreature
    /// <summary>
    /// 빙의 중이 아니면 어떤 공격의 대상도 되지 않는다.
    /// </summary>
    public override bool IsValidTarget(EObjectType objType)
    {
        if (IsPossessed == false)
            return false;

        return objType == EObjectType.Monster; // 몬스터의 공격만 유효
    }

    protected override float CalculateFinalDamage(DamageInfo damageInfo)
    {
        // To Do. 방어력·속성 저항 반영. 현재는 원본 데미지 그대로
        return damageInfo.Amount;
    }

    protected override void OnAfterDamageApplied(DamageInfo damageInfo, float finalDamage)
    {
        //StateMachine.SetState(EUserInputState.Damaged);
    }

    protected override void OnDie()
    {
        LogPrinter.Log($"[Villager] {Data.prefabName} Died");

        Managers.Object.Despawn(this); // To Do. 사망 연출. 빙의 중이었다면 빙의 해제가 선행 필요
    }
    #endregion

    #region IMovable
    /// <summary>플레이어 조작의 기본 속도 배율이다 — 1이면 MoveSpeed (칸/초) 그대로 간다. 가속 기믹은 여기에 가중치를 더한다.</summary>
    public const float DEFAULT_MOVE_SPEED_WEIGHT = 1f;
    /// <summary>조종 캐릭터가 한 칸에 도착한 뒤 움직이지 못하는 시간(초)이다 — 지나면 바라보는 방향으로 한 칸 간다 (박스 밀기 포함). 몬스터에는 쓰지 않는다 (CreatureMovement).</summary>
    public const float ARRIVAL_PAUSE_SECONDS = 0.5f;
    /// <summary>현재 플레이어 캐릭터의 기본 이동 속도 스탯이다.</summary>
    public float MoveSpeed { get { return GetStatValue(EStatType.MoveSpeed).Value; } }

    /// <summary>공통 이동 컴포넌트가 기록하고 애니메이션에서 읽는 실제 이동 방향이다.</summary>
    public Vector2 CacheMoveDirection { get ; set; }

    /// <summary>플레이어의 방향과 기존 기본 속도 배율을 공통 이동 컴포넌트에 전달한다.</summary>
    /// <param name="direction">다음 한 칸 이동에 사용할 방향이며 0이면 키를 뗀 것이다 — 조종 중이면 바라보는 방향으로 계속 간다.</param>
    /// <param name="speedWeight">기본 이동 속도에 곱할 배율이다.</param>
    public void Move(Vector2 direction, float speedWeight = DEFAULT_MOVE_SPEED_WEIGHT)
    {
        Movement.Move(direction, speedWeight);
    }

    public void ForceMoveFor(Vector2 direction, float duration, float speedWeight = 1, Action onComplete = null)
    {
        throw new NotImplementedException();
    }

    public void ForceMoveTo(Vector2 destination, float speedWeight = 1, Action onComplete = null)
    {
        Movement.ForceMoveTo(destination, speedWeight, onComplete);
    }
    public void StopForceMove(Action onComplete = null)
    {
        throw new NotImplementedException();
    }
    #endregion
}
