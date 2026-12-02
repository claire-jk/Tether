using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using Tether.Player;

public class GameUIManager : MonoBehaviour
{
    public static GameUIManager Instance { get; private set; }

    private const string SwitchCooldownKey = "Switch_E";
    private const float DpsWindowSeconds = 10f;

    [Serializable]
    public struct StatusEffectSpriteEntry
    {
        public StatusEffectType effectType;
        public Sprite icon;
        public float maxDurationHint; // 可選：用於計算剩餘時間遮罩比例（若為 0 則預設 25s）
    }

    [Serializable]
    public struct DamageSourceShare
    {
        public string sourceName;
        public float damage;
        public float percentage;
    }

    private struct DamageRecordEntry
    {
        public float timestamp;
        public float amount;
        public string source;
    }

    private sealed class StatusIconSlotView
    {
        public GameObject root;
        public Image iconImage;
        public Image durationMaskImage;
        public Text legacyStackText;
        public Component tmpStackText;
        public Text legacyTimerText;
        public Component tmpTimerText;
    }

    [Header("核心引用")]
    [SerializeField] private SwitchManager switchManager;
    [SerializeField] private PartnerController partnerController;
    [SerializeField] private PlayerController playerController;
    [SerializeField] private PlayerShooting playerShooting;
    [SerializeField] private StatusEffectSystem statusEffectSystem;

    [Header("左上 HUD：雙頭像、單一血條與 3 菱形回復次數")]
    [Tooltip("主要血條 Slider（固定顯示主角／雙模式共用血量）")]
    [SerializeField] private Slider mainHPSlider;
    [SerializeField] private Image mainFillImage;

    [Tooltip("主角頭像容器與外框/冷卻遮罩")]
    [SerializeField] private RectTransform playerPortraitRoot;
    [SerializeField] private Image playerPortraitImage;
    [SerializeField] private Image playerHighlightFrame;
    [SerializeField] private Image playerCooldownMask;

    [Tooltip("夥伴頭像容器與外框/冷卻遮罩")]
    [SerializeField] private RectTransform partnerPortraitRoot;
    [SerializeField] private Image partnerPortraitImage;
    [SerializeField] private Image partnerHighlightFrame;
    [SerializeField] private Image partnerCooldownMask;

    [Tooltip("雙頭像前後位置（收回：主角在前；放出：夥伴在前）")]
    [SerializeField] private Vector2 frontPortraitAnchoredPos = new Vector2(0f, 0f);
    [SerializeField] private Vector2 backPortraitAnchoredPos = new Vector2(-28f, 24f);
    [SerializeField] private float frontPortraitScale = 1f;
    [SerializeField] private float backPortraitScale = 0.85f;

    [Tooltip("冷卻遮罩填充方向：true 為冷卻剛開始滿、隨時間遞減；false 為隨冷卻進度填滿")]
    [SerializeField] private bool remainingRatioFill = true;

    [Tooltip("3 顆菱形回復次數 Image（依序代表第 1～3 次回復）")]
    [SerializeField] private Image[] healDiamondImages = new Image[3];
    [SerializeField] private Color diamondAvailableColor = Color.white;
    [SerializeField] private Color diamondUsedColor = new Color(0.25f, 0.25f, 0.25f, 0.6f);

    [Header("左下 HUD：1 大圈（當前子彈）＋ 2 小圈（其他子彈）")]
    [SerializeField] private Image activeAmmoSlotIcon;
    [SerializeField] private Image activeAmmoSlotFrame;
    [SerializeField] private Image[] secondaryAmmoSlotIcons = new Image[2];
    [SerializeField] private Image[] secondaryAmmoSlotFrames = new Image[2];

    [Header("子彈圖示（普攻彈 / 陣勢彈）")]
    [SerializeField] private Sprite normalBulletIcon;
    [SerializeField] private Sprite formationBulletIcon;

    [Header("Q 技能讀條與中斷提示")]
    [Tooltip("Q 讀條根物件（可選，用來整體顯示/隱藏讀條區塊）")]
    [SerializeField] private GameObject qCastBarRoot;
    [Tooltip("Q 讀條進度 Slider（Value 範圍 0~1）")]
    [SerializeField] private Slider qCastProgressSlider;
    [Tooltip("Q 讀條填充 Image（若未用 Slider 或想搭配改色/Radial Fill 可指定）")]
    [SerializeField] private Image qCastFillImage;
    [SerializeField] private Color qCastingColor = new Color(0.35f, 0.95f, 0.75f, 1f);
    [SerializeField] private Color qInterruptedColor = new Color(1f, 0.32f, 0.32f, 1f);
    [Tooltip("中斷視覺提示物件或文字/圖示（可選，中斷時短暫顯示）")]
    [SerializeField] private GameObject qInterruptFeedbackObject;
    [SerializeField] private float interruptFeedbackDuration = 0.45f;
    [SerializeField] private float interruptShakeIntensity = 6f;

    [Header("狀態效果圖示（Buff / Debuff / 異常狀態）")]
    [Tooltip("放置狀態效果圖示的容器")]
    [SerializeField] private RectTransform statusIconContainer;
    [Tooltip("單個狀態圖示 Prefab（可含 Icon Image、DurationMask Image、StackText 與 TimerText）")]
    [SerializeField] private GameObject statusIconPrefab;
    [SerializeField] private List<StatusEffectSpriteEntry> statusEffectSprites = new List<StatusEffectSpriteEntry>();

