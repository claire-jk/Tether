using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Tether.Boss
{
    public class BossUIController : MonoBehaviour
    {
        [Header("Boss 引用")]
        [SerializeField] private BossController bossController;

        [Header("UI 組件（右下角：名稱、上方血條、下方型態／韌性條）")]
        [SerializeField] private TMP_Text bossNameTextTMP;
        [SerializeField] private Text bossNameTextLegacy;
        [SerializeField] private Slider healthSlider;
        [SerializeField] private Slider angerSlider; // 保留欄位名稱相容既有 Inspector 綁定（顯示型態／韌性進度）
        [SerializeField] private Image angerFillImage; // 保留欄位名稱相容既有 Inspector 綁定（依型態切換顏色）
        [SerializeField] private CanvasGroup panelCanvasGroup;

        [Header("顯示設定")]
        [SerializeField] private string fallbackBossName = "BOSS";
        [SerializeField] private bool hideWhenNoBoss = false;

        [Header("4 型態顏色設定")]
        [SerializeField] private Color calmColor = new Color(0.5f, 0f, 0f);           // Calm
        [SerializeField] private Color berserkColor = new Color(0.1f, 0.2f, 0.5f);    // Berserk
        [SerializeField] private Color angryColor = new Color(1f, 0.1f, 0.1f);        // Angry
        [SerializeField] private Color breakdownColor = new Color(0.5f, 0.5f, 0.5f);  // Breakdown

        private void Awake()
        {
            if (bossController == null)
            {
                bossController = FindAnyObjectByType<BossController>();
            }
        }

        private void OnEnable()
        {
            if (bossController == null)
            {
                bossController = FindAnyObjectByType<BossController>();
            }

            if (bossController != null)
            {
                SubscribeBossEvents(bossController);
                RefreshBossName();
                SyncCurrentState();
                SetPanelVisible(true);
            }
            else if (hideWhenNoBoss)
            {
                SetPanelVisible(false);
            }
        }

        private void OnDisable()
        {
            if (bossController != null)
            {
                UnsubscribeBossEvents(bossController);
            }
        }

        public void SetBossController(BossController target)
        {
            if (bossController != null)
            {
                UnsubscribeBossEvents(bossController);
            }

            bossController = target;

            if (isActiveAndEnabled && bossController != null)
            {
                SubscribeBossEvents(bossController);
                RefreshBossName();
                SyncCurrentState();
                SetPanelVisible(true);
            }
            else if (hideWhenNoBoss)
            {
                SetPanelVisible(false);
            }
        }

        private void SubscribeBossEvents(BossController boss)
        {
            boss.OnHealthChanged += UpdateHealthUI;
            boss.OnPoiseChanged += UpdatePoiseSliderUI;
            boss.OnFormChanged += HandleFormChanged;
        }

        private void UnsubscribeBossEvents(BossController boss)
        {
            boss.OnHealthChanged -= UpdateHealthUI;
            boss.OnPoiseChanged -= UpdatePoiseSliderUI;
            boss.OnFormChanged -= HandleFormChanged;
        }

        private void RefreshBossName()
        {
            string displayName = fallbackBossName;
            if (bossController != null && !string.IsNullOrWhiteSpace(bossController.gameObject.name))
            {
                displayName = bossController.gameObject.name;
            }

            if (bossNameTextTMP != null)
            {
                bossNameTextTMP.text = displayName;
            }
            if (bossNameTextLegacy != null)
            {
                bossNameTextLegacy.text = displayName;
            }
        }

        private void SyncCurrentState()
        {
            if (bossController == null) return;

            if (healthSlider != null && healthSlider.minValue == 0f && healthSlider.maxValue == 0f)
            {
                healthSlider.minValue = 0f;
                healthSlider.maxValue = 1f;
            }
            if (angerSlider != null && angerSlider.minValue == 0f && angerSlider.maxValue == 0f)
            {
                angerSlider.minValue = 0f;
                angerSlider.maxValue = 1f;
            }

            UpdateHealthUI(bossController.CurrentHealth, bossController.MaxHealth);
            UpdatePoiseSliderUI(bossController.CurrentPoise, bossController.MaxPoise);
            ApplyFormColor(bossController.CurrentForm);
        }

        private void UpdateHealthUI(float current, float max)
        {
            if (healthSlider == null) return;

            healthSlider.value = max > 0.0001f ? Mathf.Clamp01(current / max) : 0f;
        }

        private void UpdatePoiseSliderUI(float current, float max)
        {
            if (angerSlider == null) return;

            angerSlider.value = max > 0.0001f ? Mathf.Clamp01(current / max) : 0f;
        }

        private void HandleFormChanged(BossFormType previousForm, BossFormType currentForm)
        {
            ApplyFormColor(currentForm);
        }

        private void ApplyFormColor(BossFormType form)
        {
            if (angerFillImage == null) return;

            switch (form)
            {
                case BossFormType.Calm:
                    angerFillImage.color = calmColor;
                    break;
                case BossFormType.Berserk:
                    angerFillImage.color = berserkColor;
                    break;
                case BossFormType.Angry:
                    angerFillImage.color = angryColor;
                    break;
                case BossFormType.Breakdown:
                    angerFillImage.color = breakdownColor;
                    break;
            }
        }

        private void SetPanelVisible(bool visible)
        {
            if (panelCanvasGroup != null)
            {
                panelCanvasGroup.alpha = visible ? 1f : 0f;
                panelCanvasGroup.interactable = visible;
                panelCanvasGroup.blocksRaycasts = visible;
            }
            else
            {
                gameObject.SetActive(visible);
            }
        }
    }
}