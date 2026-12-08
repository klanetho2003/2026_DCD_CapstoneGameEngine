using System;
using Data;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using UnityEngine;
using static Define;

/// <summary>지금 진행 중인 Stage와 라운드가 지정한 것과 같을 때만 참인 조건이다. 모든 라운드를 켜면 StageId만 본다. Stage 밖(선택 화면 등)에서는 거짓이다.</summary>
[Serializable]
[InteractionNode("StageRound", "스테이지 · 라운드", "지금 진행 중인 Stage의 StageId와 라운드가 모두 같을 때 참 (모든 라운드를 켜면 StageId만 본다). Stage 밖(선택 화면 등)에서는 거짓. Latched와 함께 쓰면 그 라운드(모든 라운드면 그 Stage) 동안만 효과가 켜진다")]
public sealed class StageRoundCondition : InteractionCondition
{
    /// <summary>Stage 목록(StageCatalog)의 StageId다.</summary>
    [JsonProperty("stageId")]
    public int StageId = 1;

    /// <summary>라운드(A · B · C)다.</summary>
    [JsonProperty("round"), JsonConverter(typeof(StringEnumConverter))]
    public ERound Round = ERound.A;

    [Tooltip("켜면 라운드와 상관없이 그 Stage 동안 참 — Round 칸을 보지 않는다")]
    [JsonProperty("allRounds")]
    public bool AllRounds;

    /// <summary>보유자 · 촉발 주체 없이 Stage 진행 상태만 읽는다 — 스폰 요청 단계에서도 쓸 수 있다.</summary>
    [JsonIgnore] public override bool IsContextFree { get { return true; } }

    /// <summary>라운드부터 비교한다 (모든 라운드면 건너뛴다) — 대부분의 평가가 정수 비교 한 번으로 끝난다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (Stage 진행 상태만 보므로 읽지 않는다).</param>
    public override bool Evaluate(in InteractionContext ctx)
    {
        StageManager stage = Managers.Stage;
        if (stage == null || (AllRounds == false && stage.CurrentRound != Round))
            return false;

        StageInfoData info = stage.CurrentStageInfo;
        return info != null && info.StageId == StageId;
    }
}
