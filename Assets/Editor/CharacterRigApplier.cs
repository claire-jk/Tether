using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.U2D.Animation;
using UnityEditor.U2D.PSD;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using UnityEngine.U2D;

/// <summary>
/// 把 character-rig 流程產生的 .rig.json（骨骼、網格、權重）寫入同名 .psb。
/// 用法：在 Project 視窗選取 .psb（或 .rig.json），執行 Tether > 角色綁骨 > 套用選取的角色。
/// 會覆蓋該 PSB 在 Skinning Editor 內的既有綁骨。
/// </summary>
public static class CharacterRigApplier
{
    // 欄位名稱對應 .claude/skills/character-rig/scripts/build_rig.py 的輸出
    [Serializable]
    class RigFile
    {
        public int version;
        public string name;
        public float pixelsPerUnit;
        public int canvasW, canvasH;
        public Bone[] bones;
        public Part[] parts;
    }

    [Serializable]
    class Bone
    {
        public string name;
        public int parent;
        public float x, y, rot, length;          // 相對父骨骼，像素／度
        public float worldX, worldY, worldRot;   // 畫布座標，左下為原點
        public float[] color;
    }

    [Serializable]
    class Part
    {
        public string layer;
        public int[] bones;
        public float[] verts;       // 畫布座標 x,y
        public int[] tris, edges;
        public int[] boneIndex;     // 每頂點 4 個，索引指向 bones
        public float[] weights;
    }

    const string Menu = "Tether/角色綁骨/套用選取的角色";
    const string RigExt = ".rig.json";

    [MenuItem(Menu)]
    static void ApplySelected()
    {
        foreach (string psb in SelectedPsbs())
        {
            try
            {
                Apply(psb);
            }
            catch (Exception e)
            {
                Debug.LogError($"[角色綁骨] {psb} 套用失敗：{e.Message}\n{e.StackTrace}");
            }
        }
    }

    [MenuItem(Menu, true)]
    static bool CanApplySelected() => SelectedPsbs().Count > 0;

    static List<string> SelectedPsbs() => Selection.objects
        .Select(AssetDatabase.GetAssetPath)
        .Where(p => !string.IsNullOrEmpty(p))
        .Select(p => p.EndsWith(RigExt, StringComparison.OrdinalIgnoreCase) ? p.Substring(0, p.Length - RigExt.Length) + ".psb" : p)
        .Where(p => p.EndsWith(".psb", StringComparison.OrdinalIgnoreCase) && File.Exists(p) && File.Exists(Path.ChangeExtension(p, null) + RigExt))
        .Distinct().ToList();

