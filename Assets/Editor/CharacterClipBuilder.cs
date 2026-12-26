using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tether.Visual;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把 .anims.json（anim.py 產生）轉成 AnimationClip，存到角色資料夾的 Animations/。
/// 用法：先套用角色綁骨，再選取 .psb（或 .anims.json），執行 Tether > 角色動畫 > 產生選取角色的動畫。
/// 會覆蓋同名 AnimationClip 的曲線，但保留檔案本身（Animator 的引用不會斷）與動畫事件。
/// 同時產生 <角色>_RigSet.asset（Prefab、動作、腳底與槍口位置），遊戲中的角色外觀元件只需要引用它。
/// </summary>
public static class CharacterClipBuilder
{
    // 欄位名稱對應 .claude/skills/character-rig/scripts/anim.py 的輸出
    [Serializable]
    class AnimFile
    {
        public int version;
        public string name;
        public float frameRate;
        public float pixelsPerUnit;
        public float displayScale;       // 角色之間的身高比例
        public string rootBone;
        public float rootHeight;         // 像素：靜止時根骨骼離腳底的高度
        public float bodyHeight;         // 像素：腳底到頭頂
        public string[] hidden;          // 平常不顯示的圖層
        public string muzzleBone;
        public float muzzleX, muzzleY;   // 像素：槍口在該骨骼座標內的位置
        public float hurtCenterY, hurtWidth, hurtHeight;   // 像素：方框受擊範圍
        public Point[] outline;          // 貼合外型的受擊外框
        public Clip[] clips;
    }

    [Serializable]
    class Point
    {
        public string bone;
        public float x, y;   // 像素，該骨骼座標
    }

    [Serializable]
    class Clip
    {
        public string name;
        public float seconds;
        public bool loop;
        public float speed;      // 走跑對齊地面的速度（unit/s）
        public bool additive;    // 疊加動作（後座力）：以第一格為基準
        public Layer[] layers;   // 平常隱藏的圖層何時顯示（閉眼）
        public Track[] tracks;
    }

    [Serializable]
    class Track
    {
        public string bone;
        public Key[] rot;    // 度，相對靜止姿勢
        public Key[] x, y;   // 像素，相對靜止位置（父骨骼座標）
    }

    [Serializable]
    class Layer
    {
        public string layer;
        public Key[] keys;   // v：1 顯示、0 隱藏
    }

    [Serializable]
    class Key
    {
        public float t, v, s;   // 秒、值、斜率
    }

    const string Menu = "Tether/角色動畫/產生選取角色的動畫";
    const string AnimExt = ".anims.json";

    [MenuItem(Menu)]
    static void BuildSelected()
    {
        foreach (string psb in SelectedPsbs())
        {
            try
            {
                Build(psb);
            }
            catch (Exception e)
            {
                Debug.LogError($"[角色動畫] {psb} 產生失敗：{e.Message}\n{e.StackTrace}");
            }
        }
    }

    [MenuItem(Menu, true)]
    static bool CanBuildSelected() => SelectedPsbs().Count > 0;

    static List<string> SelectedPsbs() => Selection.objects
        .Select(AssetDatabase.GetAssetPath)
        .Where(p => !string.IsNullOrEmpty(p))
        .Select(p => p.EndsWith(AnimExt, StringComparison.OrdinalIgnoreCase) ? p.Substring(0, p.Length - AnimExt.Length) + ".psb" : p)
        .Where(p => p.EndsWith(".psb", StringComparison.OrdinalIgnoreCase) && File.Exists(p) && File.Exists(Path.ChangeExtension(p, null) + AnimExt))
        .Distinct().ToList();

    public static string RigSetPath(string psbPath)
    {
        string name = Path.GetFileNameWithoutExtension(psbPath);
        return $"{Path.GetDirectoryName(psbPath).Replace('\\', '/')}/Animations/{name}_RigSet.asset";
    }

    public static void Build(string psbPath)
    {
        var file = JsonUtility.FromJson<AnimFile>(File.ReadAllText(Path.ChangeExtension(psbPath, null) + AnimExt));
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(psbPath);
        var importer = AssetImporter.GetAtPath(psbPath) as UnityEditor.U2D.PSD.PSDImporter;
        if (prefab == null || importer == null)
            throw new InvalidOperationException("PSB 沒有產生角色 Prefab，請先執行 Tether > 角色綁骨 > 套用選取的角色");

        Transform root = prefab.transform;
        var bones = new Dictionary<string, Transform>();
        foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (t != root && !bones.ContainsKey(t.name))
                bones.Add(t.name, t);
        }

        string[] missing = file.clips.SelectMany(c => c.tracks).Select(t => t.bone).Distinct().Where(b => !bones.ContainsKey(b)).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException("角色 Prefab 內找不到骨骼（是否尚未套用綁骨？）：" + string.Join("、", missing));

