using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>버튼 · 유인 노드가 보유자(버튼 · 유인 NPC)에 붙은 상태 컴포넌트를 찾는 공용 경로다.</summary>
internal static class LureNodes
{
    /// <summary>보유자의 버튼을 찾는다. 할당 없음 (TryGetComponent).</summary>
    public static bool TryGetButton(in InteractionContext ctx, out GridButton button)
    {
        button = null;
        return ctx.Owner != null && ctx.Owner.TryGetComponent(out button);
    }

    /// <summary>보유자의 유인 객체를 찾는다. 할당 없음 (TryGetComponent).</summary>
    public static bool TryGetLure(in InteractionContext ctx, out GridLure lure)
    {
        lure = null;
        return ctx.Owner != null && ctx.Owner.TryGetComponent(out lure);
    }
}

/// <summary>보유자 버튼의 눌림 상태가 Pressed와 같은지 검사한다. 보유자가 버튼이 아니면 거짓이다.</summary>
[Serializable, InteractionNode("ButtonState", "버튼 상태", "보유자(버튼)의 눌림 상태가 Pressed와 같음. 눌리지 않았을 때만 = Pressed 끔 (GridButton 필요, 없으면 거짓)")]
public sealed class ButtonStateCondition : InteractionCondition
{
    [JsonProperty("pressed")]
    public bool Pressed;

    /// <summary>버튼 상태는 보유자에서 읽고 공유 조건에는 저장하지 않는다.</summary>
    /// <param name="ctx">버튼 칸에 도착한 TileEnter 등의 평가 정보다.</param>
    public override bool Evaluate(in InteractionContext ctx)
    {
        return LureNodes.TryGetButton(in ctx, out GridButton button) && button.IsPressed == Pressed;
    }
}

/// <summary>보유자 버튼을 눌린 상태로 바꾼다 — ResetSeconds가 0보다 크면 그만큼 뒤 다시 눌리지 않은 상태로 돌아간다.</summary>
[Serializable, InteractionNode("PressButton", "버튼 누르기", "보유자(버튼)를 눌린 상태 · 그림으로 바꾼다. resetSeconds가 0보다 크면 누른 뒤 그만큼 (라운드 시간) 지나 눌리지 않은 상태로 돌아가 다시 누를 수 있고, 0이면 이번 라운드 동안 눌린 채로 남는다. 라운드마다 다르게 하려면 상호작용마다 '스테이지 · 라운드' 조건을 둔다")]
public sealed class PressButtonEffect : InteractionEffect, IInteractionNodeLoadHook
{
    [Tooltip("초기화 (초) — 누른 뒤 이 초가 지나면 (라운드 시간) 눌리지 않은 상태로 돌아가 다시 누를 수 있다. 0이면 이번 라운드 동안 눌린 채로 남는다. 버튼 위에 서 있는 채로 돌아가면 한 번 내려왔다가 다시 밟아야 눌린다")]
    [JsonProperty("resetSeconds"), Min(0f)]
    public float ResetSeconds;

    /// <summary>JSON을 손으로 고쳐 들어온 잘못된 값을 로드 때 막는다.</summary>
    public void OnLoad(StateKeyRegistry stateKeys, string where, List<string> errors)
    {
        if (!(ResetSeconds >= 0f) || float.IsInfinity(ResetSeconds))
            errors.Add($"{where}.resetSeconds: 0 이상의 유한한 값이어야 함 (현재 {ResetSeconds})");
    }

    /// <summary>버튼에 위임하고 효과에는 상태를 두지 않는다.</summary>
    /// <param name="ctx">버튼 칸에 도착한 TileEnter 등의 평가 정보다.</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        if (LureNodes.TryGetButton(in ctx, out GridButton button))
            button.Press(ResetSeconds);
    }
}

/// <summary>보유자 유인 객체의 활성 상태가 Active와 같은지 검사한다. 보유자가 유인 객체가 아니면 거짓이다.</summary>
[Serializable, InteractionNode("LureState", "유인 상태", "보유자(유인 객체)의 활성 상태가 Active와 같음 (GridLure 필요, 없으면 거짓)")]
public sealed class LureStateCondition : InteractionCondition
{
    [JsonProperty("active")]
    public bool Active = true;

    /// <summary>유인 상태는 보유자에서 읽고 공유 조건에는 저장하지 않는다.</summary>
    /// <param name="ctx">유인 칸에 도착한 TileEnter 등의 평가 정보다.</param>
    public override bool Evaluate(in InteractionContext ctx)
    {
        return LureNodes.TryGetLure(in ctx, out GridLure lure) && lure.IsActive == Active;
    }
}

