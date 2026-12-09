using UnityEngine;

internal enum MonsterPatternMark
{
    Arrow, Snow, Snowball, Yarn, MeteorTile, Meteor, SpeedItem, Ball
}

/// <summary>패턴 테스트의 방향, 눈, 눈덩이와 라운드 기믹 (털실 · 유성 · 가속 아이템 · 공)을 그리는 공유 스프라이트다.</summary>
internal static class MonsterPatternVisuals
{
    private const int Size = 16;
    private static readonly Sprite[] Sprites = new Sprite[(int)MonsterPatternMark.Ball + 1];
    private static readonly string[] YarnPixels =
    {
        "................",
        ".....dddddd.....",
        "...ddrrrrrrdd...",
        "..drrhhrrrrrrd..",
        ".drrhrrddhhhrrd.",
        ".drhrddrrrddhrd.",
        ".drhdrrrrdrrhrd.",
        ".drrdrrhhdrrhrd.",
        ".drdrrhddrrhrrd.",
        ".drrdhrrrdhrrrd.",
        ".drrhrddhrrrrrd.",
        "..drrhrrrhhrrd..",
        "...ddrhhhrrdd...",
        "..drrdddddd.....",
        ".dhdd...........",
        "..dd............",
    };
    /// <summary>가속 아이템 — 번개 (d 테두리 · y 노랑 · h 밝은 빛)</summary>
    private static readonly string[] SpeedItemPixels =
    {
        "........dddd....",
        ".......dhyyyd...",
        "......dhyyyd....",
        "......dhyyyd....",
        ".....dhyyyd.....",
        ".....dhyydddd...",
        "....dhyyyyyyyd..",
        "...dhyyyyyyyd...",
        "...dyyyyyyyd....",
        "....dddyyyd.....",
        "......dyyd......",
        "......dyd.......",
        ".....dyyd.......",
        ".....dyd........",
        "....dyd.........",
        ".....d..........",
    };

    /// <summary>공 — 축구공 (d 테두리 · w 흰 면 · h 밝은 빛 · g 그늘 · p 검은 무늬)</summary>
    private static readonly string[] BallPixels =
    {
        "................",
        "................",
        ".....dddddd.....",
        "....dhwppwwd....",
        "...dhwppppwwd...",
        "..dpwwwppwwwpd..",
        "..dppwwwwwwppd..",
        "..dpwwwppwwwgd..",
        "..dwwwppppwwgd..",
        "..dwwwppppwggd..",
        "..dpwwwppwwgpd..",
        "...dpwwwwwgpd...",
        "....dwwppggd....",
        ".....dddddd.....",
        "................",
        "................",
    };

    public static SpriteRenderer Create(Transform parent, MonsterPatternMark mark, int sortingOrder)
    {
        var marker = new GameObject(mark.ToString(), typeof(SpriteRenderer));
        marker.transform.SetParent(parent, false);
        var renderer = marker.GetComponent<SpriteRenderer>();
        renderer.sprite = GetSprite(mark);
        renderer.sortingOrder = sortingOrder;
        return renderer;
    }

    private static Sprite GetSprite(MonsterPatternMark mark)
    {
        int index = (int)mark;
        if (Sprites[index] != null)
            return Sprites[index];

        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            name = mark.ToString(),
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave
        };
        var pixels = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
                pixels[y * Size + x] = Pixel(mark, x, y);
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), Size);
        sprite.hideFlags = HideFlags.DontSave;
        Sprites[index] = sprite;
        return sprite;
    }

    private static Color32 Pixel(MonsterPatternMark mark, int x, int y)
    {
        if (mark == MonsterPatternMark.Yarn)
        {
            return YarnPixels[Size - 1 - y][x] switch
            {
                'd' => new Color32(91, 22, 30, 255),
                'r' => new Color32(192, 38, 43, 255),
                'h' => new Color32(255, 105, 88, 255),
                _ => default,
            };
        }
        if (mark == MonsterPatternMark.SpeedItem)
        {
            return SpeedItemPixels[Size - 1 - y][x] switch
            {
                'd' => new Color32(74, 44, 0, 255),
                'y' => new Color32(255, 204, 51, 255),
                'h' => new Color32(255, 246, 179, 255),
                _ => default,
            };
        }
        if (mark == MonsterPatternMark.Ball)
        {
            return BallPixels[Size - 1 - y][x] switch
            {
                'd' => new Color32(38, 40, 52, 255),
                'w' => new Color32(240, 240, 232, 255),
                'h' => new Color32(255, 255, 255, 255),
                'g' => new Color32(186, 192, 208, 255),
                'p' => new Color32(52, 54, 66, 255),
                _ => default,
            };
        }
        if (mark == MonsterPatternMark.MeteorTile)
        {
            int edge = Mathf.Min(Mathf.Min(x, y), Mathf.Min(Size - 1 - x, Size - 1 - y));
            return edge >= 1 ? new Color32(255, 255, 255, edge == 1 ? (byte)255 : (byte)104) : default;
        }
        if (mark == MonsterPatternMark.Meteor)
        {
            int headX = x - 6;
            int headY = y - 4;
            int headDistance = headX * headX + headY * headY;
            if (headDistance <= 12)
                return headDistance <= 4 ? new Color32(255, 248, 199, 255) : new Color32(255, 177, 45, 255);
            int tailWidth = 3 - (y - 4) / 4;
            return y >= 5 && Mathf.Abs(x - 6 - (y - 4) / 2) <= tailWidth
                ? new Color32(255, 99, 28, 210) : default;
        }

        int dy = Mathf.Abs(y * 2 - 15);
        if (mark == MonsterPatternMark.Arrow)
        {
            bool inArrow = (x >= 2 && x <= 9 && dy <= 3) ||
                (x >= 8 && x <= 13 && dy <= (14 - x) * 2);
            return inArrow ? new Color32(255, 255, 255, 255) : default;
        }
        if (mark == MonsterPatternMark.Snow)
        {
            if (x == 0 || y == 0 || x == 15 || y == 15)
                return default;
            return (x + y * 3) % 7 == 0
                ? new Color32(255, 255, 255, 230) : new Color32(177, 224, 250, 175);
        }
        int dx = x * 2 - 15;
        if (dx * dx + dy * dy > 185)
            return default;
        return y < 5 || x > 11 ? new Color32(151, 209, 244, 255) : new Color32(238, 251, 255, 255);
    }
}
