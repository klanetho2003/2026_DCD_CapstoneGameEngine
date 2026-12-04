using System;
using System.Collections.Generic;
using UnityEngine;
using static Define;

/// <summary>
/// 셀 기반 크리처 스폰/디스폰의 단일 경로 (스테이지 오브젝트 / 맵 전역 오브젝트 공용).
/// 스폰 정책(Occupancy, footprint 검사)이 생기면 여기에만 추가한다.
/// </summary>
public static class CreatureSpawnHelper
{
    /// <summary>스폰 칸이 차 있을 때 가장 가까운 빈 칸을 찾는 재사용 BFS다.</summary>
    private static readonly MonsterEscapePathfinder s_freeCellSearch = new MonsterEscapePathfinder();
    /// <summary>빈 칸 탐색이 지나갈 수 있는 칸 — 벽 · 박스 · 라운드 영역만 보고 캐릭터가 있는 칸은 지나간다.</summary>
    private static readonly Func<Vector2Int, bool> s_canPass = cell => Managers.Map.IsWalkableCell(cell);
    /// <summary>스폰할 수 있는 빈 칸 — 선점한 캐릭터도, 오는 중인 캐릭터도 없는 칸이다.</summary>
    private static readonly Func<Vector2Int, bool> s_isFree = cell => Managers.Map.CanStartStep(cell, null);

    /// <param name="context">에러 로그용 출처 표기. 호출부에서 1회 만들어 재사용할 것 (스폰마다 문자열 할당 방지).</param>
    public static CreatureBase Spawn(in SpawnInfo info, string context)
    {
        /*Managers.Data.CreatureDataDic.TryGetValue(info.DataId, out var data);
        int footprint = data != null ? data.footprintCells : 0;
        if (Managers.Map.CanMoveTo(info.Cell, footprint, ETraversalMask.Ground) == false)
        {
            LogPrinter.Log($"[{context}] 스폰 불가 셀: {info.Cell} DataId={info.DataId}");
            return null;
        }*/

        // cell은 실제로 스폰할 칸이다 — 칸을 선점하는 캐릭터(Villager · Monster)는 요청 칸이 차 있으면 가장 가까운 빈 칸으로 옮긴다.
        Vector2Int cell = info.Cell;
        if ((info.ObjectType == EObjectType.Villager || info.ObjectType == EObjectType.Monster) &&
            Managers.Map.IsLoaded && s_isFree(cell) == false)
        {
            if (s_freeCellSearch.TryFindNearest(info.Cell, s_isFree, s_canPass, out cell) == false)
            {
                LogPrinter.LogWarning($"[{context}] 스폰 칸 {info.Cell}과 이어진 빈 칸이 없어 스폰하지 않음 (DataId={info.DataId})");
                return null;
            }
            LogPrinter.Log($"[{context}] 스폰 칸 {info.Cell}이 차 있어 가장 가까운 빈 칸 {cell}에 스폰 (DataId={info.DataId})");
        }

        // info.DataId → dataId
        // 스폰 요청 단계 — Instantiate 전 (프리팹이 CreatureData에서 결정되므로 Spawn 전에 Hook)
        int dataId = SpawnRequestResolver.Resolve(info.DataId, cell, context);

        Vector2 world = Managers.Map.CellCenterToWorld(cell);
        CreatureBase spawned;
        switch (info.ObjectType)
        {
            case EObjectType.Villager:
                spawned = Managers.Object.Spawn<Villager>(dataId, world);
                break;
            case EObjectType.Monster:
                spawned = Managers.Object.Spawn<MonsterBase>(dataId, world);   
                break;
            case EObjectType.NPC:
                spawned = Managers.Object.Spawn<NPC>(dataId, world);
                break;
            default:
                LogPrinter.LogError($"[{context}] 스폰 미지원 타입 {info.ObjectType} (DataId={info.DataId})");
                return null;
        }

        // Spawned 단계 — 파생 클래스까지 SetInfo가 끝난 뒤, 같은 프레임
        if (spawned != null && spawned.Interaction != null)
            spawned.Interaction.NotifySpawned();

        /*if (spawned != null)
            Managers.Map.Occupancy.UpdatePresence(spawned, info.Cell);*/

        return spawned;
    }

    /// <summary>유효한 대상만 디스폰하고 목록을 비운다.</summary>
    public static void DespawnAll<T>(List<T> list) where T : CreatureBase
    {
        for (int i = 0; i < list.Count; i++)
        {
            T creature = list[i];
            if (creature.IsValid() == false)
                continue;
            if (creature is Villager villager && villager.IsPossessed)
                continue;

            Managers.Object.Despawn(creature);
        }
        list.Clear();
    }
}