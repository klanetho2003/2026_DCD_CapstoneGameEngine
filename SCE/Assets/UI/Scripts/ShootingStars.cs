using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 타이틀 별 배경(Starfield)에 붙이면 하얀 별똥별이 가끔 비스듬히 지나간다.
/// 머리는 밝은 + 모양, 꼬리는 머리 쪽이 굵고(3칸) 뒤로 갈수록 가늘고 흐려진다.
/// 머리에서 불티가 떨어져 잠깐 깜빡이다 사라지고, 타 없어지기 직전에 머리가 한 번 번쩍인다.
/// 도트 1칸 = 이 RectTransform을 designWidth×designHeight로 나눈 한 칸 (Panel_Title 640×360 안에서 1칸 = 1).
/// 투명도는 몇 단계로만 써서 도트 느낌을 낸다. 같은 오브젝트의 그래픽이라 자식 별(Stars)보다 먼저, 로고·메뉴보다 뒤에 그려진다.
/// Play 중에만 움직이고 Time.timeScale과 상관없이 돈다. 클릭은 받지 않는다.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public class ShootingStars : MaskableGraphic
{
    /// <summary>날아가는 별똥별 하나다.</summary>
    private class Meteor
    {
        /// <summary>시작 위치 (왼쪽 위 원점, +y 아래, 칸)다.</summary>
        public float X0, Y0;
        /// <summary>날아가는 방향 (길이 1)이다.</summary>
        public float Dx, Dy;
        /// <summary>내려가는 각도 (라디안)다.</summary>
        public float Angle;
        /// <summary>왼쪽(-1) 또는 오른쪽(+1)으로 날아간다.</summary>
        public int Sign;
        /// <summary>1초에 움직이는 칸 수다.</summary>
        public float Speed;
        /// <summary>꼬리 길이 (칸)다.</summary>
        public float Length;
        /// <summary>날아가는 거리 (칸)다. 이만큼 가면 다 타서 사라진다.</summary>
        public float Distance;
        /// <summary>나타난 시각이다.</summary>
        public float Born;
        /// <summary>마지막으로 불티를 떨어뜨린 시각이다.</summary>
        public float LastDust;
    }

    /// <summary>머리에서 떨어진 불티 하나다.</summary>
    private struct Dust
    {
        /// <summary>떨어진 위치와 움직이는 속도 (칸, 칸/초)다.</summary>
        public float X, Y, Vx, Vy;
        /// <summary>떨어진 시각과 남아 있는 시간(초)이다.</summary>
        public float Born, Life;
        /// <summary>처음 밝기와 깜빡임 위상이다.</summary>
        public float Alpha, Phase;
    }

    /// <summary>쓰는 투명도 단계다 (도트 느낌을 위해 이 값들로만 그린다).</summary>
    private static readonly float[] ALPHA_LEVELS = { 0.15f, 0.3f, 0.5f, 0.75f, 1f };
    /// <summary>불티를 떨어뜨리는 간격(초)이다.</summary>
    private const float DUST_EVERY = 0.03f;
    /// <summary>나타날 때 밝아지는 시간(초)이다.</summary>
    private const float FADE_IN_SEC = 0.06f;
    /// <summary>날아가는 거리 중 이 비율부터 흐려지기 시작한다.</summary>
    private const float BURN_OUT_FROM = 0.55f;

    [Header("화면 (도트 칸)")]
    [Tooltip("가로 칸 수. Panel_Title 안쪽 좌표와 같게 640")]
    [Min(1)] public int designWidth = 640;
    [Tooltip("세로 칸 수. Panel_Title 안쪽 좌표와 같게 360")]
    [Min(1)] public int designHeight = 360;

    [Header("나오는 간격 (초, 매번 랜덤)")]
    [Tooltip("화면이 켜진 뒤 첫 별똥별까지")]
    [Min(0f)] public float firstDelay = 1f;
    [Min(0.1f)] public float minInterval = 1.5f;
    [Min(0.1f)] public float maxInterval = 4.5f;

    [Header("모양 · 움직임 (칸 단위)")]
    [Tooltip("1초에 움직이는 칸 수")]
    [Min(1f)] public float speed = 180f;
    [Tooltip("꼬리 길이")]
    [Min(1f)] public float tailLength = 30f;
    [Tooltip("날아가는 거리 (랜덤). 이만큼 가면서 다 타서 사라진다")]
    [Min(1f)] public float minDistance = 100f;
    [Min(1f)] public float maxDistance = 160f;
    [Tooltip("내려가는 각도 (도, 가로 기준, 랜덤)")]
    [Range(0f, 80f)] public float minAngle = 15f;
    [Range(0f, 80f)] public float maxAngle = 30f;
    [Tooltip("시작 높이 (화면 위에서부터, 랜덤)")]
    [Min(0f)] public float minStartY = 6f;
    [Min(0f)] public float maxStartY = 106f;

    [Header("꾸밈")]
    [Tooltip("이 확률로 바로 뒤에 하나가 더 나란히 지나간다 (조금 짧게)")]
    [Range(0f, 1f)] public float pairChance = 0.3f;
    [Tooltip("타 없어지기 직전에 머리가 한 번 번쩍인다")]
    public bool flare = true;
    [Tooltip("머리에서 불티가 떨어져 잠깐 깜빡이다 사라진다")]
    public bool dust = true;

    /// <summary>날아가는 중인 별똥별이다.</summary>
    private readonly List<Meteor> _meteors = new List<Meteor>();
    /// <summary>남아 있는 불티다.</summary>
    private readonly List<Dust> _dust = new List<Dust>();
    /// <summary>잠시 뒤 나란히 나올 두 번째 별똥별 (나올 시각, 앞의 별똥별)이다.</summary>
    private readonly List<KeyValuePair<float, Meteor>> _pending = new List<KeyValuePair<float, Meteor>>();
    /// <summary>이번 프레임에 켜진 칸 (y × designWidth + x → 투명도)이다.</summary>
    private readonly Dictionary<int, float> _pixels = new Dictionary<int, float>();
    /// <summary>다른 코드의 랜덤에 영향을 주지 않도록 따로 쓰는 랜덤이다.</summary>
    private readonly System.Random _rng = new System.Random();

    /// <summary>켜진 뒤 흐른 시간(초, unscaled)이다.</summary>
    private float _time;
    /// <summary>다음 별똥별이 나올 시각이다.</summary>
    private float _nextSpawn;
    /// <summary>지난 프레임에 그린 칸이 있었는지 나타낸다 (다 사라진 뒤 한 번 더 지우기 위해).</summary>
    private bool _drewLastFrame;

    /// <summary>켜질 때마다 처음부터 시작하고, 클릭은 받지 않게 한다.</summary>
    protected override void OnEnable()
    {
        base.OnEnable();
        raycastTarget = false;
        _time = 0f;
        _nextSpawn = firstDelay;
        _meteors.Clear();
        _dust.Clear();
        _pending.Clear();
        _pixels.Clear();
        SetVerticesDirty();
    }

    /// <summary>시간을 진행하고, 별똥별을 내보내고, 켜질 칸을 계산한다.</summary>
    private void Update()
    {
        if (!Application.isPlaying)
            return;

        _time += Time.unscaledDeltaTime;

        if (_time >= _nextSpawn)
        {
            Spawn(null);
            _nextSpawn = _time + Range(minInterval, Mathf.Max(minInterval, maxInterval));
        }
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (_time < _pending[i].Key)
                continue;
            Spawn(_pending[i].Value);
            _pending.RemoveAt(i);
        }

        if (_meteors.Count == 0 && _dust.Count == 0 && !_drewLastFrame)
            return;

        Simulate(_time);
        _drewLastFrame = _pixels.Count > 0;
        SetVerticesDirty();
    }

    /// <summary>별똥별 하나를 내보낸다. leader가 있으면 그 옆에 나란히, 조금 짧게 내보낸다.</summary>
    /// <param name="leader">앞서 나온 별똥별이다. 없으면 새 자리·방향을 고른다.</param>
    private void Spawn(Meteor leader)
    {
        var m = new Meteor { Speed = speed, Born = _time, LastDust = _time };
        if (leader != null)
        {
            m.Sign = leader.Sign;
            m.Angle = leader.Angle + Range(-0.03f, 0.03f);
            float offset = Range(14f, 30f);
            m.X0 = leader.X0 + Range(-15f, 15f) - Mathf.Sin(m.Angle) * offset * m.Sign;
            m.Y0 = leader.Y0 + Mathf.Cos(m.Angle) * offset;
            m.Length = tailLength * 0.7f;
            m.Distance = Range(minDistance, Mathf.Max(minDistance, maxDistance)) * 0.8f;
        }
        else
        {
            m.Sign = _rng.NextDouble() < 0.5 ? -1 : 1;
            m.Angle = Range(minAngle, Mathf.Max(minAngle, maxAngle)) * Mathf.Deg2Rad;
            m.Distance = Range(minDistance, Mathf.Max(minDistance, maxDistance));
            // 가는 방향 쪽에 화면이 충분히 남도록 시작 x를 고른다
            float reach = m.Distance * Mathf.Cos(m.Angle) * 0.7f;
            float span = Mathf.Max(0f, designWidth - 40f - reach);
            m.X0 = m.Sign > 0 ? 20f + Range(0f, span) : 20f + reach + Range(0f, span);
            m.Y0 = Range(minStartY, Mathf.Max(minStartY, maxStartY));
            m.Length = tailLength;
            if (_rng.NextDouble() < pairChance)
                _pending.Add(new KeyValuePair<float, Meteor>(_time + Range(0.15f, 0.35f), m));
        }
        m.Dx = m.Sign * Mathf.Cos(m.Angle);
        m.Dy = Mathf.Sin(m.Angle);
        _meteors.Add(m);
    }

    /// <summary>지금 시각의 별똥별·불티 모양을 칸 단위로 계산해 _pixels에 담는다.</summary>
    /// <param name="now">켜진 뒤 흐른 시간(초)이다.</param>
    private void Simulate(float now)
    {
        _pixels.Clear();

        for (int i = _meteors.Count - 1; i >= 0; i--)
        {
            var m = _meteors[i];
            float t = now - m.Born, traveled = t * m.Speed, progress = traveled / m.Distance;
            if (progress >= 1f)
            {
                _meteors.RemoveAt(i);
                continue;
            }

            float fade = Mathf.Min(1f, t / FADE_IN_SEC)
                       * (progress > BURN_OUT_FROM ? 1f - (progress - BURN_OUT_FROM) / (1f - BURN_OUT_FROM) : 1f);
            float hx = m.X0 + m.Dx * traveled, hy = m.Y0 + m.Dy * traveled;
            float tail = Mathf.Min(m.Length, traveled);
            DrawTail(m, hx, hy, tail, fade);
            DrawHead(hx, hy, fade, progress);

            if (dust && fade > 0.3f)
            {
                while (now - m.LastDust > DUST_EVERY)
                {
                    m.LastDust += DUST_EVERY;
                    float back = Range(0f, 3f), side = Range(-1.5f, 1.5f);
                    _dust.Add(new Dust
                    {
                        X = hx - m.Dx * back - m.Dy * side,
                        Y = hy - m.Dy * back + m.Dx * side,
                        Vx = m.Dx * m.Speed * 0.04f,
                        Vy = m.Dy * m.Speed * 0.04f + 3f,
                        Born = now,
                        Life = Range(0.3f, 0.8f),
                        Alpha = Range(0.5f, 0.9f) * fade,
                        Phase = Range(0f, 6f),
                    });
                }
            }
            else
            {
                m.LastDust = now;
            }
        }

        for (int i = _dust.Count - 1; i >= 0; i--)
        {
            var p = _dust[i];
            float age = now - p.Born;
            if (age >= p.Life)
            {
                _dust[i] = _dust[_dust.Count - 1];
                _dust.RemoveAt(_dust.Count - 1);
                continue;
            }
            if (Mathf.Sin(age * 28f + p.Phase) < -0.35f)
                continue; // 깜빡
            Put(p.X + p.Vx * age, p.Y + p.Vy * age, p.Alpha * Mathf.Pow(1f - age / p.Life, 1.2f));
        }
    }

    /// <summary>꼬리를 그린다. 머리 쪽은 굵고(3칸) 밝게, 뒤로 갈수록 가늘고(1칸) 흐리게.</summary>
    private void DrawTail(Meteor m, float hx, float hy, float tail, float fade)
    {
        float tx = hx - m.Dx * tail, ty = hy - m.Dy * tail;
        int xMin = Mathf.FloorToInt(Mathf.Min(hx, tx)) - 3, xMax = Mathf.CeilToInt(Mathf.Max(hx, tx)) + 3;
        int yMin = Mathf.FloorToInt(Mathf.Min(hy, ty)) - 3, yMax = Mathf.CeilToInt(Mathf.Max(hy, ty)) + 3;
        for (int y = yMin; y <= yMax; y++)
        {
            for (int x = xMin; x <= xMax; x++)
            {
                float rx = x + 0.5f - hx, ry = y + 0.5f - hy;
                float behind = -(rx * m.Dx + ry * m.Dy);          // 머리에서 뒤로 떨어진 거리
                float across = Mathf.Abs(-rx * m.Dy + ry * m.Dx); // 꼬리 가운데 선에서 옆으로 떨어진 거리
                if (behind < -0.5f || behind > tail)
                    continue;
                float k = 1f - Mathf.Max(0f, behind) / m.Length;  // 1 = 머리, 0 = 꼬리 끝
                float core = across <= 0.6f ? Mathf.Pow(k, 1.3f) : 0f;
                float glow = across <= 0.6f + 1.2f * Mathf.Pow(k, 2.2f) ? 0.45f * Mathf.Pow(k, 1.8f) : 0f;
                Put(x, y, Mathf.Max(core, glow) * fade);
            }
        }
    }

    /// <summary>머리를 밝은 + 모양으로 그리고, 타 없어지기 직전에는 팔을 늘려 번쩍이게 한다.</summary>
    private void DrawHead(float hx, float hy, float fade, float progress)
    {
        float x = Mathf.Floor(hx), y = Mathf.Floor(hy);
        Put(x, y, fade);
        Put(x + 1, y, 0.7f * fade); Put(x - 1, y, 0.7f * fade);
        Put(x, y + 1, 0.7f * fade); Put(x, y - 1, 0.7f * fade);

        if (!flare || progress <= 0.5f || progress >= 0.75f)
            return;
        float f = Mathf.Sin(Mathf.PI * (progress - 0.5f) / 0.25f);
        Put(x + 2, y, 0.5f * f); Put(x - 2, y, 0.5f * f);
        Put(x, y + 2, 0.5f * f); Put(x, y - 2, 0.5f * f);
        Put(x + 1, y + 1, 0.3f * f); Put(x - 1, y - 1, 0.3f * f);
        Put(x + 1, y - 1, 0.3f * f); Put(x - 1, y + 1, 0.3f * f);
    }

    /// <summary>칸 하나를 켠다. 이미 더 밝게 켜져 있으면 그대로 둔다.</summary>
    private void Put(float fx, float fy, float alpha)
    {
        int x = Mathf.FloorToInt(fx), y = Mathf.FloorToInt(fy);
        if (alpha <= 0f || x < 0 || y < 0 || x >= designWidth || y >= designHeight)
            return;
        int key = y * designWidth + x;
        if (!_pixels.TryGetValue(key, out float old) || old < alpha)
            _pixels[key] = alpha;
    }

    /// <summary>투명도를 가장 가까운 단계로 맞춘다. 아주 흐리면 0(안 그림).</summary>
    private static float Quantize(float alpha)
    {
        if (alpha < 0.07f)
            return 0f;
        float best = ALPHA_LEVELS[0];
        foreach (float level in ALPHA_LEVELS)
            if (Mathf.Abs(level - alpha) < Mathf.Abs(best - alpha))
                best = level;
        return best;
    }

    /// <summary>켜진 칸마다 1칸 크기 사각형을 만든다.</summary>
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (_pixels.Count == 0)
            return;

        Rect r = rectTransform.rect;
        float cw = r.width / designWidth, ch = r.height / designHeight;
        Color32 baseColor = color;
        foreach (var pair in _pixels)
        {
            float a = Quantize(pair.Value);
            if (a <= 0f)
                continue;
            int x = pair.Key % designWidth, y = pair.Key / designWidth;
            float left = r.xMin + x * cw, top = r.yMax - y * ch;
            Color32 c = baseColor;
            c.a = (byte)Mathf.RoundToInt(baseColor.a * a);

            int start = vh.currentVertCount;
            vh.AddVert(new Vector3(left, top - ch), c, Vector4.zero);
            vh.AddVert(new Vector3(left, top), c, Vector4.zero);
            vh.AddVert(new Vector3(left + cw, top), c, Vector4.zero);
            vh.AddVert(new Vector3(left + cw, top - ch), c, Vector4.zero);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start + 2, start + 3, start);
        }
    }

    /// <summary>min 이상 max 미만의 랜덤 값을 돌려준다.</summary>
    private float Range(float min, float max)
    {
        return min + (max - min) * (float)_rng.NextDouble();
    }
}