/// <summary>짝 유인 객체(유인 NPC의 templateID)를 켠다 — 지금 있는 모든 몬스터가 그 칸으로 오기 시작하고, DespawnSeconds가 0보다 크면 그만큼 뒤 저절로 꺼진다.</summary>
[Serializable, InteractionNode("ActivateLure", "유인 켜기", "LureId(유인 NPC의 templateID)인 유인 객체를 켠다. 켜지는 순간 있는 모든 몬스터가 그 칸으로 걸어온다. despawnSeconds가 0보다 크면 켜진 뒤 그만큼 (라운드 시간) 지나 저절로 꺼져 사라지고, 0이면 몬스터가 도착할 때까지 남는다. 이미 켜져 있던 유인 객체는 그대로다")]
public sealed class ActivateLureEffect : InteractionEffect, IInteractionNodeLoadHook
{
    [JsonProperty("lureId")]
    public int LureId;

    [Tooltip("사라짐 (초) — 켜진 뒤 이 초가 지나면 (라운드 시간) 저절로 꺼져 사라진다. 따라오던 몬스터는 원래 행동 트리로 돌아간다. 0이면 몬스터가 도착할 때까지 남는다. 이미 켜져 있던 유인 객체는 그대로다")]
    [JsonProperty("despawnSeconds"), Min(0f)]
    public float DespawnSeconds;

    /// <summary>JSON을 손으로 고쳐 들어온 잘못된 값을 로드 때 막는다.</summary>
    public void OnLoad(StateKeyRegistry stateKeys, string where, List<string> errors)
    {
        if (!(DespawnSeconds >= 0f) || float.IsInfinity(DespawnSeconds))
            errors.Add($"{where}.despawnSeconds: 0 이상의 유한한 값이어야 함 (현재 {DespawnSeconds})");
    }

    /// <summary>스폰된 NPC 가운데 LureId인 유인 객체를 모두 켠다 (DespawnSeconds 뒤 저절로 꺼짐). 없으면 경고한다. O(NPC 수), 할당 없음</summary>
    /// <param name="ctx">버튼 등 보유자의 평가 정보다.</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        // found는 LureId에 맞는 유인 객체를 하나라도 켰는지다.
        bool found = false;
        // npc는 지금 스폰된 NPC이며 templateID가 LureId이고 GridLure가 있으면 짝 유인 객체다.
        foreach (NPC npc in Managers.Object.NPCs)
        {
            if (npc != null && npc.TemplateId == LureId && npc.TryGetComponent(out GridLure lure))
            {
                lure.Activate(DespawnSeconds);
                found = true;
            }
        }
        if (!found)
            LogPrinter.LogWarning($"[ActivateLure] 유인 객체 없음 — LureId {LureId}인 NPC가 스폰되지 않았거나 GridLure가 없음");
    }
}

/// <summary>보유자 유인 객체를 끈다 — 이 객체로 오던 몬스터는 모두 원래 행동 트리로 돌아가고, 켜진 객체의 칸에 도착해 끈 몬스터는 StunSeconds초 동안 움직이지 못한다.</summary>
[Serializable, InteractionNode("DeactivateLure", "유인 끄기", "보유자(유인 객체)를 끈다. 이 객체로 오던 몬스터는 모두 이동을 그만두고 원래 행동 트리대로 움직인다. 켜진 객체의 칸에 도착해 끈 몬스터는 stunSeconds초 동안 움직이지 못한다 (0이면 멈추지 않음)")]
public sealed class DeactivateLureEffect : InteractionEffect, IInteractionNodeLoadHook
{
    [Tooltip("도착한 몬스터 멈춤 (초) — 켜진 유인 객체의 칸에 도착해 이 객체를 끈 몬스터가 움직이지 못하는 시간이다 (기절). 0이면 멈추지 않는다. 라운드가 끝나면 풀린다")]
    [JsonProperty("stunSeconds"), Min(0f)]
    public float StunSeconds;

    /// <summary>JSON을 손으로 고쳐 들어온 잘못된 값을 로드 때 막는다.</summary>
    public void OnLoad(StateKeyRegistry stateKeys, string where, List<string> errors)
    {
        if (!(StunSeconds >= 0f) || float.IsInfinity(StunSeconds))
            errors.Add($"{where}.stunSeconds: 0 이상의 유한한 값이어야 함 (현재 {StunSeconds})");
    }

    /// <summary>유인 객체에 위임하고, 켜진 객체를 끈 몬스터를 StunSeconds초 동안 기절시킨다. 효과에는 상태를 두지 않는다.</summary>
    /// <param name="ctx">유인 칸에 도착한 TileEnter 등의 평가 정보다.</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        if (ctx.Instigator is MonsterBase monster && !monster.CanBeLured)
            return;
        if (LureNodes.TryGetLure(in ctx, out GridLure lure))
        {
            if (lure.IsActive)
            {
                UISound.Play(Sfx.ChuruReach); // 적이 박스를 밟음 — 라운드 전환 · 씬 종료로 꺼질 때는 소리 없음
                // arrived는 켜진 유인 칸에 도착한 몬스터이며 라운드 진행 중에만 기절한다.
                if (StunSeconds > 0f && ctx.Instigator is MonsterBase arrived)
                {
                    Managers.Stage.Stun(arrived, StunSeconds);
                    LogPrinter.Log($"[유인] {arrived.name}가 유인 칸에 도착 — {StunSeconds:0.##}초 멈춤");
                }
            }
            lure.Deactivate();
        }
    }
}
