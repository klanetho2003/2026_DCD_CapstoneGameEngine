using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// CLEAR 화면(Panel_Clear)의 실패 글자 Img_Fail 을 FAILED 그림(Sprites/Clear/text_FAILED.png)으로 맞춘다.
/// 원래는 CLEAR 그림을 빨갛게 칠한 임시 이미지였다. 이미 맞으면 아무것도 하지 않는다 (에디터가 켜질 때 자동, 메뉴로도).
/// FAILED 그림은 Pixel/05_Clear/make_text_FAILED.py 가 만든다.
/// </summary>
[InitializeOnLoad]
public static class ClearFailBuilder
{
    const string PanelPath = "Assets/UI/Prefabs/Panel_Clear.prefab";
    const string SpritePath = "Assets/UI/Sprites/Clear/text_FAILED.png";

    static ClearFailBuilder()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            Apply(false);
            if (File.Exists(CaptureRequest))
            {
                File.Delete(CaptureRequest);
                Capture();
            }
        };
    }

    const string CaptureRequest = "Temp/Captures/ClearFail.request";

    /// <summary>확인용: 실패 모습(FAILED, 깃발 없음)을 1920x1080 으로 Temp/Captures/clear_fail.png 에 저장. 씬은 건드리지 않는다</summary>
    static void Capture()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UI/Prefabs/UI_Panel_Clear.prefab");
        if (prefab == null)
            return;
        Directory.CreateDirectory("Temp/Captures");
        var scene = EditorSceneManager.NewPreviewScene();
        var target = new RenderTexture(1920, 1080, 24);
        try
        {
            var camGo = new GameObject("CaptureCamera", typeof(Camera));
            SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.GetComponent<Camera>();
            cam.scene = scene;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.orthographic = true;
            cam.targetTexture = target;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var canvas = inst.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 10;
            foreach (var (name, on) in new[] { ("Img_Clear", false), ("Img_Fail", true), ("Img_Flag", false) })
            {
                var go = UIPanelInput.FindDeep(inst, name);
                if (go != null) go.SetActive(on);
            }
            Canvas.ForceUpdateCanvases();
            cam.Render();

            var prev = RenderTexture.active;
            RenderTexture.active = target;
            var tex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes("Temp/Captures/clear_fail.png", tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Debug.Log("[ClearFail] 캡처 저장: Temp/Captures/clear_fail.png");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(target);
        }
    }

    [MenuItem("Tools/Soko UI/Panels/Clear - FAILED 글자")]
    static void ApplyFromMenu() => Apply(true);

    static void Apply(bool log)
    {
        // 도트 그림 설정: Sprite, PPU 100, Point, 압축 없음, 밉맵 끔 (다른 UI 그림과 같게)
        if (AssetImporter.GetAtPath(SpritePath) is TextureImporter ti && (ti.textureType != TextureImporterType.Sprite || ti.filterMode != FilterMode.Point))
        {
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spritePixelsPerUnit = 100;
            ti.filterMode = FilterMode.Point;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.SaveAndReimport();
        }

        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PanelPath);
        if (sprite == null || prefab == null)
            return;

        var current = UIPanelInput.FindDeep(prefab, "Img_Fail");
        var currentImage = current != null ? current.GetComponent<Image>() : null;
        if (currentImage == null)
            return;
        if (currentImage.sprite == sprite && currentImage.color == Color.white)
        {
            if (log) Debug.Log("[ClearFail] 이미 FAILED 그림입니다.");
            return;
        }

        var root = PrefabUtility.LoadPrefabContents(PanelPath);
        try
        {
            var image = UIPanelInput.FindDeep(root, "Img_Fail").GetComponent<Image>();
            image.sprite = sprite;
            image.color = Color.white; // 그림 자체가 빨강 (칠하지 않음)
            image.SetNativeSize();
            PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
            Debug.Log("[ClearFail] Panel_Clear/Img_Fail 을 FAILED 그림으로 바꿨습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
