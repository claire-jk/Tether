using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tether.Boss;
using Tether.Visual;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 把三個角色的綁骨外觀接到目前開啟的場景，小怪則接到它的 Prefab。
/// 可以重複執行：已經接過的角色只更新引用，手動調過的大小等數值不會被蓋掉。
/// </summary>
public static class CharacterVisualSetup
{
    const string Root = "Assets/Characters";
    static readonly string[] Names = { "Penelope", "Nora", "Boss", Minion };
    const string Minion = "TrashZombie";
    const string MinionPrefab = "Assets/Prefabs/BossMechanics/Minion.prefab";

    static string Psb(string name) => $"{Root}/{name}/{name}.psb";

    [MenuItem("Tether/角色動畫/一鍵全部：綁骨 → 動畫 → 接到目前場景", priority = 0)]
    static void DoAll()
    {
        if (!Process(Names)) return;
        WireMinion();
        Wire();
    }

    [MenuItem("Tether/角色動畫/只處理小怪：綁骨 → 動畫 → 接到 Minion Prefab", priority = 1)]
    static void DoMinion()
    {
        if (Process(Minion)) WireMinion();
    }

    static bool Process(params string[] names)
    {
        foreach (string name in names)
        {
            try
            {
                EditorUtility.DisplayProgressBar("角色外觀", $"處理 {name}…", (float)Array.IndexOf(names, name) / names.Length);
                CharacterRigApplier.Apply(Psb(name));
                CharacterClipBuilder.Build(Psb(name));
            }
            catch (Exception e)
            {
                Debug.LogError($"[角色外觀] {name} 處理失敗：{e.Message}\n{e.StackTrace}");
                return false;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
        return true;
    }

    /// <summary>小怪是執行時才生成的，所以外觀接在 Prefab 上，不需要存場景。</summary>
    static void WireMinion()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(MinionPrefab);
        try
        {
            if (!Attach<MinionRigVisual>(root, Minion, 1, 0.08f, useUndo: false)) return;
            PrefabUtility.SaveAsPrefabAsset(root, MinionPrefab);
            Debug.Log("[角色外觀] 小怪已接到 Minion.prefab");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    [MenuItem("Tether/角色動畫/接到目前場景的角色")]
    static void Wire()
    {
        if (Application.isPlaying)
        {
            Debug.LogError("[角色外觀] 請先停止播放再執行");
            return;
        }

        var done = new List<string>();
        var player = Object.FindAnyObjectByType<PlayerController>(FindObjectsInactive.Include);
        var partner = Object.FindAnyObjectByType<PartnerController>(FindObjectsInactive.Include);
        var boss = Object.FindAnyObjectByType<BossController>(FindObjectsInactive.Include);

        if (player != null && Attach<PlayerRigVisual>(player.gameObject, "Penelope", 3, 0f)) done.Add("佩妮洛普");
        if (partner != null && Attach<PartnerRigVisual>(partner.gameObject, "Nora", 2, 0f))
        {
            done.Add("諾拉");
            LowerFollowOffset(partner);
        }
        if (boss != null && Attach<BossRigVisual>(boss.gameObject, "Boss", 1, 0.08f)) done.Add("老卡爾");

        if (done.Count == 0)
        {
            Debug.LogError("[角色外觀] 場景裡沒有接到任何角色");
            return;
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Debug.Log($"[角色外觀] 已接上：{string.Join("、", done)}。確認沒問題後請存檔場景。");
    }

    static bool Attach<T>(GameObject target, string character, int sortingOrder, float flipDuration, bool useUndo = true) where T : RigVisual
    {
        string path = CharacterClipBuilder.RigSetPath(Psb(character));
        var set = AssetDatabase.LoadAssetAtPath<CharacterRigSet>(path);
        if (set == null)
        {
            Debug.LogError($"[角色外觀] 找不到 {path}，請先執行「產生選取角色的動畫」");
            return false;
        }

        var visual = target.GetComponent<T>();
        bool isNew = visual == null;
        if (isNew) visual = useUndo ? Undo.AddComponent<T>(target) : target.AddComponent<T>();

        var source = target.GetComponent<SpriteRenderer>();
        SpriteRenderer[] others = target.GetComponentsInChildren<SpriteRenderer>(true).Where(r => r != source).ToArray();

        var so = new SerializedObject(visual);
        so.FindProperty("rigSet").objectReferenceValue = set;
        so.FindProperty("sourceRenderer").objectReferenceValue = source;
        SerializedProperty list = so.FindProperty("placeholders");
        list.arraySize = others.Length;
        for (int i = 0; i < others.Length; i++)
            list.GetArrayElementAtIndex(i).objectReferenceValue = others[i];

        if (isNew)
        {
            so.FindProperty("sortingOrder").intValue = sortingOrder;
            so.FindProperty("flipDuration").floatValue = flipDuration;
            var box = target.GetComponent<BoxCollider2D>();
            if (box != null)
                so.FindProperty("footOffset").floatValue = box.offset.y - box.size.y * 0.5f;
        }
        so.ApplyModifiedProperties();
        return true;
    }

    /// <summary>原本的夥伴是飄在主角上方的圖；諾拉要站在地上，所以把跟隨高度歸零。</summary>
    static void LowerFollowOffset(PartnerController partner)
    {
        var so = new SerializedObject(partner);
        SerializedProperty offset = so.FindProperty("followOffset");
        if (offset == null || Mathf.Approximately(offset.vector3Value.y, 0f)) return;
        Vector3 value = offset.vector3Value;
        Debug.Log($"[角色外觀] 諾拉的跟隨高度由 {value.y} 改為 0（站在地面）");
        value.y = 0f;
        offset.vector3Value = value;
        so.ApplyModifiedProperties();
    }
}
