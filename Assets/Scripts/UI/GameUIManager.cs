using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using Tether.Player;

public class GameUIManager : MonoBehaviour
{
    private const string SwitchCooldownKey = "Switch_E";

    [Header("核心引用")]
    [SerializeField] private SwitchManager switchManager;
    [SerializeField] private PartnerController partnerController;
    [SerializeField] private PlayerController playerController;
    [SerializeField] private PlayerShooting playerShooting;

    [Header("左上 HUD：雙頭像、血條與 3 菱形回復次數")]
    [Tooltip("主要血條 Slider（放出的時候顯示夥伴血量，收回的時候顯示主角血量）")]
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

    [Header("三種子彈圖示（普攻彈 / 陣勢彈 / 治療彈）")]
    [SerializeField] private Sprite normalBulletIcon;
    [SerializeField] private Sprite formationBulletIcon;
    [SerializeField] private Sprite healBulletIcon;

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

    [Header("顏色設定")]
    [SerializeField] private Color playerHPColor = Color.green;   // 主角血條顏色
    [SerializeField] private Color partnerHPColor = Color.cyan;    // 夥伴正常血條顏色
    [SerializeField] private Color disabledColor = Color.gray;     // 夥伴停機血條顏色
    [SerializeField] private Color activeSlotHighlightColor = Color.white;
    [SerializeField] private Color inactiveSlotColor = new Color(0.75f, 0.75f, 0.75f, 0.85f);

    private bool hasCachedPortraitState = false;
    private bool lastDeployedState = false;
    private BulletType lastDisplayedBulletType = (BulletType)(-1);

    // Q 讀條與中斷狀態快取
    private bool wasCastingQ = false;
    private float interruptFeedbackTimer = 0f;
    private Vector2 qBarBaseAnchoredPos;
    private bool hasQBarBasePos = false;
    private Coroutine interruptRoutine;

    private void Awake()
    {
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

        CacheQBarBasePosition();
        ResetQBarImmediate();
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

        ResetQBarImmediate();
    }

    private void OnDisable()
    {
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted -= HandleActionInterrupted;
        }

        if (interruptRoutine != null)
        {
            StopCoroutine(interruptRoutine);
            interruptRoutine = null;
        }
        RestoreQBarPosition();
    }

    private void Update()
    {
        UpdateDynamicHealthUI();
        UpdatePortraitOrderAndCooldownUI();
        UpdateHealDiamondsUI();
        UpdateAmmoSlotsUI();
        UpdateQCastAndInterruptUI();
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
    /// 根據當前切換狀態（Deployed / Recalled）切換主要血條顯示
    /// </summary>
    private void UpdateDynamicHealthUI()
    {
        if (mainHPSlider == null || switchManager == null) return;

        if (switchManager.currentState == GameControlState.Deployed)
        {
            if (partnerController != null)
            {
                mainHPSlider.maxValue = partnerController.MaxHealth;
                mainHPSlider.value = partnerController.CurrentHealth;

                if (mainFillImage != null)
                {
                    mainFillImage.color = partnerController.IsDisabled ? disabledColor : partnerHPColor;
                }
            }
        }
        else
        {
            if (playerController != null)
            {
                mainHPSlider.maxValue = playerController.MaxHealth;
                mainHPSlider.value = playerController.CurrentHealth;

                if (mainFillImage != null)
                {
                    mainFillImage.color = playerHPColor;
                }
            }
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
    /// 更新左下角子彈槽：當前彈種進大圈，其餘兩種進雙小圈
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

        BulletType[] allTypes = { BulletType.Normal, BulletType.Ground, BulletType.Heal };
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

        if (rawType == BulletType.Heal || rawType == BulletType.Ground)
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
            case BulletType.Heal:
                return healBulletIcon;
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