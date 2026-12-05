using UnityEngine;

internal enum MonsterPatternMark
{
    Arrow, Snow, Snowball
}

/// <summary>패턴 테스트의 방향, 눈, 눈덩이를 그리는 공유 스프라이트다.</summary>
internal static class MonsterPatternVisuals
{
    private const int Size = 16;
    private static readonly Sprite[] Sprites = new Sprite[3];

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
