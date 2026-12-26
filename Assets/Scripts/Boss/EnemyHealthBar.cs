using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class EnemyHealthBar : MonoBehaviour
{
    [Header("頭頂跟隨 UI 元素引用")]
    [SerializeField] private Slider healthSlider; // UI Slider
    [SerializeField] private Vector3 offset = new Vector3(0f, 2.5f, 0f); // 敵人頭頂偏移量

    [Header("右下 HUD 面板同步（可選：用於木樁或鎖定目標）")]
    [SerializeField] private bool syncToBottomRightHud = false;
    [SerializeField] private GameObject bottomRightPanelRoot;
    [SerializeField] private TMP_Text targetNameTextTMP;
    [SerializeField] private Text targetNameTextLegacy;
    [SerializeField] private Slider hudHealthSlider;
    [SerializeField] private Slider hudAngerSlider;
    [SerializeField] private Image hudAngerFillImage;
    [SerializeField] private string overrideTargetName = "";

    private const float HeadGap = 0.2f;
    private Transform targetEnemy;
    private Tether.Visual.RigVisual targetVisual;
    private float currentAngerRatio;

    /// <summary>
    /// 初始化血條與尺寸
    /// </summary>
    public void Setup(Transform enemyTransform, float maxHealth, float widthMultiplier = 1.5f)
    {
        targetEnemy = enemyTransform;
        targetVisual = enemyTransform != null ? enemyTransform.GetComponent<Tether.Visual.RigVisual>() : null;

        if (healthSlider != null)
        {
            healthSlider.maxValue = maxHealth;
            healthSlider.value = maxHealth;
        }

        // 動態根據敵人 Sprite 寬度調整血條 UI 寬度 (企劃要求 1.5 倍寬度)
        AdjustWidth(enemyTransform, widthMultiplier);

        if (syncToBottomRightHud)
        {
            if (bottomRightPanelRoot != null) bottomRightPanelRoot.SetActive(true);
            RefreshTargetName();
            SyncHudHealth(maxHealth, maxHealth);
            SyncHudAnger(0f);
        }
    }

    /// <summary>
    /// 更新當前血量 UI
    /// </summary>
    public void UpdateHealth(float currentHealth, float maxHealth)
    {
        if (healthSlider != null)
        {
            healthSlider.maxValue = maxHealth;
            healthSlider.value = currentHealth;
        }

        if (syncToBottomRightHud)
        {
            SyncHudHealth(currentHealth, maxHealth);
        }
    }

    /// <summary>
    /// 更新目標憤怒條比例（0 ~ 1），可由敵人或木樁邏輯呼叫
    /// </summary>
    public void UpdateAngerNormalized(float normalizedValue, Color? fillColor = null)
    {
        currentAngerRatio = Mathf.Clamp01(normalizedValue);
        if (hudAngerSlider != null)
        {
            hudAngerSlider.value = currentAngerRatio;
        }
        if (hudAngerFillImage != null && fillColor.HasValue)
        {
            hudAngerFillImage.color = fillColor.Value;
        }
    }

    public void HideHudPanel()
    {
        if (bottomRightPanelRoot != null)
        {
            bottomRightPanelRoot.SetActive(false);
        }
    }

    private void SyncHudHealth(float currentHealth, float maxHealth)
    {
        if (hudHealthSlider == null) return;
        hudHealthSlider.maxValue = maxHealth;
        hudHealthSlider.value = currentHealth;
    }

    private void SyncHudAnger(float normalizedValue)
    {
        currentAngerRatio = Mathf.Clamp01(normalizedValue);
        if (hudAngerSlider != null)
        {
            hudAngerSlider.value = currentAngerRatio;
        }
    }

    private void RefreshTargetName()
    {
        string displayName = !string.IsNullOrWhiteSpace(overrideTargetName)
            ? overrideTargetName
            : (targetEnemy != null ? targetEnemy.gameObject.name : string.Empty);

        if (targetNameTextTMP != null)
        {
            targetNameTextTMP.text = displayName;
        }
        if (targetNameTextLegacy != null)
        {
            targetNameTextLegacy.text = displayName;
        }
    }

    private void AdjustWidth(Transform enemy, float multiplier)
    {
        if (enemy == null) return;

        float enemyWidth = 1f;

        // 取得敵人本體或子物件的 SpriteRenderer 寬度
        SpriteRenderer sr = enemy.GetComponentInChildren<SpriteRenderer>();
        if (sr != null)
        {
            enemyWidth = sr.bounds.size.x;
        }

        // 調整 RectTransform 的大小
        RectTransform rectTransform = GetComponent<RectTransform>();
        if (rectTransform != null)
        {
            // 將世界寬度乘上記錄的倍數 (再乘 100 轉為 UI 像素單位)
            float targetWidth = enemyWidth * multiplier * 100f;
            rectTransform.sizeDelta = new Vector2(targetWidth, rectTransform.sizeDelta.y);
        }
    }

    private void LateUpdate()
    {
        // 實時跟隨目標位置
        if (targetEnemy != null)
        {
            Vector3 barOffset = offset;
            // 有綁骨外觀時貼在頭頂上方，角色大小改了也不用重調
            if (targetVisual != null && targetVisual.HeadTopY > 0f) barOffset.y = targetVisual.HeadTopY + HeadGap;
            transform.position = targetEnemy.position + barOffset;

            // 確保血條不隨目標翻轉 (保持水平與正向)
            transform.rotation = Quaternion.identity;
        }
    }
}