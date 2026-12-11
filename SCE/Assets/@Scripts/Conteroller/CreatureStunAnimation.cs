using System.Collections.Generic;
using UnityEngine;
using static Define;

/// <summary>
/// 기절 애니메이션 — 크리처의 Animator 첫 레이어에 기절 상태 (STUN_STATE_NAME)가 있으면 기절하는 동안 그 상태를 재생하고, 기절이 풀리면 기절 직전에 재생하던 상태로 되돌린다.
/// 기절 태그를 붙이고 떼는 기절 추적기 (StunTracker)가 기절이 시작될 때 Begin, 풀릴 때 End를 부른다. Animator가 없거나 꺼져 있거나 기절 상태가 없으면 아무것도 하지 않는다.
/// 스킬 중 (UsingSkill)에는 스킬 애니메이션의 이벤트 (OnSkillEnd 등)가 끊기지 않게 기절 상태로 바꾸지 않는다.
/// 상태를 바꿀 때마다 Animator.Update(0)으로 바로 반영한다 (GridCrumbleTile과 같음) — 같은 프레임에 풀렸다 다시 기절해도 바뀐 상태를 바로 본다.
/// </summary>
public static class CreatureStunAnimation
{
    /// <summary>기절 동안 재생할 Animator 상태 이름이다 — 컨트롤러의 Base Layer에 이 이름의 상태를 만든다 (나가는 전이는 없어도 된다).</summary>
    public const string STUN_STATE_NAME = "Stun";

    /// <summary>기절 상태 이름의 해시다.</summary>
    private static readonly int s_stunState = Animator.StringToHash(STUN_STATE_NAME);
    /// <summary>Base Layer 경로를 붙인 기절 상태의 해시다 — 상태 확인에 이름 해시와 함께 쓴다.</summary>
    private static readonly int s_stunStatePath = Animator.StringToHash("Base Layer." + STUN_STATE_NAME);
#if UNITY_EDITOR
    /// <summary>기절 상태가 없다고 이미 알린 컨트롤러다 — 편집기에서 컨트롤러마다 한 번만 알린다.</summary>
    private static readonly HashSet<RuntimeAnimatorController> s_warnedControllers = new HashSet<RuntimeAnimatorController>();
#endif

    /// <summary>기절 애니메이션을 시작한 기록 — 되돌릴 Animator와 기절 직전 상태이며, 시작하지 않았으면 Animator가 null이다.</summary>
    public struct Record
    {
        /// <summary>기절 상태를 재생한 Animator다.</summary>
        public Animator Animator;
        /// <summary>기절 직전에 재생하던 첫 레이어 상태 (fullPathHash)다.</summary>
        public int ResumeState;
        /// <summary>기절 직전 상태의 진행 (normalizedTime, 반복 상태면 한 바퀴 안의 위치)이다.</summary>
        public float ResumeTime;
    }

    /// <summary>
    /// target의 기절 애니메이션을 시작한다 — Animator가 켜져 있고 기절 상태가 있으며 스킬 중이 아니면, 지금 상태를 기록하고 기절 상태를 처음부터 재생한다.
    /// 시작하지 않았으면 빈 기록을 돌려준다. O(1) (Animator 평가 한 번)
    /// </summary>
    /// <param name="target">막 기절한 크리처다.</param>
    public static Record Begin(CreatureBase target)
    {
        if (target == null || target.HasTag(ECreatureTag.UsingSkill))
            return default;
        Animator animator = target.GetComponent<Animator>();
        if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
            return default;
        if (!animator.HasState(0, s_stunState) && !animator.HasState(0, s_stunStatePath))
        {
            WarnMissingState(animator);
            return default;
        }
        // state는 기절 직전에 재생하던 첫 레이어 상태다.
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        animator.Play(s_stunState, 0, 0f);
        animator.Update(0f); // 같은 프레임에 기절 상태로 들어간다
        return new Record
        {
            Animator = animator,
            ResumeState = state.fullPathHash,
            ResumeTime = state.loop ? Mathf.Repeat(state.normalizedTime, 1f) : Mathf.Min(state.normalizedTime, 1f),
        };
    }

    /// <summary>
    /// 기절 애니메이션을 끝낸다 — Animator가 켜져 있고 아직 기절 상태면 기절 직전 상태로 되돌린다.
    /// 그사이 다른 상태 (스킬 등)로 바뀌었으면 그대로 두고, 디스폰 · 파괴로 꺼졌으면 (다시 켜질 때 처음 상태로 돌아간다) 아무것도 하지 않는다. O(1) (Animator 평가 한 번)
    /// </summary>
    /// <param name="record">Begin이 돌려준 기록이다.</param>
    public static void End(in Record record)
    {
        Animator animator = record.Animator;
        if (animator == null || !animator.isActiveAndEnabled)
            return;
        // state는 지금 재생 중인 첫 레이어 상태다.
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        if (state.shortNameHash != s_stunState)
            return;
        animator.Play(record.ResumeState, 0, record.ResumeTime);
        animator.Update(0f); // 같은 프레임에 되돌린 상태로 들어간다
    }

    /// <summary>편집기 경고 — 컨트롤러에 기절 상태가 없어 기절 애니메이션을 건너뜀 (컨트롤러마다 한 번)</summary>
    /// <param name="animator">기절 상태가 없는 Animator다.</param>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private static void WarnMissingState(Animator animator)
    {
#if UNITY_EDITOR
        if (s_warnedControllers.Add(animator.runtimeAnimatorController))
            LogPrinter.LogWarning($"[기절] {animator.name}의 Animator 컨트롤러 {animator.runtimeAnimatorController.name}에 '{STUN_STATE_NAME}' 상태가 없어 기절 애니메이션을 건너뜀");
#endif
    }
}
