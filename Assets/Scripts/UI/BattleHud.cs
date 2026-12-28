using System.Collections.Generic;
using Tether.Boss;
using Tether.Player;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Tether.UI
{
    /// <summary>
    /// 戰鬥介面：左上玩家、左下彈藥、右下 Boss。畫面在執行時建立，只讀取戰鬥資料，不影響戰鬥邏輯。
    /// 版面以 1920x1080 為基準、依畫面高度縮放。換圖時直接覆蓋 Assets/UI/BattleHud 的 PNG。
    /// 停用此元件會恢復舊介面。
    /// </summary>
    public class BattleHud : MonoBehaviour
    {
        [Header("資料來源（留空會自動尋找）")]
        [SerializeField] private PlayerController player;
        [SerializeField] private PlayerShooting shooting;
        [SerializeField] private SwitchManager switchManager;
        [SerializeField] private BossController boss;

        [Header("要隱藏的舊介面")]
        [SerializeField] private GameObject[] legacyHudRoots;
        [Tooltip("老卡爾頭頂的血條。右下已有血條，預設隱藏")]
        [SerializeField] private GameObject bossOverheadBar;
        [SerializeField] private bool hideBossOverheadBar = true;

        [Header("文字")]
        [SerializeField] private string bossName = "縫合者・老卡爾";
        [SerializeField] private TMP_FontAsset font;

        [Header("圖片")]
        [SerializeField] private Sprite portraitPlayer;
        [SerializeField] private Sprite portraitPartner;
        [SerializeField] private Sprite ringLarge;
        [SerializeField] private Sprite ringSmall;
        [SerializeField] private Sprite barLarge;
        [SerializeField] private Sprite barSmall;
        [SerializeField] private Sprite barFill;
        [SerializeField] private Sprite diamondFrame;
        [SerializeField] private Sprite diamondFill;
        [SerializeField] private Sprite ammoGauge;
        [SerializeField] private Sprite vialGlass;
        [SerializeField] private Sprite vialLiquid;
        [SerializeField] private Sprite cartridge;
        [SerializeField] private Sprite disc;
        [SerializeField] private Sprite scrim;
        [SerializeField] private Sprite hurtEdge;

        [Header("血條顏色")]
        [SerializeField] private Color playerHealthColor = new Color(0.42f, 0.76f, 0.93f);
        [SerializeField] private Color bossHealthColor = new Color(0.72f, 0.17f, 0.18f);
        [Tooltip("扣血後短暫停留的殘影")]
        [SerializeField] private Color trailColor = new Color(0.95f, 0.85f, 0.66f);
        [SerializeField] private Color healCastColor = new Color(0.55f, 0.88f, 0.78f);
        [SerializeField] private Color interruptedColor = new Color(0.86f, 0.27f, 0.25f);

        [Header("韌性條顏色（依型態）")]
        [SerializeField] private Color calmColor = new Color(0.72f, 0.66f, 0.54f);
        [SerializeField] private Color berserkColor = new Color(0.36f, 0.47f, 0.86f);
        [SerializeField] private Color angryColor = new Color(0.98f, 0.60f, 0.17f);
        [SerializeField] private Color breakdownColor = new Color(0.50f, 0.50f, 0.54f);

        [Header("動態")]
        [SerializeField] private float trailDelay = 0.45f;
        [Tooltip("殘影每秒縮短的比例（1 = 整條）")]
        [SerializeField] private float trailSpeed = 0.55f;
        [SerializeField] private float hitShake = 5f;
        [Tooltip("玩家受傷時畫面邊緣的紅光")]
        [SerializeField] private Color hurtColor = new Color(0.72f, 0.06f, 0.08f, 0.62f);
        [SerializeField] private float hurtFadeSeconds = 0.5f;
        [SerializeField] private float bossDefeatedFadeDelay = 1.5f;

        private static readonly Color BackColor = new Color(0.06f, 0.05f, 0.08f, 0.82f);
        private static readonly Color CooldownShade = new Color(0.03f, 0.02f, 0.05f, 0.58f);
        private static readonly Color TextColor = new Color(0.97f, 0.91f, 0.80f);
        private static readonly Color NormalBulletColor = new Color(0.68f, 0.33f, 0.90f);
        private static readonly Vector2 TopLeft = new Vector2(0f, 1f);
        private static readonly Vector2 BottomLeft = Vector2.zero;
        private static readonly Vector2 BottomRight = new Vector2(1f, 0f);
        private static readonly Vector2 Center = new Vector2(0.5f, 0.5f);

        private const float FrontPortraitScale = 1f;
        private const float BackPortraitScale = 0.7f;
        private static readonly Vector2 FrontPortraitPos = new Vector2(168f, -138f);
        private static readonly Vector2 BackPortraitPos = new Vector2(80f, -84f);

        private GameObject canvasRoot;
        private CanvasGroup bossGroup;
        private Bar playerBar, bossBar, poiseBar, healBar;
        private Portrait playerPortrait, partnerPortrait;
        private readonly List<Image> diamonds = new List<Image>();
        private AmmoIcon mainAmmo;
        private AmmoSlot otherAmmo, functionalAmmo;
        private StatusRow playerStatus, bossStatus;

        private StatusEffectSystem playerStatusSystem, bossStatusSystem;
        private Image hurtImage;
        private float hurtStrength;
        private float lastHealth = -1f;
        private bool wasHealing;
        private int chargesWhenHealStarted;
        private float healInterruptTimer;
        private float bossDeadTime;
        private bool started;

        private void Start()
        {
            if (player == null) player = FindAnyObjectByType<PlayerController>();
            if (shooting == null) shooting = FindAnyObjectByType<PlayerShooting>();
            if (switchManager == null) switchManager = FindAnyObjectByType<SwitchManager>();
            if (boss == null) boss = FindAnyObjectByType<BossController>();
            if (player != null) playerStatusSystem = player.GetComponentInParent<StatusEffectSystem>();
            if (boss != null) bossStatusSystem = boss.GetComponentInParent<StatusEffectSystem>();

            Build();
            started = true;
            SetHudVisible(true);
        }

        private void OnEnable()
        {
            if (started) SetHudVisible(true);
        }

        private void OnDisable()
        {
            if (started) SetHudVisible(false);
        }

        private void OnDestroy()
        {
            if (canvasRoot != null) Destroy(canvasRoot);
        }

        private void SetHudVisible(bool visible)
        {
            if (canvasRoot != null) canvasRoot.SetActive(visible);
            if (legacyHudRoots != null)
            {
                foreach (GameObject root in legacyHudRoots) SetLegacyVisible(root, !visible);
            }
            if (hideBossOverheadBar) SetLegacyVisible(bossOverheadBar, !visible);
        }

        /// <summary>用透明度隱藏：舊介面的程式仍會開關這些物件（例如 Q 讀條），直接停用會被重新打開。</summary>
        private static void SetLegacyVisible(GameObject target, bool visible)
        {
            if (target == null) return;
            CanvasGroup group = target.GetComponent<CanvasGroup>();
            if (group == null) group = target.AddComponent<CanvasGroup>();
            group.alpha = visible ? 1f : 0f;
            group.blocksRaycasts = visible;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            UpdatePlayer(dt);
            UpdateAmmo(dt);
            UpdateBoss(dt);
        }

        #region 更新

        private void UpdatePlayer(float dt)
        {
            if (player == null) return;

            playerBar.Set(Ratio(player.CurrentHealth, player.MaxHealth), dt);
            UpdateHurtEdge();

            int charges = player.RemainingHealCharges;
            for (int i = 0; i < diamonds.Count; i++)
            {
                // 用掉時縮小淡出，補回時放大
                float target = i < charges ? 1f : 0f;
                Color c = diamonds[i].color;
                c.a = Mathf.MoveTowards(c.a, target, dt * 4f);
                diamonds[i].color = c;
                diamonds[i].rectTransform.localScale = Vector3.one * Mathf.Lerp(0.4f, 1f, c.a);
            }

            UpdateHealCast(charges, dt);

            if (switchManager != null)
            {
                bool deployed = switchManager.currentState == GameControlState.Deployed;
                float cooldown = Ratio(switchManager.SwitchCooldownRemaining, switchManager.SwitchCooldownDuration);
                playerPortrait.Set(!deployed, cooldown, dt);
                partnerPortrait.Set(deployed, cooldown, dt);
                (deployed ? partnerPortrait : playerPortrait).Root.SetAsLastSibling();
            }

            playerStatus.Set(playerStatusSystem);
        }

        /// <summary>扣血時邊緣閃紅，扣越多越濃。用真實時間淡出，頓幀時不會卡住。</summary>
        private void UpdateHurtEdge()
        {
            float health = player.CurrentHealth;
            if (lastHealth >= 0f && health < lastHealth - 0.01f)
            {
                float loss = Ratio(lastHealth - health, player.MaxHealth);
                hurtStrength = Mathf.Max(hurtStrength, Mathf.Clamp01(0.6f + loss * 2f));
            }
            else if (Time.timeScale > 0.0001f)
            {
                hurtStrength = Mathf.MoveTowards(hurtStrength, 0f, Time.unscaledDeltaTime / Mathf.Max(0.05f, hurtFadeSeconds));
            }
            lastHealth = health;

            hurtImage.enabled = hurtStrength > 0f;
            Color c = hurtColor;
            c.a *= hurtStrength * hurtStrength;
            hurtImage.color = c;
        }

        private void UpdateHealCast(int charges, float dt)
        {
            bool healing = player.IsHealing;
            if (healing)
            {
                if (!wasHealing) chargesWhenHealStarted = charges;
                healInterruptTimer = 0f;
                healBar.SetColor(healCastColor);
                healBar.SetInstant(player.HealCastProgress);
            }
            else if (wasHealing && charges >= chargesWhenHealStarted)
            {
                // 沒有消耗次數就結束，代表被打斷
                healInterruptTimer = 0.45f;
                healBar.SetColor(interruptedColor);
                healBar.Shake();
            }

            wasHealing = healing;
            healInterruptTimer = Mathf.Max(0f, healInterruptTimer - dt);
            healBar.Tick(dt);
            healBar.Root.gameObject.SetActive(healing || healInterruptTimer > 0f);
        }

        private void UpdateAmmo(float dt)
        {
            if (shooting == null) return;

            bool formation = shooting.CurrentBulletType == BulletType.Ground
                || shooting.CurrentFormationState == FormationState.Ready;

            // 大圈是左鍵目前會射出的彈種，上方小圈是另一種
            if (formation) mainAmmo.ShowCartridge();
            else mainAmmo.ShowVial(NormalBulletColor);

            if (formation)
            {
                otherAmmo.Icon.ShowVial(NormalBulletColor);
                otherAmmo.SetCooldown(0f, 0f, dt);
            }
            else
            {
                otherAmmo.Icon.ShowCartridge();
                otherAmmo.SetCooldown(shooting.FormationCooldownTimer, shooting.FormationCooldownDuration, dt);
            }

            // 下方小圈固定是功能彈（右鍵）
            FunctionalBulletType type = shooting.ActiveFunctionalBullet;
            if (type == FunctionalBulletType.None)
            {
                functionalAmmo.Icon.Hide();
                functionalAmmo.SetCooldown(0f, 0f, dt);
            }
            else
            {
                functionalAmmo.Icon.ShowVial(FunctionalBulletColor(type));
                functionalAmmo.SetCooldown(
                    shooting.ActiveFunctionalBulletCooldownRemaining,
                    shooting.GetFunctionalBulletCooldownDuration(type),
                    dt);
            }
        }

        private void UpdateBoss(float dt)
        {
            if (boss == null)
            {
                bossGroup.alpha = 0f;
                return;
            }

            bossBar.Set(Ratio(boss.CurrentHealth, boss.MaxHealth), dt);
            poiseBar.SetColor(FormColor(boss.CurrentForm));
            poiseBar.Set(Ratio(boss.CurrentPoise, boss.MaxPoise), dt);
            bossStatus.Set(bossStatusSystem);

            bossDeadTime = boss.IsAlive ? 0f : bossDeadTime + dt;
            float alpha = bossDeadTime > bossDefeatedFadeDelay ? 0f : 1f;
            bossGroup.alpha = Mathf.MoveTowards(bossGroup.alpha, alpha, dt * 1.5f);
        }

        private Color FormColor(BossFormType form)
        {
            switch (form)
            {
                case BossFormType.Berserk: return berserkColor;
                case BossFormType.Angry: return angryColor;
                case BossFormType.Breakdown: return breakdownColor;
                default: return calmColor;
            }
        }

        private static Color FunctionalBulletColor(FunctionalBulletType type)
        {
            switch (type)
            {
                case FunctionalBulletType.Suppression: return new Color(0.98f, 0.62f, 0.12f); // 抑制：橘
                case FunctionalBulletType.Mark: return new Color(0.90f, 0.24f, 0.30f);        // 標記：紅
                case FunctionalBulletType.Pursuit: return new Color(0.94f, 0.88f, 0.35f);     // 追擊：黃
                case FunctionalBulletType.Homing: return new Color(0.38f, 0.82f, 0.48f);      // 追蹤：綠
                case FunctionalBulletType.Mourning: return MourningColor;                     // 報喪：灰白
                case FunctionalBulletType.Explosive: return new Color(0.86f, 0.36f, 0.12f);   // 炸藥：赤橙
                default: return Color.white;
            }
        }

        private static readonly Color MourningColor = new Color(0.74f, 0.78f, 0.82f);

        private static float Ratio(float value, float max)
        {
            return max > 0.0001f ? Mathf.Clamp01(value / max) : 0f;
        }

        #endregion

        #region 建立畫面

        private void Build()
        {
            canvasRoot = new GameObject("BattleHud_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasRoot.transform.SetParent(null, false);
            Canvas canvas = canvasRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -1; // 在暫停選單底下
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1
                | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            CanvasScaler scaler = canvasRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            RectTransform root = (RectTransform)canvasRoot.transform;

            // 鋪滿整個畫面，在其他介面底下
            hurtImage = Picture("HurtEdge", root, hurtEdge, Vector2.zero, Vector2.zero, Vector2.zero, hurtColor);
            hurtImage.rectTransform.anchorMax = Vector2.one;
            hurtImage.enabled = false;

            BuildPlayer(root);
            BuildAmmo(root);
            BuildBoss(root);
        }

        private void BuildPlayer(RectTransform parent)
        {
            RectTransform area = Node("Player", parent, TopLeft, Vector2.zero, Vector2.zero);
            // 前景鐵鍊與屍袋會從後面經過，墊一層暗色讓介面讀得清楚
            Picture("Scrim", area, scrim, Center, new Vector2(330f, -110f), new Vector2(1250f, 480f), new Color(1f, 1f, 1f, 0.75f));

            playerBar = new Bar(this, "HealthBar", area, barLarge, new Vector2(508f, -130f), new Vector2(552f, 44f), 18f, false, true);
            playerBar.SetColor(playerHealthColor);

            for (int i = 0; i < 3; i++)
            {
                Vector2 pos = new Vector2(292f + i * 46f, -174f);
                Picture("HealFrame_" + i, area, diamondFrame, Center, pos, new Vector2(40f, 40f), Color.white);
                diamonds.Add(Picture("Heal_" + i, area, diamondFill, Center, pos, new Vector2(40f, 40f), Color.white));
            }

            healBar = new Bar(this, "HealCast", area, barSmall, new Vector2(550f, -174f), new Vector2(240f, 32f), 12f, false, false);
            healBar.Root.gameObject.SetActive(false);

            playerStatus = new StatusRow(this, area, new Vector2(292f, -226f), 1f);

            RectTransform portraits = Node("Portraits", area, Center, Vector2.zero, Vector2.zero);
            partnerPortrait = new Portrait(this, "Partner", portraits, portraitPartner);
            playerPortrait = new Portrait(this, "Player", portraits, portraitPlayer);
        }

        private void BuildAmmo(RectTransform parent)
        {
            RectTransform area = Node("Ammo", parent, BottomLeft, Vector2.zero, Vector2.zero);
            Picture("Scrim", area, scrim, Center, new Vector2(150f, 60f), new Vector2(620f, 380f), new Color(1f, 1f, 1f, 0.6f));
            Picture("Gauge", area, ammoGauge, Center, new Vector2(136f, 88f), new Vector2(150f, 150f), Color.white);
            mainAmmo = new AmmoIcon(this, area, new Vector2(136f, 95f), 92f);
            otherAmmo = new AmmoSlot(this, "OtherAmmo", area, new Vector2(250f, 119f));
            functionalAmmo = new AmmoSlot(this, "FunctionalAmmo", area, new Vector2(250f, 49f));
        }

        private void BuildBoss(RectTransform parent)
        {
            RectTransform area = Node("Boss", parent, BottomRight, Vector2.zero, Vector2.zero);
            bossGroup = area.gameObject.AddComponent<CanvasGroup>();
            bossGroup.alpha = 0f;
            bossGroup.blocksRaycasts = false;
            Picture("Scrim", area, scrim, Center, new Vector2(-440f, 40f), new Vector2(1500f, 300f), new Color(1f, 1f, 1f, 0.7f));

            TMP_Text label = Label("Name", area, new Vector2(-78f, 107f), new Vector2(700f, 44f), 32f, TextAlignmentOptions.MidlineRight);
            label.rectTransform.pivot = new Vector2(1f, 0.5f);
            label.fontStyle = FontStyles.Bold; // 字型預設是極細體
            label.characterSpacing = 6f;
            label.text = bossName;

            bossBar = new Bar(this, "HealthBar", area, barLarge, new Vector2(-520f, 66f), new Vector2(924f, 44f), 18f, true, true);
            bossBar.SetColor(bossHealthColor);
            poiseBar = new Bar(this, "PoiseBar", area, barSmall, new Vector2(-393f, 29f), new Vector2(670f, 32f), 12f, true, false);
            bossStatus = new StatusRow(this, area, new Vector2(-950f, 114f), 1f);
        }

        private static RectTransform Node(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size)
        {
            RectTransform rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = Center;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        private static Image Picture(string name, Transform parent, Sprite sprite, Vector2 anchor, Vector2 position, Vector2 size, Color color)
        {
            Image image = Node(name, parent, anchor, position, size).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static Image RadialShade(Transform parent, Sprite sprite, float size)
        {
            Image image = Picture("Cooldown", parent, sprite, Center, Vector2.zero, new Vector2(size, size), CooldownShade);
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Radial360;
            image.fillOrigin = (int)Image.Origin360.Top;
            image.fillClockwise = false; // 陰影順時針退去
            image.fillAmount = 0f;
            return image;
        }

        private TMP_Text Label(string name, Transform parent, Vector2 position, Vector2 size, float fontSize, TextAlignmentOptions alignment)
        {
            TextMeshProUGUI text = Node(name, parent, Center, position, size).gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = TextColor;
            text.raycastTarget = false;
            return text;
        }

        #endregion

        /// <summary>銅框血條，扣血時留下殘影並晃動。</summary>
        private sealed class Bar
        {
            public readonly RectTransform Root;
            private readonly BattleHud hud;
            private readonly Vector2 basePosition;
            private readonly Image fill, trail;
            private readonly bool shakeOnLoss;
            private const float ShakeThreshold = 0.015f; // 單次扣血達上限的 1.5% 才晃動，避免連續小傷害一直抖
            private float value = -1f, trailValue, trailTimer, shakeTimer;

            public Bar(BattleHud hud, string name, Transform parent, Sprite frame, Vector2 position, Vector2 size, float thickness, bool fromRight, bool shakeOnLoss)
            {
                this.hud = hud;
                this.shakeOnLoss = shakeOnLoss;
                basePosition = position;
                Root = Node(name, parent, Center, position, size);
                Vector2 inner = new Vector2(size.x - size.y * 0.7f, thickness);
                Picture("Back", Root, hud.barFill, Center, Vector2.zero, inner, BackColor);
                trail = Fill("Trail", inner, fromRight, hud.trailColor);
                fill = Fill("Fill", inner, fromRight, Color.white);
                Picture("Frame", Root, frame, Center, Vector2.zero, size, Color.white).type = Image.Type.Sliced;
            }

            private Image Fill(string name, Vector2 size, bool fromRight, Color color)
            {
                Image image = Picture(name, Root, hud.barFill, Center, Vector2.zero, size, color);
                image.type = Image.Type.Filled;
                image.fillMethod = Image.FillMethod.Horizontal;
                image.fillOrigin = (int)(fromRight ? Image.OriginHorizontal.Right : Image.OriginHorizontal.Left);
                return image;
            }

            public void SetColor(Color color) => fill.color = color;
            public void Shake() => shakeTimer = 0.22f;

            public void SetInstant(float ratio)
            {
                value = trailValue = ratio;
                Apply();
            }

            public void Set(float ratio, float dt)
            {
                if (value < 0f) trailValue = ratio; // 第一次直接就位
                else if (ratio < value - 0.0001f)
                {
                    // 殘影還沒追上時不重新計時，否則持續命中會讓殘影永遠不縮短
                    if (trailValue <= value + 0.0001f) trailTimer = hud.trailDelay;
                    if (shakeOnLoss && value - ratio >= ShakeThreshold) Shake();
                }

                value = ratio;
                trailTimer -= dt;
                if (trailTimer <= 0f) trailValue = Mathf.MoveTowards(trailValue, value, hud.trailSpeed * dt);
                trailValue = Mathf.Max(trailValue, value);
                Apply();
                Tick(dt);
            }

            public void Tick(float dt)
            {
                shakeTimer = Mathf.Max(0f, shakeTimer - dt);
                float strength = shakeTimer / 0.22f * hud.hitShake;
                Root.anchoredPosition = basePosition + new Vector2(Mathf.Sin(shakeTimer * 70f), Mathf.Cos(shakeTimer * 55f) * 0.5f) * strength;
            }

            private void Apply()
            {
                fill.fillAmount = value;
                trail.fillAmount = trailValue;
            }
        }

        /// <summary>圓形頭像。操作中的角色在前且較大，另一位縮到後方變暗。</summary>
        private sealed class Portrait
        {
            public readonly RectTransform Root;
            private readonly Image picture, frame, shade;
            private float blend = -1f;

            public Portrait(BattleHud hud, string name, Transform parent, Sprite sprite)
            {
                Root = Node(name, parent, Center, Vector2.zero, new Vector2(150f, 150f));
                picture = Picture("Picture", Root, sprite, Center, Vector2.zero, new Vector2(142f, 142f), Color.white);
                shade = RadialShade(Root, hud.disc, 142f);
                frame = Picture("Frame", Root, hud.ringLarge, Center, Vector2.zero, new Vector2(150f, 150f), Color.white);
            }

            public void Set(bool front, float cooldown, float dt)
            {
                float target = front ? 1f : 0f;
                blend = blend < 0f ? target : Mathf.MoveTowards(blend, target, dt * 7f);
                float t = Mathf.SmoothStep(0f, 1f, blend);
                Root.anchoredPosition = Vector2.Lerp(BackPortraitPos, FrontPortraitPos, t);
                Root.localScale = Vector3.one * Mathf.Lerp(BackPortraitScale, FrontPortraitScale, t);
                float light = Mathf.Lerp(0.55f, 1f, t);
                picture.color = new Color(light, light, light);
                frame.color = Color.Lerp(new Color(0.72f, 0.70f, 0.70f), Color.white, t);
                shade.fillAmount = cooldown;
            }
        }

        /// <summary>彈藥圖示：藥劑瓶（液體可上色）或彈頭。</summary>
        private sealed class AmmoIcon
        {
            private readonly Image liquid, glass, bullet;

            public AmmoIcon(BattleHud hud, Transform parent, Vector2 position, float size)
            {
                Vector2 s = new Vector2(size, size);
                liquid = Picture("VialLiquid", parent, hud.vialLiquid, Center, position, s, Color.white);
                glass = Picture("VialGlass", parent, hud.vialGlass, Center, position, s, Color.white);
                bullet = Picture("Cartridge", parent, hud.cartridge, Center, position, s, Color.white);
            }

            public void ShowVial(Color color)
            {
                liquid.color = color;
                Show(true, false);
            }

            public void ShowCartridge() => Show(false, true);
            public void Hide() => Show(false, false);

            private void Show(bool vial, bool cartridge)
            {
                liquid.enabled = vial;
                glass.enabled = vial;
                bullet.enabled = cartridge;
            }
        }

        /// <summary>小圈彈藥格：冷卻時蓋上扇形陰影與秒數，好了會彈一下。</summary>
        private sealed class AmmoSlot
        {
            public readonly AmmoIcon Icon;
            private readonly RectTransform root;
            private readonly Image shade;
            private readonly TMP_Text seconds;
            private int shownSeconds = -1;
            private bool wasCoolingDown;
            private float readyTimer;

            public AmmoSlot(BattleHud hud, string name, Transform parent, Vector2 position)
            {
                root = Node(name, parent, Center, position, new Vector2(64f, 64f));
                Picture("Back", root, hud.disc, Center, Vector2.zero, new Vector2(60f, 60f), new Color(0.10f, 0.08f, 0.12f, 0.95f));
                Icon = new AmmoIcon(hud, root, Vector2.zero, 54f);
                shade = RadialShade(root, hud.disc, 58f);
                Picture("Frame", root, hud.ringSmall, Center, Vector2.zero, new Vector2(64f, 64f), Color.white);
                seconds = hud.Label("Seconds", root, Vector2.zero, new Vector2(64f, 36f), 25f, TextAlignmentOptions.Center);
                seconds.fontStyle = FontStyles.Bold;
                seconds.text = string.Empty;
            }

            public void SetCooldown(float remaining, float duration, float dt)
            {
                bool cooling = remaining > 0f;
                shade.fillAmount = cooling ? Ratio(remaining, duration) : 0f;

                int s = cooling ? Mathf.CeilToInt(remaining) : 0;
                if (s != shownSeconds)
                {
                    shownSeconds = s;
                    seconds.text = s > 0 ? s.ToString() : string.Empty;
                }

                if (wasCoolingDown && !cooling) readyTimer = 0.3f;
                wasCoolingDown = cooling;
                readyTimer = Mathf.Max(0f, readyTimer - dt);
                root.localScale = Vector3.one * (1f + 0.28f * Mathf.Sin(readyTimer / 0.3f * Mathf.PI));
            }
        }

        /// <summary>狀態效果列：圖示、剩餘時間與層數。</summary>
        private sealed class StatusRow
        {
            private const int Capacity = 4;
            private readonly RectTransform[] roots = new RectTransform[Capacity];
            private readonly Image[] shades = new Image[Capacity];
            private readonly AmmoIcon[] icons = new AmmoIcon[Capacity];
            private readonly TMP_Text[] stacks = new TMP_Text[Capacity];
            private readonly int[] shownStacks = new int[Capacity];

            public StatusRow(BattleHud hud, Transform parent, Vector2 position, float direction)
            {
                for (int i = 0; i < Capacity; i++)
                {
                    RectTransform root = Node("Status_" + i, parent, Center, position + new Vector2(i * 58f * direction, 0f), new Vector2(46f, 46f));
                    Picture("Back", root, hud.disc, Center, Vector2.zero, new Vector2(43f, 43f), new Color(0.10f, 0.08f, 0.12f, 0.95f));
                    icons[i] = new AmmoIcon(hud, root, Vector2.zero, 40f);
                    shades[i] = RadialShade(root, hud.disc, 42f);
                    Picture("Frame", root, hud.ringSmall, Center, Vector2.zero, new Vector2(46f, 46f), Color.white);
                    stacks[i] = hud.Label("Stacks", root, new Vector2(17f, -15f), new Vector2(40f, 28f), 22f, TextAlignmentOptions.Center);
                    stacks[i].fontStyle = FontStyles.Bold;
                    root.gameObject.SetActive(false);
                    roots[i] = root;
                }
            }

            public void Set(StatusEffectSystem system)
            {
                IReadOnlyList<ActiveStatusEffect> effects = system != null ? system.ActiveEffects : null;
                int shown = 0;
                for (int i = 0; effects != null && i < effects.Count && shown < Capacity; i++)
                {
                    ActiveStatusEffect effect = effects[i];
                    if (effect == null || effect.Stacks <= 0 || effect.RemainingDuration <= 0f) continue;

                    roots[shown].gameObject.SetActive(true);
                    icons[shown].ShowVial(effect.Type == StatusEffectType.MourningMark ? MourningColor : NormalBulletColor);
                    shades[shown].fillAmount = 1f - effect.NormalizedRemaining;
                    if (shownStacks[shown] != effect.Stacks)
                    {
                        shownStacks[shown] = effect.Stacks;
                        stacks[shown].text = effect.Stacks.ToString();
                    }
                    shown++;
                }

                for (int i = shown; i < Capacity; i++) roots[i].gameObject.SetActive(false);
            }
        }
    }
}