    [Header("傷害數字與 10s DPS 統計 UI")]
    [Tooltip("放置浮動傷害數字的 Canvas 或容器（若留空會自動尋找或建立）")]
    [SerializeField] private RectTransform damageNumberContainer;
    [Tooltip("可選：自訂傷害數字 Prefab（含 Text 或 TextMeshProUGUI）")]
    [SerializeField] private GameObject damageNumberPrefab;
    [SerializeField] private float damageNumberFloatSpeed = 55f;
    [SerializeField] private float damageNumberLifetime = 0.75f;
    [SerializeField] private Text legacyDpsText;
    [SerializeField] private Text legacyBreakdownText;

    [Header("顏色設定")]
    [SerializeField] private Color playerHPColor = Color.green;   // 共用血條顏色
    [SerializeField] private Color activeSlotHighlightColor = Color.white;
    [SerializeField] private Color inactiveSlotColor = new Color(0.75f, 0.75f, 0.75f, 0.85f);
    [SerializeField] private Color normalDamageColor = new Color(1f, 0.95f, 0.3f, 1f);
    [SerializeField] private Color statusDamageColor = new Color(0.85f, 0.45f, 1f, 1f);

    private bool hasCachedPortraitState = false;
    private bool lastDeployedState = false;
    private BulletType lastDisplayedBulletType = (BulletType)(-1);

    // Q 讀條與中斷狀態快取
    private bool wasCastingQ = false;
    private float interruptFeedbackTimer = 0f;
    private Vector2 qBarBaseAnchoredPos;
    private bool hasQBarBasePos = false;
    private Coroutine interruptRoutine;

    // 狀態效果 UI 實例管理
    private readonly Dictionary<StatusEffectType, StatusIconSlotView> activeStatusViews = new Dictionary<StatusEffectType, StatusIconSlotView>();
    private readonly List<StatusEffectType> statusKeysToRemove = new List<StatusEffectType>();

    // 10 秒 DPS 與傷害來源佔比統計
    private readonly Queue<DamageRecordEntry> recentDamageRecords = new Queue<DamageRecordEntry>();
    private readonly Dictionary<string, float> sourceDamageTotals = new Dictionary<string, float>();
    private readonly List<DamageSourceShare> cachedBreakdownList = new List<DamageSourceShare>();
    private float totalDamage10Sec = 0f;

