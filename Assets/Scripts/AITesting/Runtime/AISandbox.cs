#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using Tether.Core;
using UnityEngine;

namespace Tether.AITesting
{
    /// <summary>
    /// AI 測試用的獨立場地：在遠離 Boss 戰場的位置生成地板、左右牆與一個高台。
    /// 地形使用專案既有的 Tag（Ground / Wall）與 Layer（Ground），
    /// 讓角色著地、子彈撞牆、夥伴球碰地形等規則走和正式場景相同的判定。
    ///
    ///   左牆                                         右牆
    ///    |      [高台 x:-15～-9, 頂面 y=+3]             |
    ///    |                                              |
    ///    |__________________ 地板 頂面 y=0 ______________|
    ///   x=-20                 x=0 (出生點)            x=+20
    /// </summary>
    public class AISandbox
    {
        public static readonly Vector2 DefaultOrigin = new Vector2(2000f, 0f);

        public const float HalfWidth = 20f;
        public const float PlatformLeft = -15f;
        public const float PlatformRight = -9f;
        public const float PlatformTop = 3f;

        private static Sprite whiteSprite;

        public static Sprite WhiteSprite
        {
            get
            {
                if (whiteSprite == null)
                {
                    Texture2D tex = Texture2D.whiteTexture;
                    whiteSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width);
                    whiteSprite.name = "AI_WhiteSprite";
                }
                return whiteSprite;
            }
        }

        public Vector2 Origin { get; private set; }
        public GameObject Root { get; private set; }

        public float FloorTopY => Origin.y;
        public float LeftWallInnerX => Origin.x - HalfWidth + 0.5f;
        public float RightWallInnerX => Origin.x + HalfWidth - 0.5f;

        /// <summary>出生點：地板中央上方。</summary>
        public Vector2 SpawnPoint => Origin + new Vector2(0f, 1.2f);

        /// <summary>高台右緣頂面（測試土狼時間）。</summary>
        public Vector2 PlatformRightEdgeTop => Origin + new Vector2(PlatformRight, PlatformTop);

        public Vector2 PlatformCenterTop => Origin + new Vector2((PlatformLeft + PlatformRight) * 0.5f, PlatformTop);

        private readonly List<GameObject> tracked = new List<GameObject>();

        public static AISandbox Build(Vector2 origin)
        {
            AISandbox s = new AISandbox { Origin = origin };
            s.Root = new GameObject("[AI_Sandbox]");
            s.Root.transform.position = origin;

            Color floorColor = new Color(0.35f, 0.35f, 0.4f, 1f);
            Color wallColor = new Color(0.25f, 0.25f, 0.3f, 1f);

            s.CreateBlock("AI_Floor", origin + new Vector2(0f, -0.5f), new Vector2(HalfWidth * 2f + 2f, 1f), "Ground", floorColor);
            s.CreateBlock("AI_WallLeft", origin + new Vector2(-HalfWidth, 7f), new Vector2(1f, 16f), "Wall", wallColor);
            s.CreateBlock("AI_WallRight", origin + new Vector2(HalfWidth, 7f), new Vector2(1f, 16f), "Wall", wallColor);
            s.CreateBlock(
                "AI_Platform",
                origin + new Vector2((PlatformLeft + PlatformRight) * 0.5f, PlatformTop - 0.5f),
                new Vector2(PlatformRight - PlatformLeft, 1f),
                "Ground",
                floorColor);

            Physics2D.SyncTransforms();
            return s;
        }

        /// <summary>生成一個靜態地形方塊（Tag + Ground 圖層 + BoxCollider2D + 外觀）。</summary>
        public GameObject CreateBlock(string name, Vector2 center, Vector2 size, string tag, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(Root != null ? Root.transform : null, true);
            go.transform.position = center;
            AITestContext.TrySetTag(go, tag);
            int groundLayer = LayerMask.NameToLayer("Ground");
            if (groundLayer >= 0) go.layer = groundLayer;
            BoxCollider2D col = go.AddComponent<BoxCollider2D>();
            col.size = size;
            AddVisual(go, size, color, -5);
            tracked.Add(go);
            return go;
        }

        /// <summary>為物件加上單色方塊外觀（子物件，不影響碰撞體縮放）。</summary>
        public static void AddVisual(GameObject owner, Vector2 size, Color color, int sortingOrder = 0)
        {
            GameObject visual = new GameObject("Visual");
            visual.transform.SetParent(owner.transform, false);
            visual.transform.localScale = new Vector3(size.x, size.y, 1f);
            SpriteRenderer sr = visual.AddComponent<SpriteRenderer>();
            sr.sprite = WhiteSprite;
            sr.color = color;
            sr.sortingOrder = sortingOrder;
        }

        public void Track(GameObject go)
        {
            if (go != null) tracked.Add(go);
        }

        /// <summary>
        /// 沙盒不在固定鏡頭範圍內：停用專案的鏡頭腳本，改由 AI 跟隨操控角色，
        /// 讓測試過程在畫面上可被觀察（也讓游標換算維持在畫面內）。
        /// </summary>
        public void TakeOverCamera(Transform follow)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            CameraShakeAndTilt shake = cam.GetComponent<CameraShakeAndTilt>();
            if (shake != null) shake.enabled = false;
            CameraVerticalLook look = cam.GetComponent<CameraVerticalLook>();
            if (look != null) look.enabled = false;

            AISandboxCameraFollow f = cam.GetComponent<AISandboxCameraFollow>();
            if (f == null) f = cam.gameObject.AddComponent<AISandboxCameraFollow>();
            f.target = follow;
            f.fallbackCenter = Origin + new Vector2(0f, 3f);
            f.SnapNow();
        }
    }

    /// <summary>沙盒期間的簡易鏡頭跟隨。</summary>
    public class AISandboxCameraFollow : MonoBehaviour
    {
        public Transform target;
        public Vector2 fallbackCenter;
        public Vector2 offset = new Vector2(0f, 2f);

        public void SnapNow()
        {
            Vector2 p = target != null ? (Vector2)target.position + offset : fallbackCenter;
            transform.position = new Vector3(p.x, p.y, transform.position.z);
        }

        private void LateUpdate()
        {
            SnapNow();
        }
    }

    /// <summary>
    /// 依編碼尋找配置資源。編輯器中掃描整個專案；
    /// 開發版執行檔只能找到已被場景或 InventoryData 引用而載入的資源。
    /// </summary>
    public static class AIConfigLibrary
    {
        public static WeaponConfig FindWeapon(string weaponId)
        {
            foreach (WeaponConfig w in LoadAll<WeaponConfig>())
            {
                if (w != null && w.weaponId == weaponId) return w;
            }
            return null;
        }

        public static RemembranceConfig FindRemembrance(string remembranceId)
        {
            foreach (RemembranceConfig r in LoadAll<RemembranceConfig>())
            {
                if (r != null && r.remembranceId == remembranceId) return r;
            }
            return null;
        }

        public static List<T> LoadAll<T>() where T : ScriptableObject
        {
            List<T> list = new List<T>();
            HashSet<T> seen = new HashSet<T>();
#if UNITY_EDITOR
            string[] guids = UnityEditor.AssetDatabase.FindAssets("t:" + typeof(T).Name);
            foreach (string guid in guids)
            {
                string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                T asset = UnityEditor.AssetDatabase.LoadAssetAtPath<T>(path);
                if (asset != null && seen.Add(asset)) list.Add(asset);
            }
#endif
            foreach (T asset in Resources.FindObjectsOfTypeAll<T>())
            {
                if (asset != null && seen.Add(asset)) list.Add(asset);
            }
            return list;
        }
    }
}
#endif
