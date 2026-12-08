using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// 켜져 있는 동안 카메라 화면 크기(Orthographic Size)를 바꾸는 효과다. Latched 전용 — 꺼지면 앞서 켜진 값이나 카메라의 원래 크기로 돌아간다.
/// 여러 효과가 함께 켜져 있으면 가장 나중에 켜진 값을 쓴다 (CameraManager.PushOrthographicSize). 효과 인스턴스가 켜고 끄는 열쇠라 보유자마다 따로 켜고 끈다.
/// </summary>
[Serializable]
[InteractionNode("CameraOrthographicSize", "카메라 범위", "켜져 있는 동안 카메라 화면 크기(Orthographic Size: 화면 세로의 절반, 월드 단위)를 바꾼다. Latched 전용 — 꺼지면 원래 크기로 돌아가고, 여러 개가 켜져 있으면 가장 나중에 켜진 값을 쓴다")]
public sealed class CameraOrthographicSizeEffect : InteractionEffect, IInteractionNodeLoadHook
{
    /// <summary>화면 크기의 최솟값이다 — 0 이하는 화면이 뒤집히거나 사라진다.</summary>
    private const float MinOrthographicSize = 0.1f;

    /// <summary>켜져 있는 동안 쓸 Orthographic Size (화면 세로의 절반, 월드 단위)다.</summary>
    [JsonProperty("orthographicSize"), Min(MinOrthographicSize)]
    public float OrthographicSize = 5f;

    [JsonIgnore] public override bool SupportsDeactivate { get { return true; } }

    [JsonIgnore] public override bool RequiresLatched { get { return true; } }

    /// <summary>JSON을 손으로 고쳐 들어온 잘못된 크기를 로드 때 막는다 (편집기 칸은 최솟값 아래로 내려가지 않는다).</summary>
    public void OnLoad(StateKeyRegistry stateKeys, string where, List<string> errors)
    {
        if (OrthographicSize < MinOrthographicSize)
            errors.Add($"{where}: CameraOrthographicSize orthographicSize는 {MinOrthographicSize} 이상 (현재 {OrthographicSize})");
    }

    /// <summary>이 효과 인스턴스를 열쇠로 화면 크기를 덮어쓴다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        Managers.Camera?.PushOrthographicSize(this, OrthographicSize);
    }

    /// <summary>이 효과 인스턴스가 덮어쓴 화면 크기를 끈다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnDeactivate(in InteractionContext ctx)
    {
        Managers.Camera?.PopOrthographicSize(this);
    }
}