    public float TotalDamage10Sec => totalDamage10Sec;
    public float Dps10Sec => totalDamage10Sec / DpsWindowSeconds;
    public IReadOnlyList<DamageSourceShare> DamageBreakdown10Sec => cachedBreakdownList;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (switchManager == null)
        {
            switchManager = FindAnyObjectByType<SwitchManager>();
        }
        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }
        if (partnerController == null)
        {
            partnerController = FindAnyObjectByType<PartnerController>();
        }
        if (playerShooting == null)
        {
            playerShooting = FindAnyObjectByType<PlayerShooting>();
        }
        ResolveStatusEffectSystem();
        EnsureDamageNumberContainer();

        CacheQBarBasePosition();
        ResetQBarImmediate();
    }

    private void EnsureDamageNumberContainer()
    {
        if (damageNumberContainer != null) return;

        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            canvas = FindAnyObjectByType<Canvas>();
        }
        if (canvas != null)
        {
            damageNumberContainer = canvas.GetComponent<RectTransform>();
        }
    }

    private void ResolveStatusEffectSystem()
    {
        if (statusEffectSystem != null) return;

        if (playerController != null)
        {
            statusEffectSystem = playerController.GetComponent<StatusEffectSystem>()
                               ?? playerController.GetComponentInParent<StatusEffectSystem>();
        }

        if (statusEffectSystem == null)
        {
            statusEffectSystem = FindAnyObjectByType<StatusEffectSystem>();
        }
    }

    private void OnEnable()
    {
        hasCachedPortraitState = false;
        lastDisplayedBulletType = (BulletType)(-1);
        wasCastingQ = false;
        interruptFeedbackTimer = 0f;

        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted += HandleActionInterrupted;
        }

        if (statusEffectSystem != null)
        {
            statusEffectSystem.OnStatusDamageTick += HandleStatusDamageTick;
        }

        ResetQBarImmediate();
    }

    private void OnDisable()
    {
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted -= HandleActionInterrupted;
        }

        if (statusEffectSystem != null)
        {
            statusEffectSystem.OnStatusDamageTick -= HandleStatusDamageTick;
        }

        if (interruptRoutine != null)
        {
            StopCoroutine(interruptRoutine);
            interruptRoutine = null;
        }
        RestoreQBarPosition();
        ClearAllStatusIconViews();
    }

    private void HandleStatusDamageTick(float damage, StatusEffectType type, string source)
    {
        string label = string.IsNullOrWhiteSpace(source) ? type.ToString() : $"{type}({source})";
        Vector3 worldPos = statusEffectSystem != null ? statusEffectSystem.transform.position : transform.position;
        RecordDamageAndShowNumber(damage, label, worldPos, isStatusEffect: true);
    }

    /// <summary>
    /// 記錄傷害到 10 秒視窗並顯示浮動傷害數字
    /// </summary>
    public void RecordDamageAndShowNumber(float damage, string source, Vector3 worldPosition, bool isStatusEffect = false)
    {
        if (damage <= 0f) return;

        string cleanSource = string.IsNullOrWhiteSpace(source) ? "Unknown" : source;
        recentDamageRecords.Enqueue(new DamageRecordEntry
        {
            timestamp = Time.time,
            amount = damage,
            source = cleanSource
        });

        Recalculate10SecDpsAndBreakdown();
        SpawnDamageNumber(damage, worldPosition, isStatusEffect ? statusDamageColor : normalDamageColor);
    }

    public void ClearDpsStats()
    {
        recentDamageRecords.Clear();
        sourceDamageTotals.Clear();
        cachedBreakdownList.Clear();
        totalDamage10Sec = 0f;
        UpdateDpsTextsUI();
    }

    private void Recalculate10SecDpsAndBreakdown()
    {
        float cutoff = Time.time - DpsWindowSeconds;
        while (recentDamageRecords.Count > 0 && recentDamageRecords.Peek().timestamp < cutoff)
        {
            recentDamageRecords.Dequeue();
        }

        sourceDamageTotals.Clear();
        totalDamage10Sec = 0f;

        foreach (DamageRecordEntry entry in recentDamageRecords)
        {
            totalDamage10Sec += entry.amount;
            if (sourceDamageTotals.TryGetValue(entry.source, out float prev))
            {
                sourceDamageTotals[entry.source] = prev + entry.amount;
            }
            else
            {
                sourceDamageTotals[entry.source] = entry.amount;
            }
        }

        cachedBreakdownList.Clear();
        foreach (var kv in sourceDamageTotals)
        {
            float pct = totalDamage10Sec > 0.0001f ? (kv.Value / totalDamage10Sec) * 100f : 0f;
            cachedBreakdownList.Add(new DamageSourceShare
            {
                sourceName = kv.Key,
                damage = kv.Value,
                percentage = pct
            });
        }

        cachedBreakdownList.Sort((a, b) => b.damage.CompareTo(a.damage));
        UpdateDpsTextsUI();
    }

    private void UpdateDpsTextsUI()
    {
        if (legacyDpsText != null)
        {
            legacyDpsText.text = $"10s DPS: {Dps10Sec:F1} (Total: {totalDamage10Sec:F0})";
        }
        if (legacyBreakdownText != null)
        {
            legacyBreakdownText.text = GetDamageBreakdownSummary();
        }
    }

    public string GetDamageBreakdownSummary()
    {
        if (cachedBreakdownList.Count == 0 || totalDamage10Sec <= 0.0001f)
        {
            return "無傷害紀錄";
        }

        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < cachedBreakdownList.Count; i++)
        {
            if (i > 0) sb.Append(" | ");
            DamageSourceShare item = cachedBreakdownList[i];
            sb.Append($"{item.sourceName}:{item.damage:F0}({item.percentage:F0}%)");
        }
        return sb.ToString();
    }

    public void SpawnDamageNumber(float amount, Vector3 worldPosition, Color color)
    {
        if (amount <= 0f) return;
        EnsureDamageNumberContainer();
        if (damageNumberContainer == null) return;

        Camera cam = Camera.main;
        Vector2 anchoredPos;
        if (cam != null)
        {
            Vector3 screenPos = cam.WorldToScreenPoint(worldPosition + new Vector3(
                UnityEngine.Random.Range(-0.25f, 0.25f),
                0.8f,
                0f
            ));
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                damageNumberContainer,
                screenPos,
                damageNumberContainer.GetComponentInParent<Canvas>()?.renderMode == RenderMode.ScreenSpaceOverlay ? null : cam,
                out anchoredPos
            );
        }
        else
        {
            anchoredPos = Vector2.zero;
        }

        GameObject go;
        Text txt;
        if (damageNumberPrefab != null)
        {
            go = Instantiate(damageNumberPrefab, damageNumberContainer);
            txt = go.GetComponentInChildren<Text>(true);
        }
        else
        {
            go = new GameObject("DamageNumberPopup", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(damageNumberContainer, false);
            txt = go.GetComponent<Text>();
            Font defaultFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (defaultFont != null) txt.font = defaultFont;
            txt.fontSize = 22;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.raycastTarget = false;
        }

        RectTransform rt = go.GetComponent<RectTransform>();
        if (rt != null)
        {
            rt.anchoredPosition = anchoredPos;
        }

        if (txt != null)
        {
            txt.text = Mathf.RoundToInt(amount).ToString();
            txt.color = color;
        }

        StartCoroutine(AnimateDamageNumberRoutine(go, rt, txt, color));
    }

    private IEnumerator AnimateDamageNumberRoutine(GameObject go, RectTransform rt, Text txt, Color baseColor)
    {
        float elapsed = 0f;
        float duration = Mathf.Max(0.15f, damageNumberLifetime);
        Vector2 startPos = rt != null ? rt.anchoredPosition : Vector2.zero;

        while (elapsed < duration)
        {
            if (go == null) yield break;
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            if (rt != null)
            {
                rt.anchoredPosition = startPos + new Vector2(0f, damageNumberFloatSpeed * elapsed);
            }
            if (txt != null)
            {
                Color c = baseColor;
                c.a = Mathf.Lerp(1f, 0f, t);
                txt.color = c;
            }
            yield return null;
        }

        if (go != null)
        {
            Destroy(go);
        }
    }

    private void Update()
    {
        UpdateDynamicHealthUI();
        UpdatePortraitOrderAndCooldownUI();
        UpdateHealDiamondsUI();
        UpdateAmmoSlotsUI();
        UpdateQCastAndInterruptUI();
        UpdateStatusEffectsUI();

        if (recentDamageRecords.Count > 0)
        {
            Recalculate10SecDpsAndBreakdown();
        }
    }

    /// <summary>
    /// 同步狀態效果圖示：觸發顯示、疊層與剩餘時間更新、結束或清除時自動移除
    /// </summary>
    private void UpdateStatusEffectsUI()
    {
        if (statusIconContainer == null || statusIconPrefab == null) return;

        if (statusEffectSystem == null)
        {
            ResolveStatusEffectSystem();
        }

        IReadOnlyList<ActiveStatusEffect> effects = statusEffectSystem != null
            ? statusEffectSystem.ActiveEffects
            : null;

        if (effects == null || effects.Count == 0)
        {
            if (activeStatusViews.Count > 0)
            {
                ClearAllStatusIconViews();
            }
            return;
        }

        // 1. 建立或更新目前生效中的狀態效果圖示
        for (int i = 0; i < effects.Count; i++)
        {
            ActiveStatusEffect eff = effects[i];
            if (eff == null || eff.RemainingDuration <= 0f || eff.Stacks <= 0) continue;

            if (!activeStatusViews.TryGetValue(eff.Type, out StatusIconSlotView view) || view == null || view.root == null)
            {
                view = CreateStatusIconSlotView(eff.Type);
                if (view == null) continue;
                activeStatusViews[eff.Type] = view;
            }

            ApplyStatusEffectDataToView(view, eff);
        }

        // 2. 移除已結束或已不存在的狀態效果圖示
        statusKeysToRemove.Clear();
        foreach (var pair in activeStatusViews)
        {
            bool stillActive = false;
            for (int i = 0; i < effects.Count; i++)
            {
                ActiveStatusEffect eff = effects[i];
                if (eff != null && eff.Type == pair.Key && eff.RemainingDuration > 0f && eff.Stacks > 0)
                {
                    stillActive = true;
                    break;
                }
            }

            if (!stillActive)
            {
                statusKeysToRemove.Add(pair.Key);
            }
        }

        for (int i = 0; i < statusKeysToRemove.Count; i++)
        {
            StatusEffectType key = statusKeysToRemove[i];
            if (activeStatusViews.TryGetValue(key, out StatusIconSlotView view))
            {
                if (view != null && view.root != null)
                {
                    Destroy(view.root);
                }
                activeStatusViews.Remove(key);
            }
        }
    }

    private StatusIconSlotView CreateStatusIconSlotView(StatusEffectType effectType)
    {
        GameObject instance = Instantiate(statusIconPrefab, statusIconContainer);
        instance.SetActive(true);

        StatusIconSlotView view = new StatusIconSlotView
        {
            root = instance
        };

        Image[] images = instance.GetComponentsInChildren<Image>(true);
        foreach (Image img in images)
        {
            if (img.gameObject == instance && view.iconImage == null)
            {
                view.iconImage = img;
            }
            else if (img.type == Image.Type.Filled && view.durationMaskImage == null)
            {
                view.durationMaskImage = img;
            }
            else if (view.iconImage == null)
            {
                view.iconImage = img;
            }
        }

        // 收集所有 Legacy Text 與 TextMeshProUGUI，優先依名稱（Stack / Timer）分配
        Text[] legacyTexts = instance.GetComponentsInChildren<Text>(true);
        List<Component> tmpTexts = new List<Component>();
        Component[] comps = instance.GetComponentsInChildren<Component>(true);
        foreach (Component c in comps)
        {
            if (c != null && c.GetType().Name == "TextMeshProUGUI")
            {
                tmpTexts.Add(c);
            }
        }

        foreach (Text t in legacyTexts)
        {
            string n = t.gameObject.name.ToLowerInvariant();
            if (n.Contains("timer") || n.Contains("time") || n.Contains("sec") || n.Contains("duration"))
            {
                if (view.legacyTimerText == null) view.legacyTimerText = t;
            }
            else if (n.Contains("stack") || n.Contains("count") || n.Contains("layer"))
            {
                if (view.legacyStackText == null) view.legacyStackText = t;
            }
        }

        foreach (Component tmp in tmpTexts)
        {
            string n = tmp.gameObject.name.ToLowerInvariant();
            if (n.Contains("timer") || n.Contains("time") || n.Contains("sec") || n.Contains("duration"))
            {
                if (view.tmpTimerText == null) view.tmpTimerText = tmp;
            }
            else if (n.Contains("stack") || n.Contains("count") || n.Contains("layer"))
            {
                if (view.tmpStackText == null) view.tmpStackText = tmp;
            }
        }

        // 若有未依名稱配對到的文字元件，再依順序補位（先 Stack 再 Timer）
        foreach (Text t in legacyTexts)
        {
            if (t == view.legacyStackText || t == view.legacyTimerText) continue;
            if (view.legacyStackText == null) view.legacyStackText = t;
            else if (view.legacyTimerText == null) view.legacyTimerText = t;
        }

        foreach (Component tmp in tmpTexts)
        {
            if ((object)tmp == (object)view.tmpStackText || (object)tmp == (object)view.tmpTimerText) continue;
            if ((object)view.tmpStackText == null) view.tmpStackText = tmp;
            else if ((object)view.tmpTimerText == null) view.tmpTimerText = tmp;
        }

        Sprite mappedSprite = FindStatusEffectSprite(effectType, out _);
        if (view.iconImage != null && mappedSprite != null)
        {
            view.iconImage.sprite = mappedSprite;
            view.iconImage.enabled = true;
        }

        return view;
    }

    private void ApplyStatusEffectDataToView(StatusIconSlotView view, ActiveStatusEffect effect)
    {
        Sprite mappedSprite = FindStatusEffectSprite(effect.Type, out float maxHint);
        if (view.iconImage != null && mappedSprite != null)
        {
            view.iconImage.sprite = mappedSprite;
            view.iconImage.enabled = true;
        }

        float remaining = Mathf.Max(0f, effect.RemainingDuration);

        if (view.durationMaskImage != null)
        {
            float denom = maxHint > 0.01f ? maxHint : 25f;
            view.durationMaskImage.fillAmount = Mathf.Clamp01(remaining / denom);
        }

        // 更新疊層數（大於 1 層顯示 x2～x5）
        string stackLabel = effect.Stacks > 1 ? $"x{effect.Stacks}" : string.Empty;
        ApplyTextValue(view.legacyStackText, view.tmpStackText, stackLabel, !string.IsNullOrEmpty(stackLabel));

        // 更新剩餘秒數（例如 25s、24s...）
        int seconds = Mathf.CeilToInt(remaining);
        string timerLabel = seconds > 0 ? $"{seconds}s" : string.Empty;
        ApplyTextValue(view.legacyTimerText, view.tmpTimerText, timerLabel, seconds > 0);
    }

    private void ApplyTextValue(Text legacyText, object tmpText, string value, bool visible)
    {
        if (legacyText != null)
        {
            legacyText.text = value;
            legacyText.gameObject.SetActive(visible);
        }

        if (tmpText != null)
        {
            PropertyInfo textProp = tmpText.GetType().GetProperty("text");
            if (textProp != null && textProp.CanWrite)
            {
                textProp.SetValue(tmpText, value);
            }
            Component tmpComp = tmpText as Component;
            if (tmpComp != null)
            {
                tmpComp.gameObject.SetActive(visible);
            }
        }
    }

    private Sprite FindStatusEffectSprite(StatusEffectType type, out float maxDurationHint)
    {
        maxDurationHint = 25f;
        if (statusEffectSprites == null) return null;

        for (int i = 0; i < statusEffectSprites.Count; i++)
        {
            if (statusEffectSprites[i].effectType == type)
            {
                if (statusEffectSprites[i].maxDurationHint > 0.01f)
                {
                    maxDurationHint = statusEffectSprites[i].maxDurationHint;
                }
                return statusEffectSprites[i].icon;
            }
        }

        return null;
    }

    private void ClearAllStatusIconViews()
    {
        foreach (var pair in activeStatusViews)
        {
            if (pair.Value != null && pair.Value.root != null)
            {
                Destroy(pair.Value.root);
            }
        }
        activeStatusViews.Clear();
    }

    private void CacheQBarBasePosition()
    {
        RectTransform targetRect = GetQBarRectTransform();
        if (targetRect != null)
        {
            qBarBaseAnchoredPos = targetRect.anchoredPosition;
            hasQBarBasePos = true;
        }
    }

    private RectTransform GetQBarRectTransform()
    {
        if (qCastBarRoot != null)
        {
            return qCastBarRoot.GetComponent<RectTransform>();
        }
        if (qCastProgressSlider != null)
        {
            return qCastProgressSlider.GetComponent<RectTransform>();
        }
        return null;
    }

    private void RestoreQBarPosition()
    {
        RectTransform targetRect = GetQBarRectTransform();
        if (targetRect != null && hasQBarBasePos)
        {
            targetRect.anchoredPosition = qBarBaseAnchoredPos;
        }
    }

    private void ResetQBarImmediate()
    {
        if (qCastProgressSlider != null)
        {
            qCastProgressSlider.minValue = 0f;
            qCastProgressSlider.maxValue = 1f;
            qCastProgressSlider.value = 0f;
        }
        if (qCastFillImage != null)
        {
            if (qCastFillImage.type == Image.Type.Filled)
            {
                qCastFillImage.fillAmount = 0f;
            }
            qCastFillImage.color = qCastingColor;
        }
        if (qCastBarRoot != null)
        {
            qCastBarRoot.SetActive(false);
        }
        if (qInterruptFeedbackObject != null)
        {
            qInterruptFeedbackObject.SetActive(false);
        }
        RestoreQBarPosition();
    }

    private void HandleActionInterrupted(InterruptCause cause)
    {
        // 只要目前正在讀 Q，或是中斷原因為 HealQ，就觸發中斷視覺回饋並清掉讀條進度
        if (wasCastingQ || cause == InterruptCause.HealQ)
        {
            TriggerQInterruptFeedback(cause);
        }
    }

    /// <summary>
    /// 外部也可主動呼叫此方法觸發 Q 中斷視覺提示（不卡住 UI）
    /// </summary>
    public void TriggerQInterruptFeedback(InterruptCause cause = InterruptCause.HealQ)
    {
        wasCastingQ = false;
        interruptFeedbackTimer = Mathf.Max(0.15f, interruptFeedbackDuration);

        if (qCastProgressSlider != null)
        {
            qCastProgressSlider.value = 0f;
        }
        if (qCastFillImage != null)
        {
            if (qCastFillImage.type == Image.Type.Filled)
            {
                qCastFillImage.fillAmount = 0f;
            }
            qCastFillImage.color = qInterruptedColor;
        }
        if (qInterruptFeedbackObject != null)
        {
            qInterruptFeedbackObject.SetActive(true);
        }

        if (interruptRoutine != null)
        {
            StopCoroutine(interruptRoutine);
        }
        interruptRoutine = StartCoroutine(QInterruptFeedbackRoutine());
    }

    private IEnumerator QInterruptFeedbackRoutine()
    {
        float elapsed = 0f;
        RectTransform targetRect = GetQBarRectTransform();
        if (!hasQBarBasePos && targetRect != null)
        {
            qBarBaseAnchoredPos = targetRect.anchoredPosition;
            hasQBarBasePos = true;
        }

        while (elapsed < interruptFeedbackTimer)
        {
            elapsed += Time.unscaledDeltaTime;

            if (targetRect != null && hasQBarBasePos && interruptShakeIntensity > 0.01f)
            {
                float decay = 1f - Mathf.Clamp01(elapsed / interruptFeedbackTimer);
                float offsetX = Mathf.Sin(elapsed * 55f) * interruptShakeIntensity * decay;
                targetRect.anchoredPosition = qBarBaseAnchoredPos + new Vector2(offsetX, 0f);
            }

            yield return null;
        }

        RestoreQBarPosition();

        if (qInterruptFeedbackObject != null)
        {
            qInterruptFeedbackObject.SetActive(false);
        }
        if (qCastFillImage != null)
        {
            qCastFillImage.color = qCastingColor;
        }
        if (qCastBarRoot != null && !wasCastingQ)
        {
            qCastBarRoot.SetActive(false);
        }

        interruptRoutine = null;
    }

    /// <summary>
    /// 更新 Q 技能讀條進度與中斷狀態
    /// </summary>
    private void UpdateQCastAndInterruptUI()
    {
        bool isCasting = TryGetQCastProgress(out float progress01);

        if (isCasting)
        {
            wasCastingQ = true;
            interruptFeedbackTimer = 0f;
            if (interruptRoutine != null)
            {
                StopCoroutine(interruptRoutine);
                interruptRoutine = null;
                RestoreQBarPosition();
                if (qInterruptFeedbackObject != null)
                {
                    qInterruptFeedbackObject.SetActive(false);
                }
            }

            float clamped = Mathf.Clamp01(progress01);
            if (qCastBarRoot != null && !qCastBarRoot.activeSelf)
            {
                qCastBarRoot.SetActive(true);
            }
            if (qCastProgressSlider != null)
            {
                qCastProgressSlider.value = clamped;
            }
            if (qCastFillImage != null)
            {
                qCastFillImage.color = qCastingColor;
                if (qCastFillImage.type == Image.Type.Filled)
                {
                    qCastFillImage.fillAmount = clamped;
                }
            }
        }
        else
        {
            // 若前一幀還在讀條，但這一幀已停止且沒有收到明確中斷事件，也安全收尾避免卡住
            if (wasCastingQ)
            {
                wasCastingQ = false;
                if (qCastProgressSlider != null)
                {
                    qCastProgressSlider.value = 0f;
                }
                if (qCastFillImage != null && qCastFillImage.type == Image.Type.Filled)
                {
                    qCastFillImage.fillAmount = 0f;
                }
                if (interruptRoutine == null && qCastBarRoot != null)
                {
                    qCastBarRoot.SetActive(false);
                }
            }
        }
    }

    private bool TryGetQCastProgress(out float progress01)
    {
        progress01 = 0f;
        if (playerController == null) return false;

        Type t = playerController.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // 1. 優先找直接提供 0~1 進度的屬性或欄位
        string[] ratioNames = { "HealCastProgress", "QCastProgress", "CastProgress", "healCastProgress", "qCastProgress", "castProgress" };
        foreach (string name in ratioNames)
        {
            PropertyInfo p = t.GetProperty(name, flags);
            if (p != null && (p.PropertyType == typeof(float) || p.PropertyType == typeof(double)))
            {
                progress01 = Convert.ToSingle(p.GetValue(playerController));
                return progress01 > 0.0001f && progress01 < 0.9999f;
            }

            FieldInfo f = t.GetField(name, flags);
            if (f != null && (f.FieldType == typeof(float) || f.FieldType == typeof(double)))
            {
                progress01 = Convert.ToSingle(f.GetValue(playerController));
                return progress01 > 0.0001f && progress01 < 0.9999f;
            }
        }

        // 2. 次要找「計時器 / 總時長」組合
        string[] timerNames = { "healCastTimer", "qCastTimer", "castTimer" };
        string[] durationNames = { "healCastDuration", "qCastDuration", "castDuration" };
        foreach (string tName in timerNames)
        {
            FieldInfo tf = t.GetField(tName, flags);
            if (tf == null) continue;

            float timer = Convert.ToSingle(tf.GetValue(playerController));
            if (timer <= 0.0001f) continue;

            foreach (string dName in durationNames)
            {
                FieldInfo df = t.GetField(dName, flags);
                if (df == null) continue;

                float duration = Convert.ToSingle(df.GetValue(playerController));
                if (duration > 0.0001f)
                {
                    progress01 = Mathf.Clamp01(timer / duration);
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 固定顯示主角血條（雙模式共用單一血條）
    /// </summary>
    private void UpdateDynamicHealthUI()
    {
        if (mainHPSlider == null || playerController == null) return;

        mainHPSlider.maxValue = playerController.MaxHealth;
        mainHPSlider.value = playerController.CurrentHealth;

        if (mainFillImage != null)
        {
            mainFillImage.color = playerHPColor;
        }
    }

    /// <summary>
    /// 收回狀態主角在前、放出狀態夥伴在前，並同步亮框與切換冷卻遮罩
    /// </summary>
    private void UpdatePortraitOrderAndCooldownUI()
    {
        if (switchManager == null) return;

        bool isDeployed = switchManager.currentState == GameControlState.Deployed;

        if (!hasCachedPortraitState || lastDeployedState != isDeployed)
        {
            ApplyPortraitOrderAndHighlight(isDeployed);
            hasCachedPortraitState = true;
            lastDeployedState = isDeployed;
        }

        float switchCooldownRatio = TryGetSwitchCooldownRatio(switchManager);
        if (playerCooldownMask != null)
        {
            playerCooldownMask.fillAmount = switchCooldownRatio;
            playerCooldownMask.enabled = switchCooldownRatio > 0.001f;
        }
        if (partnerCooldownMask != null)
        {
            partnerCooldownMask.fillAmount = switchCooldownRatio;
            partnerCooldownMask.enabled = switchCooldownRatio > 0.001f;
        }
    }

    private void ApplyPortraitOrderAndHighlight(bool isDeployed)
    {
        if (playerPortraitRoot != null && partnerPortraitRoot != null)
        {
            if (isDeployed)
            {
                partnerPortraitRoot.anchoredPosition = frontPortraitAnchoredPos;
                partnerPortraitRoot.localScale = Vector3.one * frontPortraitScale;
                partnerPortraitRoot.SetAsLastSibling();

                playerPortraitRoot.anchoredPosition = backPortraitAnchoredPos;
                playerPortraitRoot.localScale = Vector3.one * backPortraitScale;
                playerPortraitRoot.SetAsFirstSibling();
            }
            else
            {
                playerPortraitRoot.anchoredPosition = frontPortraitAnchoredPos;
                playerPortraitRoot.localScale = Vector3.one * frontPortraitScale;
                playerPortraitRoot.SetAsLastSibling();

                partnerPortraitRoot.anchoredPosition = backPortraitAnchoredPos;
                partnerPortraitRoot.localScale = Vector3.one * backPortraitScale;
                partnerPortraitRoot.SetAsFirstSibling();
            }
        }

        if (playerHighlightFrame != null)
        {
            playerHighlightFrame.enabled = !isDeployed;
        }
        if (partnerHighlightFrame != null)
        {
            partnerHighlightFrame.enabled = isDeployed;
        }
    }

    /// <summary>
    /// 更新左上角 3 顆菱形回復次數顯示
    /// </summary>
    private void UpdateHealDiamondsUI()
    {
        if (healDiamondImages == null || healDiamondImages.Length == 0) return;

        int charges = TryGetHealCharges(playerController);
        for (int i = 0; i < healDiamondImages.Length; i++)
        {
            Image diamond = healDiamondImages[i];
            if (diamond == null) continue;

            bool available = i < charges;
            diamond.color = available ? diamondAvailableColor : diamondUsedColor;
        }
    }

    /// <summary>
    /// 更新左下角子彈槽：當前彈種進大圈，其餘子彈進小圈
    /// </summary>
    private void UpdateAmmoSlotsUI()
    {
        if (playerShooting == null) return;

        BulletType currentType = GetEffectiveBulletType(playerShooting);
        if (currentType == lastDisplayedBulletType) return;
        lastDisplayedBulletType = currentType;

        Sprite activeSprite = GetSpriteForBulletType(currentType);
        if (activeAmmoSlotIcon != null)
        {
            activeAmmoSlotIcon.sprite = activeSprite;
            activeAmmoSlotIcon.enabled = activeSprite != null;
        }
        if (activeAmmoSlotFrame != null)
        {
            activeAmmoSlotFrame.color = activeSlotHighlightColor;
        }

        BulletType[] allTypes = { BulletType.Normal, BulletType.Ground };
        int smallSlotIndex = 0;

        for (int i = 0; i < allTypes.Length; i++)
        {
            if (allTypes[i] == currentType) continue;
            if (secondaryAmmoSlotIcons == null || smallSlotIndex >= secondaryAmmoSlotIcons.Length) break;

            Image smallIcon = secondaryAmmoSlotIcons[smallSlotIndex];
            if (smallIcon != null)
            {
                Sprite subSprite = GetSpriteForBulletType(allTypes[i]);
                smallIcon.sprite = subSprite;
                smallIcon.enabled = subSprite != null;
            }

            if (secondaryAmmoSlotFrames != null && smallSlotIndex < secondaryAmmoSlotFrames.Length && secondaryAmmoSlotFrames[smallSlotIndex] != null)
            {
                secondaryAmmoSlotFrames[smallSlotIndex].color = inactiveSlotColor;
            }

            smallSlotIndex++;
        }
    }

    private BulletType GetEffectiveBulletType(PlayerShooting shooting)
    {
        BulletType rawType = BulletType.Normal;
        FieldInfo f = shooting.GetType().GetField(
            "currentBulletType",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        );
        if (f != null && f.FieldType == typeof(BulletType))
        {
            rawType = (BulletType)f.GetValue(shooting);
        }

        if (rawType == BulletType.Ground)
        {
            return rawType;
        }

        if (shooting.CurrentFormationState == FormationState.Ready)
        {
            return BulletType.Ground;
        }

        return BulletType.Normal;
    }

    private Sprite GetSpriteForBulletType(BulletType type)
    {
        switch (type)
        {
            case BulletType.Ground:
                return formationBulletIcon;
            case BulletType.Normal:
            default:
                return normalBulletIcon;
        }
    }

    private float TryGetSwitchCooldownRatio(SwitchManager manager)
    {
        if (CooldownManager.Instance != null)
        {
            float remaining = CooldownManager.Instance.GetRemainingCooldown(SwitchCooldownKey);
            if (remaining > 0.0001f)
            {
                float duration = GetSwitchCooldownDuration(manager, SwitchCooldownKey);
                float ratio = duration > 0.0001f ? Mathf.Clamp01(remaining / duration) : 1f;
                return remainingRatioFill ? ratio : (1f - ratio);
            }
            return 0f;
        }

        if (manager == null) return 0f;
        Type t = manager.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        PropertyInfo ratioProp = t.GetProperty("SwitchCooldownRatio", flags) ?? t.GetProperty("CooldownRatio", flags);
        if (ratioProp != null && ratioProp.PropertyType == typeof(float))
        {
            return Mathf.Clamp01((float)ratioProp.GetValue(manager));
        }

        FieldInfo timerField = t.GetField("switchCooldownTimer", flags) ?? t.GetField("cooldownTimer", flags);
        FieldInfo durationField = t.GetField("switchCooldownDuration", flags) ?? t.GetField("cooldownDuration", flags);
        if (timerField != null && durationField != null)
        {
            float timer = Convert.ToSingle(timerField.GetValue(manager));
            float duration = Convert.ToSingle(durationField.GetValue(manager));
            if (duration > 0.0001f)
            {
                return Mathf.Clamp01(timer / duration);
            }
        }

        return 0f;
    }

    private float GetSwitchCooldownDuration(SwitchManager manager, string key)
    {
        if (CooldownManager.Instance != null)
        {
            Type cdType = CooldownManager.Instance.GetType();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo getDuration = cdType.GetMethod("GetCooldownDuration", flags)
                                  ?? cdType.GetMethod("GetTotalCooldown", flags);
            if (getDuration != null)
            {
                object result = getDuration.Invoke(CooldownManager.Instance, new object[] { key });
                if (result != null)
                {
                    float val = Convert.ToSingle(result);
                    if (val > 0.0001f) return val;
                }
            }
        }

        if (manager != null)
        {
            FieldInfo f = manager.GetType().GetField(
                "switchCooldown",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );
            if (f != null)
            {
                float val = Convert.ToSingle(f.GetValue(manager));
                if (val > 0.0001f) return val;
            }
        }

        return 1.5f;
    }

    private int TryGetHealCharges(PlayerController player)
    {
        if (player == null) return 3;
        Type t = player.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        string[] candidateNames = { "RemainingHealCharges", "HealCharges", "CurrentHealCharges", "remainingHealCharges", "healCharges" };
        foreach (string name in candidateNames)
        {
            PropertyInfo p = t.GetProperty(name, flags);
            if (p != null && (p.PropertyType == typeof(int) || p.PropertyType == typeof(float)))
            {
                return Mathf.Clamp(Convert.ToInt32(p.GetValue(player)), 0, 3);
            }

            FieldInfo f = t.GetField(name, flags);
            if (f != null && (f.FieldType == typeof(int) || f.FieldType == typeof(float)))
            {
                return Mathf.Clamp(Convert.ToInt32(f.GetValue(player)), 0, 3);
            }
        }

        return 3;
    }
}