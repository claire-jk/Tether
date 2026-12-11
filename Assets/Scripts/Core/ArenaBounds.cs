using UnityEngine;

namespace Tether.Core
{
    /// <summary>
    /// Boss 戰場地邊界（B1.1：寬 17.8、高 10，一個畫面，鏡頭固定）。
    ///
    /// 這是場地左右邊界的唯一來源：
    ///   1. 執行時在左右兩側生成看不見的牆（Tag = Wall），擋住角色、子彈與勾爪。
    ///   2. 每幀最後把老卡爾、佩妮洛普、諾拉夾回場內。
    ///      老卡爾的招式多半直接改 transform.position（不經物理），牆擋不住，所以要再夾一次。
    ///   3. 提供 LeftX / RightX / ClampX 給招式計算站位
    ///      （例如工坊全力運轉的「退到遠側」要站在牆內，不能站在牆上）。
    ///
    /// 場景中沒有這個元件時，含有 BossController 的場景會在載入後自動補上一個，
    /// 寬度與中心取自 CameraShakeAndTilt 的 arenaSize（預設 17.8 × 10，中心 x = 0）。
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public class ArenaBounds : MonoBehaviour
    {
        public const float DefaultWidth = 17.8f;
        public const float DefaultHeight = 10f;

        public static ArenaBounds Instance { get; private set; }

        [Header("場地尺寸（B1.1）")]
        [SerializeField] private float width = DefaultWidth;
        [SerializeField] private float height = DefaultHeight;
        [SerializeField] private float centerX = 0f;
        [Tooltip("牆的底部 y（略低於地面即可）")]
        [SerializeField] private float wallBottomY = -6f;
        [SerializeField] private float wallThickness = 1f;

        [Header("牆的外觀")]
        [Tooltip("畫出來的牆往場外延伸的寬度（碰撞只有 wallThickness）。16:9 時牆內緣剛好在畫面邊，視窗較寬時才看得到")]
        [SerializeField] private float wallVisualWidth = 4f;
        [SerializeField] private Color wallColor = new Color(0.18f, 0.16f, 0.2f, 1f);
        [SerializeField] private Color wallEdgeColor = new Color(0.55f, 0.5f, 0.45f, 1f);
        [SerializeField] private float wallEdgeWidth = 0.12f;
        [SerializeField] private int wallSortingOrder = 5;

        [Header("夾回場內")]
        [SerializeField] private bool clampBoss = true;
        [SerializeField] private bool clampPlayer = true;
        [SerializeField] private bool clampPartner = true;
        [Tooltip("無法取得碰撞體時使用的半寬")]
        [SerializeField] private float fallbackHalfExtent = 0.5f;

        private Transform bossTf;
        private Transform playerTf;
        private Transform partnerTf;
        private float nextResolveTime;

        public float Width => width;
        public float Height => height;
        public float CenterX => centerX;
        public float HalfWidth => width * 0.5f;

        /// <summary>左牆內側 x。</summary>
        public static float LeftX => Instance != null && Instance.isActiveAndEnabled
            ? Instance.centerX - Instance.HalfWidth
            : -DefaultWidth * 0.5f;

        /// <summary>右牆內側 x。</summary>
        public static float RightX => Instance != null && Instance.isActiveAndEnabled
            ? Instance.centerX + Instance.HalfWidth
            : DefaultWidth * 0.5f;

        public static float MidX => (LeftX + RightX) * 0.5f;

        /// <summary>把 x 夾在場內，並與牆保持 halfExtent 的距離。</summary>
        public static float ClampX(float x, float halfExtent = 0f)
        {
            float min = LeftX + halfExtent;
            float max = RightX - halfExtent;
            if (min > max) return MidX;
            return Mathf.Clamp(x, min, max);
        }

        /// <summary>sign &gt;= 0 取右牆、否則左牆，往場內退 inset。</summary>
        public static float WallStandX(float sign, float inset)
        {
            return sign >= 0f ? RightX - inset : LeftX + inset;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureForBossScene()
        {
            if (Instance != null) return;
            if (FindAnyObjectByType<ArenaBounds>() != null) return;
            if (FindAnyObjectByType<Tether.Boss.BossController>() == null) return;

            GameObject go = new GameObject("[ArenaBounds]");
            ArenaBounds bounds = go.AddComponent<ArenaBounds>();
            CameraShakeAndTilt cam = FindAnyObjectByType<CameraShakeAndTilt>();
            if (cam != null)
            {
                bounds.width = cam.ArenaSize.x;
                bounds.height = cam.ArenaSize.y;
            }
            bounds.BuildWalls();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            if (transform.childCount == 0) BuildWalls();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void BuildWalls()
        {
            if (transform.Find("ArenaWall_Left") != null) return;
            CreateWall("ArenaWall_Left", LeftX - wallThickness * 0.5f);
            CreateWall("ArenaWall_Right", RightX + wallThickness * 0.5f);
        }

        private void CreateWall(string wallName, float x)
        {
            GameObject wall = new GameObject(wallName);
            wall.transform.SetParent(transform, false);
            float wallHeight = height + 20f;
            wall.transform.position = new Vector3(x, wallBottomY + wallHeight * 0.5f, 0f);
            try { wall.tag = "Wall"; } catch (UnityException) { }

            BoxCollider2D col = wall.AddComponent<BoxCollider2D>();
            col.size = new Vector2(wallThickness, wallHeight);
            // 零摩擦，避免角色貼牆時卡住
            col.sharedMaterial = new PhysicsMaterial2D("ArenaWallNoFriction") { friction = 0f, bounciness = 0f };

            // 外觀：從牆內緣往場外畫 wallVisualWidth，內緣加一條亮邊
            float outward = x >= centerX ? 1f : -1f;
            float innerEdgeX = x - outward * wallThickness * 0.5f;
            CreateWallVisual(wall.transform, "Visual",
                innerEdgeX + outward * wallVisualWidth * 0.5f, wallVisualWidth, wallHeight, wallColor, wallSortingOrder);
            CreateWallVisual(wall.transform, "InnerEdge",
                innerEdgeX + outward * wallEdgeWidth * 0.5f, wallEdgeWidth, wallHeight, wallEdgeColor, wallSortingOrder + 1);
        }

        private static Sprite whiteSprite;

        private void CreateWallVisual(Transform parent, string visualName, float centerWorldX, float w, float h, Color color, int order)
        {
            if (whiteSprite == null)
            {
                Texture2D tex = Texture2D.whiteTexture;
                whiteSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width);
                whiteSprite.name = "ArenaWallSprite";
            }

            GameObject visual = new GameObject(visualName);
            visual.transform.SetParent(parent, false);
            visual.transform.position = new Vector3(centerWorldX, parent.position.y, 0f);
            visual.transform.localScale = new Vector3(w, h, 1f);
            SpriteRenderer sr = visual.AddComponent<SpriteRenderer>();
            sr.sprite = whiteSprite;
            sr.color = color;
            sr.sortingOrder = order;
        }

        private void LateUpdate()
        {
            if (Time.time >= nextResolveTime)
            {
                ResolveTargets();
                nextResolveTime = Time.time + 1f;
            }

            if (clampBoss) ClampTransform(bossTf);
            if (clampPlayer) ClampTransform(playerTf);
            if (clampPartner) ClampTransform(partnerTf);
        }

        private void ResolveTargets()
        {
            if (bossTf == null)
            {
                var boss = FindAnyObjectByType<Tether.Boss.BossController>();
                if (boss != null) bossTf = boss.transform;
            }
            if (playerTf == null)
            {
                var player = FindAnyObjectByType<PlayerController>();
                if (player != null) playerTf = player.transform;
            }
            if (partnerTf == null)
            {
                var partner = FindAnyObjectByType<PartnerController>();
                if (partner != null) partnerTf = partner.transform;
            }
        }

        private void ClampTransform(Transform tf)
        {
            if (tf == null || !tf.gameObject.activeInHierarchy) return;

            float halfExtent = GetHalfExtent(tf);
            Vector3 pos = tf.position;
            float clampedX = ClampX(pos.x, halfExtent);
            if (Mathf.Approximately(clampedX, pos.x)) return;

            pos.x = clampedX;
            tf.position = pos;

            Rigidbody2D rb = tf.GetComponent<Rigidbody2D>();
            if (rb != null)
            {
                rb.position = new Vector2(pos.x, rb.position.y);
                float outward = Mathf.Sign(rb.linearVelocity.x) * Mathf.Sign(pos.x - MidX);
                if (outward > 0f) rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            }
        }

        private float GetHalfExtent(Transform tf)
        {
            Collider2D col = tf.GetComponent<Collider2D>();
            if (col != null && col.enabled)
            {
                return col.bounds.extents.x;
            }
            return fallbackHalfExtent;
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.4f, 0.1f, 0.8f);
            float l = centerX - width * 0.5f;
            float r = centerX + width * 0.5f;
            Gizmos.DrawLine(new Vector3(l, wallBottomY, 0f), new Vector3(l, wallBottomY + height + 6f, 0f));
            Gizmos.DrawLine(new Vector3(r, wallBottomY, 0f), new Vector3(r, wallBottomY + height + 6f, 0f));
        }
#endif
    }
}
