using UnityEngine;
using UnityEngine.UI;

public class EnemyHealthBar : MonoBehaviour
{
    [Header("UI 元素引用")]
    [SerializeField] private Slider healthSlider; // UI Slider
    [SerializeField] private Vector3 offset = new Vector3(0f, 2.5f, 0f); // 敵人頭頂偏移量

    private Transform targetEnemy;

    /// <summary>
    /// 初始化血條與尺寸
    /// </summary>
    public void Setup(Transform enemyTransform, float maxHealth, float widthMultiplier = 1.5f)
    {
        targetEnemy = enemyTransform;

        if (healthSlider != null)
        {
            healthSlider.maxValue = maxHealth;
            healthSlider.value = maxHealth;
        }

        // 動態根據敵人 Sprite 寬度調整血條 UI 寬度 (企劃要求 1.5 倍寬度)
        AdjustWidth(enemyTransform, widthMultiplier);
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
    }

    private void AdjustWidth(Transform enemy, float multiplier)
    {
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
        // 實時跟隨 Boss 位置
        if (targetEnemy != null)
        {
            transform.position = targetEnemy.position + offset;

            // 確保血條不隨 Boss 翻轉 (保持水平與正向)
            transform.rotation = Quaternion.identity;
        }
    }
}