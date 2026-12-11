using System.Collections.Generic;
using UnityEngine;
using static Define;

/// <summary>
/// 크리처의 기절 시간 — 기절 태그(ECreatureTag.Stunned)를 붙이고 끝나는 시각이 되면 뗀다. 겹친 기절은 더 늦게 끝나는 쪽까지 이어진다.
/// 태그에는 붙인 횟수가 없으므로 기절 태그는 이 추적기만 붙이고 뗀다. StageManager가 하나를 두고 라운드 기믹(폭탄 BombRunner · 유성 MapManager.RoundEvents)에 넘기며, 시각은 라운드 진행 시간(초)이다.
/// 유인 · 박스 목표 돌진의 부딪힘은 StageManager.Stun으로 같은 추적기를 쓴다. 기절이 시작되고 풀릴 때 기절 애니메이션 (CreatureStunAnimation)을 시작하고 끝낸다.
/// </summary>
public sealed class StunTracker
{
    /// <summary>기절한 크리처 하나 — 스폰 번호로 같은 생애인지 가린다 (풀에서 다시 쓰인 개체에 이전 생애의 기절이 남지 않게).</summary>
    private struct Entry
    {
        /// <summary>기절 태그를 붙인 크리처다.</summary>
        public CreatureBase Target;
        /// <summary>기절시킨 생애의 스폰 번호다.</summary>
        public int SpawnSerial;
        /// <summary>기절이 끝나는 시각(초)이다.</summary>
        public float EndsAt;
        /// <summary>이 기절의 애니메이션 기록 — 되돌릴 Animator와 기절 직전 상태다 (시작하지 않았으면 비어 있다).</summary>
        public CreatureStunAnimation.Record Animation;
    }

    /// <summary>기절 중인 크리처 목록이다.</summary>
    private readonly List<Entry> _entries = new List<Entry>();

    /// <summary>기절 중인 크리처 수다.</summary>
    public int Count => _entries.Count;

    /// <summary>target을 now부터 seconds초 동안 기절시킨다. 같은 생애에 이미 기절 중이면 더 늦게 끝나는 쪽을 따른다. O(기절 중인 수)</summary>
    /// <param name="target">기절시킬 크리처다.</param>
    /// <param name="seconds">기절 시간(초)이다.</param>
    /// <param name="now">지금 시각(초)이다.</param>
    /// <param name="playSound">공용 기절음을 낼지다 — 박스 목표 돌진의 부딪힘처럼 제 소리를 따로 내면 끈다.</param>
    public void Stun(CreatureBase target, float seconds, float now, bool playSound = true)
    {
        if (target == null || seconds <= 0f)
            return;
        if (playSound)
            UISound.Play(Sfx.Stun); // 공용 기절음 (공 · 유성 · 폭탄) — 여럿이 한꺼번에 기절해도 한 번만 난다 (UISound 같은 소리 0.03초)
        // endsAt은 이번 기절이 끝나는 시각이다.
        float endsAt = now + seconds;
        target.AddTag(ECreatureTag.Stunned);
        for (int i = 0; i < _entries.Count; i++)
        {
            // entry는 같은 크리처의 기존 기절이다.
            Entry entry = _entries[i];
            if (!ReferenceEquals(entry.Target, target))
                continue;
            if (entry.SpawnSerial == target.SpawnSerial)
                entry.EndsAt = Mathf.Max(entry.EndsAt, endsAt);
            else
            {
                // 풀에서 다시 쓰인 새 생애 — 이전 생애의 기절 애니메이션을 끝내고 새로 시작한다.
                CreatureStunAnimation.End(entry.Animation);
                entry.EndsAt = endsAt;
                entry.Animation = CreatureStunAnimation.Begin(target);
            }
            entry.SpawnSerial = target.SpawnSerial;
            _entries[i] = entry;
            return;
        }
        _entries.Add(new Entry { Target = target, SpawnSerial = target.SpawnSerial, EndsAt = endsAt, Animation = CreatureStunAnimation.Begin(target) });
    }

    /// <summary>
    /// 끝난 기절을 푼다 — 끝나는 시각이 됐거나, 크리처가 디스폰 · 파괴됐거나, 풀에서 새 생애로 다시 쓰였으면 태그를 떼고 기절 애니메이션을 끝낸 뒤 목록에서 뺀다. O(기절 중인 수)
    /// </summary>
    /// <param name="now">지금 시각(초)이다.</param>
    public void Tick(float now)
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            // entry는 끝났는지 볼 기절이다.
            Entry entry = _entries[i];
            if (entry.Target.IsValid() && entry.Target.SpawnSerial == entry.SpawnSerial && now < entry.EndsAt)
                continue;
            if (entry.Target != null)
                entry.Target.RemoveTag(ECreatureTag.Stunned);
            CreatureStunAnimation.End(entry.Animation);
            // last는 빈자리를 채울 맨 뒤 기절이며 이미 확인을 마쳤다.
            int last = _entries.Count - 1;
            _entries[i] = _entries[last];
            _entries.RemoveAt(last);
        }
    }

    /// <summary>모든 기절을 푼다 (라운드 시작 · 끝 · 실패 · Stage 이탈) — 태그를 떼고 기절 애니메이션을 끝낸다. O(기절 중인 수)</summary>
    public void Clear()
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            // target은 태그를 뗄 크리처이며 파괴됐으면 건너뛴다.
            CreatureBase target = _entries[i].Target;
            if (target != null)
                target.RemoveTag(ECreatureTag.Stunned);
            CreatureStunAnimation.End(_entries[i].Animation);
        }
        _entries.Clear();
    }
}