        string folder = Path.GetDirectoryName(psbPath).Replace('\\', '/');
        if (!AssetDatabase.IsValidFolder(folder + "/Animations"))
            AssetDatabase.CreateFolder(folder, "Animations");

        var entries = new List<CharacterRigSet.Entry>();
        foreach (Clip src in file.clips)
        {
            string path = $"{folder}/Animations/{file.name}_{src.name}.anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            bool isNew = clip == null;
            if (isNew)
                clip = new AnimationClip();
            clip.ClearCurves();
            clip.frameRate = file.frameRate;

            foreach (Track track in src.tracks)
            {
                Transform bone = bones[track.bone];
                string bonePath = AnimationUtility.CalculateTransformPath(bone, root);
                if (HasKeys(track.rot))
                {
                    SetCurve(clip, bonePath, "localEulerAnglesRaw.x", Constant(0f, src.seconds));
                    SetCurve(clip, bonePath, "localEulerAnglesRaw.y", Constant(0f, src.seconds));
                    SetCurve(clip, bonePath, "localEulerAnglesRaw.z", Curve(track.rot, bone.localEulerAngles.z, 1f));
                }

                if (HasKeys(track.x) || HasKeys(track.y))
                {
                    float unit = 1f / importer.spritePixelsPerUnit;
                    Vector3 rest = bone.localPosition;
                    SetCurve(clip, bonePath, "m_LocalPosition.x", HasKeys(track.x) ? Curve(track.x, rest.x, unit) : Constant(rest.x, src.seconds));
                    SetCurve(clip, bonePath, "m_LocalPosition.y", HasKeys(track.y) ? Curve(track.y, rest.y, unit) : Constant(rest.y, src.seconds));
                    SetCurve(clip, bonePath, "m_LocalPosition.z", Constant(rest.z, src.seconds));
                }
            }

            foreach (Layer layer in src.layers ?? Array.Empty<Layer>())
            {
                if (!bones.TryGetValue(layer.layer, out Transform sprite))
                    throw new InvalidOperationException($"角色 Prefab 內找不到圖層：{layer.layer}");
                var curve = new AnimationCurve(layer.keys.Select(k => new Keyframe(k.t, k.v, float.PositiveInfinity, float.PositiveInfinity)).ToArray());
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(sprite, root), typeof(SpriteRenderer), "m_Enabled"), curve);
            }

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = src.loop;
            settings.startTime = 0f;
            settings.stopTime = src.seconds;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            if (isNew)
                AssetDatabase.CreateAsset(clip, path);
            else
                EditorUtility.SetDirty(clip);
            if (src.additive)
                AnimationUtility.SetAdditiveReferencePose(clip, clip, 0f);
            entries.Add(new CharacterRigSet.Entry { name = src.name, clip = clip, speed = src.speed });
        }

        string setPath = RigSetPath(psbPath);
        var set = AssetDatabase.LoadAssetAtPath<CharacterRigSet>(setPath);
        bool newSet = set == null;
        if (newSet)
            set = ScriptableObject.CreateInstance<CharacterRigSet>();
        float ppu = importer.spritePixelsPerUnit;
        set.prefab = prefab;
        set.displayScale = file.displayScale > 0f ? file.displayScale : 1f;
        set.rootBone = file.rootBone;
        set.rootHeight = file.rootHeight / ppu;
        set.bodyHeight = file.bodyHeight / ppu;
        set.muzzleBone = file.muzzleBone;
        set.muzzleOffset = new Vector2(file.muzzleX, file.muzzleY) / ppu;
        set.hurtCenterY = file.hurtCenterY / ppu;
        set.hurtSize = new Vector2(file.hurtWidth, file.hurtHeight) / ppu;
        set.hurtOutline = (file.outline ?? Array.Empty<Point>())
            .Select(p => new CharacterRigSet.OutlinePoint { bone = p.bone, point = new Vector2(p.x, p.y) / ppu }).ToArray();
        set.hiddenLayers = file.hidden ?? Array.Empty<string>();
        set.clips = entries.ToArray();
        if (newSet)
            AssetDatabase.CreateAsset(set, setPath);
        else
            EditorUtility.SetDirty(set);

        AssetDatabase.SaveAssets();
        Debug.Log($"[角色動畫] {file.name} 完成：{string.Join("、", file.clips.Select(c => c.name))}");
    }

    static bool HasKeys(Key[] keys) => keys != null && keys.Length > 0;

    static AnimationCurve Curve(Key[] keys, float rest, float scale) =>
        new AnimationCurve(keys.Select(k => new Keyframe(k.t, rest + k.v * scale, k.s * scale, k.s * scale)).ToArray());

    static AnimationCurve Constant(float value, float seconds) => AnimationCurve.Constant(0f, seconds, value);

    static void SetCurve(AnimationClip clip, string path, string property, AnimationCurve curve) =>
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), property), curve);
}