    public static void Apply(string psbPath)
    {
        var rig = JsonUtility.FromJson<RigFile>(File.ReadAllText(Path.ChangeExtension(psbPath, null) + RigExt));
        var importer = AssetImporter.GetAtPath(psbPath) as PSDImporter;
        if (importer == null)
            throw new InvalidOperationException("這個檔案不是由 PSD Importer 匯入");

        // 角色模式才有骨架；先以正確設定匯入一次，讓每個圖層都有 Sprite ID
        importer.spriteImportMode = SpriteImportMode.Multiple;
        importer.useMosaicMode = true;
        importer.useCharacterMode = true;
        if (rig.pixelsPerUnit > 0)
            importer.spritePixelsPerUnit = rig.pixelsPerUnit;
        EnsureMaxTextureSize(importer);
        // 角色在畫面上會縮小 6～7 倍，預設會挑到比螢幕還低解析度的 mipmap 而變糊
        importer.mipMapBias = MipBias;
        importer.SaveAndReimport();
        importer = (PSDImporter)AssetImporter.GetAtPath(psbPath);

        var factories = new SpriteDataProviderFactories();
        factories.Init();
        ISpriteEditorDataProvider provider = factories.GetSpriteEditorDataProviderFromObject(importer);
        provider.InitSpriteEditorDataProvider();
        var characterProvider = provider.GetDataProvider<ICharacterDataProvider>();
        var boneProvider = provider.GetDataProvider<ISpriteBoneDataProvider>();
        var meshProvider = provider.GetDataProvider<ISpriteMeshDataProvider>();
        if (characterProvider == null)
            throw new InvalidOperationException("PSD Importer 不在角色模式；若有指定 Main Skeleton 請先清除");

        CharacterData character = characterProvider.GetCharacterData();
        if (character.dimension.x != rig.canvasW || character.dimension.y != rig.canvasH)
            throw new InvalidOperationException(
                $"畫布尺寸不符（PSB {character.dimension}，rig {rig.canvasW}×{rig.canvasH}），請重新產生 rig.json");

        // 先全部檢查完再寫入，避免只套用一半
        Dictionary<string, GUID> spriteIds = provider.GetSpriteRects().ToDictionary(s => s.name, s => s.spriteID);
        string[] missing = rig.parts.Select(p => p.layer).Where(l => !spriteIds.ContainsKey(l)).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException("PSB 內找不到圖層：" + string.Join("、", missing));

        string[] boneGuids = rig.bones.Select(_ => GUID.Generate().ToString()).ToArray();
        // 重新套用時沿用同名骨骼的 GUID
        if (character.bones != null)
        {
            foreach (SpriteBone old in character.bones)
            {
                int i = Array.FindIndex(rig.bones, b => b.name == old.name);
                if (i >= 0 && !string.IsNullOrEmpty(old.guid))
                    boneGuids[i] = old.guid;
            }
        }

        character.bones = rig.bones.Select((b, i) =>
            MakeBone(b, boneGuids[i], b.parent, new Vector2(b.x, b.y), b.rot)).ToArray();

        CharacterPart[] parts = character.parts;
        for (int i = 0; i < parts.Length; i++)
        {
            CharacterPart part = parts[i];
            Part src = rig.parts.FirstOrDefault(p => spriteIds[p.layer].ToString() == part.spriteId);
            part.bones = src != null ? src.bones : Array.Empty<int>();
            parts[i] = part;
            if (src == null)
                continue;

            var id = new GUID(part.spriteId);
            Vector2 origin = part.spritePosition.position;
            boneProvider.SetBones(id, SpriteBones(rig, src, boneGuids, origin));

            var vertices = new Vertex2DMetaData[src.verts.Length / 2];
            for (int v = 0; v < vertices.Length; v++)
            {
                vertices[v] = new Vertex2DMetaData
                {
                    position = new Vector2(src.verts[v * 2], src.verts[v * 2 + 1]) - origin,
                    boneWeight = new BoneWeight
                    {
                        boneIndex0 = src.boneIndex[v * 4], weight0 = src.weights[v * 4],
                        boneIndex1 = src.boneIndex[v * 4 + 1], weight1 = src.weights[v * 4 + 1],
                        boneIndex2 = src.boneIndex[v * 4 + 2], weight2 = src.weights[v * 4 + 2],
                        boneIndex3 = src.boneIndex[v * 4 + 3], weight3 = src.weights[v * 4 + 3],
                    },
                };
            }

            var edges = new Vector2Int[src.edges.Length / 2];
            for (int e = 0; e < edges.Length; e++)
                edges[e] = new Vector2Int(src.edges[e * 2], src.edges[e * 2 + 1]);

            meshProvider.SetVertices(id, vertices);
            meshProvider.SetIndices(id, src.tris);
            meshProvider.SetEdges(id, edges);
        }

        character.parts = parts;
        characterProvider.SetCharacterData(character);
        EditorUtility.SetDirty(importer);
        provider.Apply();
        importer.SaveAndReimport();
        Debug.Log($"[角色綁骨] {psbPath} 完成：{rig.bones.Length} 根骨骼、{rig.parts.Length} 個圖層",
            AssetDatabase.LoadMainAssetAtPath(psbPath));
    }

    const float MipBias = -1f;

    /// <summary>圖集可能超過預設上限 2048（老卡爾高 4076），不調高會被縮小而變糊。</summary>
    static void EnsureMaxTextureSize(PSDImporter importer)
    {
        const int size = 4096;
        TextureImporterPlatformSettings settings = importer.GetImporterPlatformSettings(EditorUserBuildSettings.activeBuildTarget);
        if (settings.maxTextureSize >= size) return;
        settings.maxTextureSize = size;
        // 沒有平台專用設定時寫到預設設定，所有平台共用
        if (!settings.overridden) settings.name = "DefaultTexturePlatform";
        importer.SetImporterPlatformSettings(settings);
    }

    /// <summary>單一 Sprite 用到的骨骼。父骨骼不在清單內者視為根，改用 Sprite 左下角為原點的座標。</summary>
    static List<SpriteBone> SpriteBones(RigFile rig, Part part, string[] guids, Vector2 origin) =>
        part.bones.Select(index =>
        {
            Bone b = rig.bones[index];
            int parent = Array.IndexOf(part.bones, b.parent);
            return parent >= 0
                ? MakeBone(b, guids[index], parent, new Vector2(b.x, b.y), b.rot)
                : MakeBone(b, guids[index], -1, new Vector2(b.worldX, b.worldY) - origin, b.worldRot);
        }).ToList();

    static SpriteBone MakeBone(Bone b, string guid, int parent, Vector2 position, float rotation) => new SpriteBone
    {
        name = b.name,
        guid = guid,
        parentId = parent,
        position = position,
        rotation = Quaternion.Euler(0f, 0f, rotation),
        length = b.length,
        color = new Color(b.color[0], b.color[1], b.color[2], 1f),
    };
}
