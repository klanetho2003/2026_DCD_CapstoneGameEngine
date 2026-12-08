using System.Collections.Generic;

/// <summary>
/// 켠 주체(token)마다 값 하나를 두고 가장 나중에 켠 값을 쓰는 목록이다. 같은 주체가 다시 켜면 값을 바꾸고 가장 나중으로 옮긴다.
/// 켜고 끄는 차례가 바뀌어도 남은 것 가운데 가장 나중 값을 쓴다 — Latched 효과가 라운드 전환에서 끄기 · 켜기 어느 쪽이 먼저 와도 결과가 같다.
/// 주체는 참조로 견준다. 처음 정한 용량을 넘을 때만 목록이 늘어난다.
/// </summary>
/// <typeparam name="T">주체마다 두는 값의 형식이다.</typeparam>
public sealed class OverrideStack<T>
{
    private readonly List<(object Token, T Value)> _entries;

    /// <param name="capacity">처음 용량이다 — 동시에 켜질 주체 수에 맞춘다.</param>
    public OverrideStack(int capacity)
    {
        _entries = new List<(object Token, T Value)>(capacity);
    }

    /// <summary>가장 나중에 켠 주체다. 없으면 null — 쓰는 값이 바뀌었는지 견줄 때 쓴다.</summary>
    public object TopToken => _entries.Count > 0 ? _entries[_entries.Count - 1].Token : null;

    /// <summary>token이 끌 때까지 value를 쓴다. 같은 token이 다시 켜면 값을 바꾸고 가장 나중으로 옮긴다.</summary>
    /// <param name="token">켜고 끄는 주체다 (같은 참조로 Remove를 부른다).</param>
    /// <param name="value">쓸 값이다.</param>
    public void Push(object token, T value)
    {
        Remove(token);
        _entries.Add((token, value));
    }

    /// <summary>token이 켠 값을 끈다. 켠 적이 없으면 아무 일도 하지 않고 false.</summary>
    /// <param name="token">Push에 넘긴 주체다.</param>
    public bool Remove(object token)
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_entries[i].Token, token))
            {
                _entries.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>가장 나중에 켠 값이다. 켜진 값이 없으면 false.</summary>
    public bool TryPeek(out T value)
    {
        int count = _entries.Count;
        if (count == 0)
        {
            value = default;
            return false;
        }
        value = _entries[count - 1].Value;
        return true;
    }
}
