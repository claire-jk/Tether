using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    [RequireComponent(typeof(DestructibleProp))]
    public class OC_SweepDebris : MonoBehaviour, IDamageable, ISweepDebrisInitializable
    {
        [Header("障礙物掃場設定（24 規格：1s 預警 + 掃過共 4s）")]
        [SerializeField] private float obstacleHeight = 10.0f;
        [SerializeField] private float warningDuration = 1.0f;
        [SerializeField] private float totalSequenceDuration = 4.0f;
        [SerializeField] private float sweepSpeed = 6.0f;
        [SerializeField] private float contactDamage = 20.0f;
        [SerializeField] private float poiseDamage = 0f;
        [SerializeField] private float hitStunDuration = 0.2f;
        [SerializeField] private Vector2 defaultMoveDirection = Vector2.left;
        [SerializeField] private float lifeTime = 12.0f;

        [Header("預警視覺表現（可選）")]
        [SerializeField] private GameObject warningIndicator;
        [SerializeField] private SpriteRenderer debrisRenderer;

        [Header("清槽刮板外觀（僅表現）")]
        [SerializeField] private Sprite scraperSprite;
        [Tooltip("螢光紅外框（可破壞物件標示，05 5.2）")]
        [SerializeField] private Sprite outlineSprite;
        [SerializeField] private Sprite chainSprite;
        [Tooltip("原圖刃口朝右＝往右推的外觀；往左時水平翻轉")]
        [SerializeField] private bool spriteFacesRight = true;
        [Tooltip("地面高度（判定與外觀的底部）")]
        [SerializeField] private float groundY = 0f;
        [Tooltip("鐵鍊往上拉到的高度（天花板滑軌，畫面外）")]
        [SerializeField] private float ceilingY = 14f;
        [Tooltip("出場時從停放位置上方多高開始掉下來")]
        [SerializeField] private float dropHeight = 9f;
        [Tooltip("預警時間中用來掉落的比例，其餘時間停在地面")]
        [SerializeField, Range(0.1f, 1f)] private float dropPortionOfWarning = 0.6f;
        [SerializeField] private int visualSortingOrder = 4;

        [Tooltip("被撞碎時，刮板切成碎片飛出去")]
        [SerializeField] private Tether.Visual.ShatterFx.Settings shatter = new Tether.Visual.ShatterFx.Settings
        {
            regions = new[] { new Rect(0.05f, 0f, 0.28f, 1f), new Rect(0.33f, 0f, 0.58f, 0.28f) }   // 直立的鋼板、前方的鏟刃
        };

        // 吊環中心相對刮板 pivot（刃口前端底部）的位置，以刮板圖高為單位（OC_Debris.png）
        private static readonly Vector2[] RingOffsetsNormalized =
        {
            new Vector2(-0.43355f, 0.92429f),
            new Vector2(-0.32462f, 0.90632f)
        };

        // 刮板實際內容寬度佔圖寬的比例（OC_Debris.png 左右各留 50px 給外框）
        private const float ScraperContentWidthFraction = 841f / 941f;

        private float inwardShiftDistance = 0f;
        private bool inwardShiftApplied = false;

        private Transform visualRoot;
        private SpriteRenderer outlineRenderer;
        private SpriteRenderer scraperRenderer;
        private readonly List<SpriteRenderer> chainRenderers = new List<SpriteRenderer>();
        private readonly List<Vector2> ringLocalPositions = new List<Vector2>();

        [Header("破壞與勾爪阻擋")]
        [SerializeField] private DestructionSourceFlags requiredBreakSource = DestructionSourceFlags.DefenseChargeDash;

        [Header("B1-10 撞牆受擊無敵設定")]
        [SerializeField] private float wallHitInvulnerableDuration = 1.0f;
        [SerializeField] private float wallInvulnSearchRadius = 4.0f;

        private Vector2 moveDirection;
        private DestructibleProp destructibleProp;
        private GameObject ownerBoss;
        private bool isConsumed = false;
        private bool wallInvulnGranted = false;
        private float sequenceElapsed = 0f;
        private bool hasEnteredSweepPhase = false;
        private bool hasLanded = false;
        private Color baseRendererColor = Color.white;
        private readonly HashSet<GameObject> damagedPlayers = new HashSet<GameObject>();

        public bool IsAlive => !isConsumed && (destructibleProp == null || !destructibleProp.IsBroken);
        public bool IsInWarning => sequenceElapsed < Mathf.Max(0f, warningDuration);
        public float Damage => contactDamage;

        private void Awake()
        {
            destructibleProp = GetComponent<DestructibleProp>();
            if (debrisRenderer == null)
            {
                debrisRenderer = GetComponent<SpriteRenderer>() ?? GetComponentInChildren<SpriteRenderer>();
            }
            if (debrisRenderer != null)
            {
                baseRendererColor = debrisRenderer.color;
            }
            if (warningIndicator != null)
            {
                warningIndicator.SetActive(true);
            }

            moveDirection = defaultMoveDirection.sqrMagnitude > 0.0001f ? defaultMoveDirection.normalized : Vector2.left;
            sequenceElapsed = 0f;
            hasEnteredSweepPhase = false;
            hasLanded = false;

            ApplyObstacleColliderHeight();
            ConfigureChargeDashOnlyDestruction();
            IgnoreExistingMinionCollisions();
            BuildVisual();
            ApplyWarningVisualState(true);
            UpdateVisual();
        }

        private void OnEnable()
        {
            if (destructibleProp != null)
            {
                destructibleProp.OnBroken += HandleDebrisBroken;
            }
            IgnoreExistingMinionCollisions();
        }

        private void OnDisable()
        {
            if (destructibleProp != null)
            {
                destructibleProp.OnBroken -= HandleDebrisBroken;
            }
        }

        private void Start()
        {
            IgnoreExistingMinionCollisions();
            float effectiveLife = totalSequenceDuration > 0f
                ? Mathf.Min(lifeTime > 0f ? lifeTime : totalSequenceDuration, totalSequenceDuration + 0.25f)
                : lifeTime;

            if (effectiveLife > 0f)
            {
                Destroy(gameObject, effectiveLife);
            }
        }

        private void IgnoreExistingMinionCollisions()
        {
            Collider2D[] myCols = GetComponentsInChildren<Collider2D>();
            if (myCols.Length == 0) return;

            MinionController[] minions = FindObjectsByType<MinionController>();
            for (int i = 0; i < minions.Length; i++)
            {
                if (minions[i] == null) continue;
                Collider2D[] minionCols = minions[i].GetComponentsInChildren<Collider2D>();
                for (int m = 0; m < myCols.Length; m++)
                {
                    for (int c = 0; c < minionCols.Length; c++)
                    {
                        if (myCols[m] != null && minionCols[c] != null)
                        {
                            Physics2D.IgnoreCollision(myCols[m], minionCols[c], true);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 判定高度＝obstacleHeight，底部固定在 groundY（不受生成時的 Y 影響）。
        /// </summary>
        private void ApplyObstacleColliderHeight()
        {
            if (obstacleHeight <= 0f) return;

            BoxCollider2D box = GetComponent<BoxCollider2D>();
            if (box != null)
            {
                box.size = new Vector2(box.size.x, obstacleHeight);
                float scaleY = Mathf.Abs(transform.lossyScale.y) > 0.0001f ? transform.lossyScale.y : 1f;
                float worldCenterY = groundY + obstacleHeight * scaleY * 0.5f;
                box.offset = new Vector2(box.offset.x, (worldCenterY - transform.position.y) / scaleY);
            }
        }

        /// <summary>
        /// 讓整副刮板在場內掉下來：把起點往場內移到「刮板背面貼著出場那面牆」。
        /// 只往內移、不往外移；移動的距離在 Update 中換算成掃動前的延遲。
        /// </summary>
        private void ApplyInwardShift()
        {
            if (inwardShiftApplied || scraperSprite == null) return;
            inwardShiftApplied = true;

            BoxCollider2D box = GetComponent<BoxCollider2D>();
            float halfWidth = box != null ? box.size.x * Mathf.Abs(transform.lossyScale.x) * 0.5f : 0.5f;
            float dirSign = moveDirection.x >= 0f ? 1f : -1f;
            float contentWidth = scraperSprite.bounds.size.x * ScraperContentWidthFraction;

            // 往右掃＝從左牆出場
            float wallX = dirSign > 0f ? Tether.Core.ArenaBounds.LeftX : Tether.Core.ArenaBounds.RightX;
            float desiredCenterX = wallX + dirSign * (contentWidth - halfWidth);
            float shift = (desiredCenterX - transform.position.x) * dirSign;
            if (shift <= 0f) return;

            inwardShiftDistance = shift;
            transform.position += new Vector3(dirSign * shift, 0f, 0f);
        }

        private Vector2 GetBoxWorldCenter(BoxCollider2D box)
        {
            if (box == null) return transform.position;
            return (Vector2)transform.position + Vector2.Scale(box.offset, transform.lossyScale);
        }

        // ───────── 外觀 ─────────

        private void BuildVisual()
        {
            if (scraperSprite == null || visualRoot != null) return;

            visualRoot = new GameObject("Visual").transform;
            visualRoot.SetParent(transform, false);

            if (outlineSprite != null)
            {
                outlineRenderer = CreateRenderer("Outline", outlineSprite, visualSortingOrder - 1);
            }
            scraperRenderer = CreateRenderer("Scraper", scraperSprite, visualSortingOrder);

            float scraperHeight = scraperSprite.bounds.size.y;
            if (chainSprite != null)
            {
                for (int i = 0; i < RingOffsetsNormalized.Length; i++)
                {
                    Vector2 ringLocal = RingOffsetsNormalized[i] * scraperHeight;
                    SpriteRenderer chain = CreateRenderer($"Chain_{i}", chainSprite, visualSortingOrder - 1);
                    chain.drawMode = SpriteDrawMode.Tiled;
                    chain.tileMode = SpriteTileMode.Continuous;
                    chain.transform.localPosition = ringLocal;
                    chainRenderers.Add(chain);
                    ringLocalPositions.Add(ringLocal);
                }
            }
        }

        private SpriteRenderer CreateRenderer(string objName, Sprite sprite, int order)
        {
            GameObject obj = new GameObject(objName);
            obj.transform.SetParent(visualRoot, false);
            SpriteRenderer sr = obj.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = order;
            return sr;
        }

        /// <summary>
        /// 刃口前端對齊判定框前緣、底部貼地；依前進方向左右翻轉。
        /// 預警期間從天花板掉下來（鐵鍊跟著放長），之後停在地面。
        /// </summary>
        private void UpdateVisual()
        {
            if (visualRoot == null) return;

            BoxCollider2D box = GetComponent<BoxCollider2D>();
            float halfWidth = box != null ? box.size.x * 0.5f : 0.5f;
            float dirSign = moveDirection.x >= 0f ? 1f : -1f;

            float dropOffset = 0f;
            float warnSec = Mathf.Max(0f, warningDuration);
            if (!hasEnteredSweepPhase && warnSec > 0f)
            {
                float p = Mathf.Clamp01(sequenceElapsed / (warnSec * dropPortionOfWarning));
                dropOffset = dropHeight * (1f - p * p); // 加速落下
                if (p >= 1f && !hasLanded)
                {
                    hasLanded = true;
                    Tether.Core.CameraShakeAndTilt.Shake(0.24f, 0.3f);
                    Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.N_Slam, transform.position);
                }
            }

            float worldY = groundY + dropOffset;
            visualRoot.localPosition = new Vector3(halfWidth * dirSign, worldY - transform.position.y, 0f);
            float flip = (dirSign > 0f) == spriteFacesRight ? 1f : -1f;
            visualRoot.localScale = new Vector3(flip, 1f, 1f);

            for (int i = 0; i < chainRenderers.Count; i++)
            {
                SpriteRenderer chain = chainRenderers[i];
                float ringWorldY = worldY + ringLocalPositions[i].y;
                float length = Mathf.Max(0.01f, ceilingY - ringWorldY);
                chain.size = new Vector2(chain.sprite.bounds.size.x, length);
            }

            if (outlineRenderer != null)
            {
                // 螢光紅外框：預警期間快閃，掃過時緩慢呼吸
                float speed = hasEnteredSweepPhase ? 6f : 20f;
                float a = 0.75f + 0.25f * Mathf.Sin(Time.time * speed);
                outlineRenderer.color = new Color(1f, 1f, 1f, a);
            }
        }

        private void LateUpdate()
        {
            UpdateVisual();
        }

        private void ConfigureChargeDashOnlyDestruction()
        {
            if (destructibleProp == null) return;
            destructibleProp.SetAllowedSources(requiredBreakSource);
        }

        public void Initialize(Vector2 direction, GameObject bossOwner)
        {
            moveDirection = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.left;
            ownerBoss = bossOwner;
            sequenceElapsed = 0f;
            hasEnteredSweepPhase = false;
            hasLanded = false;
            ApplyInwardShift();
            ApplyObstacleColliderHeight();
            ConfigureChargeDashOnlyDestruction();
            IgnoreExistingMinionCollisions();
            ApplyWarningVisualState(true);
        }

        private void HandleDebrisBroken(DestructibleProp prop, DestructionSourceFlags source, GameObject instigator)
        {
            if (isConsumed) return;
            isConsumed = true;
            Debug.Log($"<color=cyan>[OC_SweepDebris] 障礙物已被破壞！來源：{source}，觸發者：{instigator?.name ?? "Unknown"}</color>");
            PlayBreakFx(instigator);
        }

        /// <summary>撞碎的回饋：只有外觀與頓幀，不影響判定。</summary>
        private void PlayBreakFx(GameObject instigator)
        {
            Vector2 from = instigator != null ? (Vector2)instigator.transform.position : (Vector2)transform.position + moveDirection;
            BoxCollider2D box = GetComponent<BoxCollider2D>();
            Vector2 contact = box != null ? (Vector2)box.bounds.ClosestPoint(from) : (Vector2)transform.position;
            float side = transform.position.x >= from.x ? 1f : -1f;

            Tether.Visual.ShatterFx.Play(scraperRenderer, Tether.Visual.HitFxPlayer.SpriteMaterial, shatter, contact, side, groundY,
                                         Tether.Core.ArenaBounds.LeftX, Tether.Core.ArenaBounds.RightX);
            foreach (SpriteRenderer chain in chainRenderers) Tether.Visual.ChainRecoil.Release(chain, ceilingY, side);
            chainRenderers.Clear();
            Tether.Visual.HitFxPlayer.PlayBreak("BREAK_SCRAPER", new Vector3(contact.x, contact.y, transform.position.z), groundY, new Vector2(side, 0f));
        }

        private void ApplyWarningVisualState(bool warningActive)
        {
            if (warningIndicator != null && warningIndicator.activeSelf != warningActive)
            {
                warningIndicator.SetActive(warningActive);
            }

            if (debrisRenderer != null)
            {
                if (warningActive)
                {
                    float pulse = 0.45f + 0.35f * Mathf.Sin(Time.time * 24f);
                    debrisRenderer.color = new Color(1f, 0.55f, 0.15f, Mathf.Clamp01(pulse));
                }
                else
                {
                    debrisRenderer.color = baseRendererColor;
                }
            }
        }

        private void Update()
        {
            if (isConsumed || (destructibleProp != null && destructibleProp.IsBroken)) return;

            sequenceElapsed += Time.deltaTime;
            float warnSec = Mathf.Max(0f, warningDuration);
            float totalSec = Mathf.Max(warnSec, totalSequenceDuration);

            // 1. 前 1.0 秒預警階段：顯示預警，不移動、不推擠、不造成傷害
            //    起點往場內移了 inwardShiftDistance，多等同樣距離所需的時間再開始掃，
            //    讓刮板抵達場上每一點的時間與原本相同
            float shiftDelay = sweepSpeed > 0.01f ? inwardShiftDistance / sweepSpeed : 0f;
            if (sequenceElapsed < warnSec + shiftDelay)
            {
                ApplyWarningVisualState(true);
                return;
            }

            // 2. 預警結束進入掃過階段（預警 + 掃過共 4.0 秒）
            if (!hasEnteredSweepPhase)
            {
                hasEnteredSweepPhase = true;
                Tether.Audio.GameAudio.Loop(Tether.Audio.Sfx.Scrape_Loop, this);
                ApplyWarningVisualState(false);
                Debug.Log($"<color=cyan>[OC_SweepDebris][M5] 預警 {warnSec:F1}s 結束，開始掃過（總時長 {totalSec:F1}s）</color>");
            }

            if (sequenceElapsed >= totalSec)
            {
                isConsumed = true;
                Destroy(gameObject);
                return;
            }

            Vector2 step = moveDirection * sweepSpeed * Time.deltaTime;
            transform.position += (Vector3)step;
            PushAndDamagePlayers(step);
            CheckWallHitForB110();
        }

        private bool IsWallCollider(Collider2D col)
        {
            if (col == null) return false;
            if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) return false;
            if (ownerBoss != null && (col.gameObject == ownerBoss || col.transform.IsChildOf(ownerBoss.transform))) return false;
            if (col.GetComponent<MinionController>() != null || col.GetComponentInParent<MinionController>() != null) return false;
            if (col.GetComponent<PlayerController>() != null || col.GetComponentInParent<PlayerController>() != null) return false;
            if (col.GetComponent<HookShot>() != null || col.GetComponentInParent<HookShot>() != null) return false;

            string layerName = LayerMask.LayerToName(col.gameObject.layer).ToLowerInvariant();
            string objName = col.gameObject.name.ToLowerInvariant();
            return layerName.Contains("wall") || objName.Contains("wall") || objName.Contains("border") || objName.Contains("arenaedge");
        }

        private void CheckWallHitForB110()
        {
            if (wallInvulnGranted) return;

            BoxCollider2D box = GetComponent<BoxCollider2D>();
            Vector2 boxSize = box != null
                ? Vector2.Scale(box.size, transform.lossyScale)
                : new Vector2(1.0f, obstacleHeight);

            Collider2D[] hits = Physics2D.OverlapBoxAll(GetBoxWorldCenter(box), boxSize * 1.02f, transform.eulerAngles.z);
            for (int i = 0; i < hits.Length; i++)
            {
                if (!IsWallCollider(hits[i])) continue;

                wallInvulnGranted = true;
                GrantHitInvulnerabilityToNearbyPlayers();
                Debug.Log($"<color=cyan>[OC_SweepDebris][B1-10] 撞到牆邊（{hits[i].name}），給予受擊無敵 {wallHitInvulnerableDuration:F1}s</color>");
                return;
            }
        }

        private void GrantHitInvulnerabilityToNearbyPlayers()
        {
            Collider2D[] nearCols = Physics2D.OverlapCircleAll(transform.position, wallInvulnSearchRadius);
            HashSet<PlayerController> notifiedPlayers = new HashSet<PlayerController>();

            for (int i = 0; i < nearCols.Length; i++)
            {
                PlayerController player = nearCols[i]?.GetComponent<PlayerController>() ?? nearCols[i]?.GetComponentInParent<PlayerController>();
                if (player == null || notifiedPlayers.Contains(player)) continue;
                notifiedPlayers.Add(player);

                StatusEffectSystem status = player.GetComponent<StatusEffectSystem>() ?? player.GetComponentInParent<StatusEffectSystem>();
                if (status != null)
                {
                    status.SendMessage("GrantInvulnerability", wallHitInvulnerableDuration, SendMessageOptions.DontRequireReceiver);
                    status.SendMessage("SetInvulnerable", wallHitInvulnerableDuration, SendMessageOptions.DontRequireReceiver);
                }

                player.SendMessage("GrantInvulnerability", wallHitInvulnerableDuration, SendMessageOptions.DontRequireReceiver);
                player.SendMessage("SetInvulnerable", wallHitInvulnerableDuration, SendMessageOptions.DontRequireReceiver);
            }
        }

        private void PushAndDamagePlayers(Vector2 step)
        {
            BoxCollider2D box = GetComponent<BoxCollider2D>();
            Vector2 boxSize = box != null
                ? Vector2.Scale(box.size, transform.lossyScale)
                : new Vector2(1.0f, obstacleHeight);

            Collider2D[] hits = Physics2D.OverlapBoxAll(GetBoxWorldCenter(box), boxSize, transform.eulerAngles.z);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;
                if (ownerBoss != null && (col.gameObject == ownerBoss || col.transform.IsChildOf(ownerBoss.transform))) continue;
                if (col.GetComponent<MinionController>() != null || col.GetComponentInParent<MinionController>() != null) continue;

                // 不影響小怪：僅針對玩家（與其防禦／受擊本體）處理推擠與 20 傷害
                PlayerController player = col.GetComponent<PlayerController>() ?? col.GetComponentInParent<PlayerController>();
                if (player == null || !player.IsAlive) continue;

                Rigidbody2D playerRb = player.GetComponent<Rigidbody2D>();
                if (playerRb != null && playerRb.bodyType == RigidbodyType2D.Dynamic)
                {
                    playerRb.MovePosition(playerRb.position + new Vector2(step.x, 0f));
                }
                else
                {
                    player.transform.position += new Vector3(step.x, 0f, 0f);
                }

                if (!damagedPlayers.Contains(player.gameObject))
                {
                    damagedPlayers.Add(player.gameObject);
                    CombatHitInfo hitInfo = new CombatHitInfo(
                        damage: contactDamage,
                        poiseDamage: poiseDamage,
                        hitStunDuration: hitStunDuration,
                        sourceType: DamageSourceType.EnemyAttack,
                        attacker: ownerBoss != null ? ownerBoss : gameObject,
                        hitDirection: moveDirection,
                        canBeParried: true,
                        attackId: "OC_SWEEP_DEBRIS",
                        hitPosition: player.transform.position
                    );
                    CombatHitUtility.SendHit(player.gameObject, hitInfo);
                }
            }
        }

        private bool IsHookHit(CombatHitInfo hitInfo)
        {
            if (!string.IsNullOrEmpty(hitInfo.AttackId) &&
                hitInfo.AttackId.IndexOf("hook", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (hitInfo.Attacker != null)
            {
                if (hitInfo.Attacker.GetComponent<HookShot>() != null ||
                    hitInfo.Attacker.GetComponentInParent<HookShot>() != null)
                {
                    return true;
                }

                if (hitInfo.Attacker.name.IndexOf("hook", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (isConsumed || (destructibleProp != null && destructibleProp.IsBroken)) return;
            if (hitInfo.Attacker != null &&
                (hitInfo.Attacker.GetComponent<MinionController>() != null ||
                 hitInfo.Attacker.GetComponentInParent<MinionController>() != null))
            {
                return;
            }

            if (IsHookHit(hitInfo))
            {
                Debug.Log("<color=yellow>[OC_SweepDebris] 阻擋勾爪命中與拉扯（障礙物不可被勾爪穿透或破壞）</color>");
                return;
            }

            // 擋子彈與其他行動；若非蓄力衝刺來源則不破壞
            Debug.Log($"<color=yellow>[OC_SweepDebris] 阻擋來自 {hitInfo.SourceType} 的攻擊（僅蓄力衝刺可破壞）</color>");
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (isConsumed || other == null) return;
            if (other.GetComponent<HookShot>() != null || other.GetComponentInParent<HookShot>() != null)
            {
                Debug.Log("<color=yellow>[OC_SweepDebris] 勾爪接觸障礙物被阻擋</color>");
            }
            if (IsWallCollider(other))
            {
                CheckWallHitForB110();
            }
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (isConsumed || collision == null || collision.collider == null) return;
            if (collision.collider.GetComponent<HookShot>() != null ||
                collision.collider.GetComponentInParent<HookShot>() != null)
            {
                Debug.Log("<color=yellow>[OC_SweepDebris] 勾爪碰撞障礙物被阻擋</color>");
            }
            if (IsWallCollider(collision.collider))
            {
                CheckWallHitForB110();
            }
        }

        private void OnDrawGizmosSelected()
        {
            BoxCollider2D box = GetComponent<BoxCollider2D>();
            Vector2 size = box != null
                ? Vector2.Scale(box.size, transform.lossyScale)
                : new Vector2(1.0f, obstacleHeight);
            Gizmos.color = new Color(0.9f, 0.5f, 0.1f, 0.65f);
            Gizmos.DrawWireCube(GetBoxWorldCenter(box), new Vector3(size.x, size.y, 0.1f));
        }
    }
}