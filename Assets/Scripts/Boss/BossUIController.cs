using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Tether.Boss
{
    public class BossUIController : MonoBehaviour
    {
        [Header("Boss 引用")]
        [SerializeField] private BossController bossController;

        [Header("UI 組件（右下角：名稱、上方血條、下方憤怒條）")]
        [SerializeField] private TMP_Text bossNameTextTMP;
        [SerializeField] private Text bossNameTextLegacy;
        [SerializeField] private Slider healthSlider;
        [SerializeField] private Slider angerSlider;
        [SerializeField] private Image angerFillImage; // 憤怒條填滿顏色
        [SerializeField] private CanvasGroup panelCanvasGroup;

        [Header("顯示設定")]
        [SerializeField] private string fallbackBossName = "BOSS";
        [SerializeField] private bool hideWhenNoBoss = false;

        [Header("4 階段顏色設定")]
        [SerializeField] private Color calmColor = new Color(0.5f, 0f, 0f);         // 暗紅
        [SerializeField] private Color berserkColor = new Color(0.1f, 0.2f, 0.5f);  // 藍黑
        [SerializeField] private Color angryColor = new Color(1f, 0.1f, 0.1f);      // 亮紅
        [SerializeField] private Color breakdownColor = new Color(0.5f, 0.5f, 0.5f); // 灰碎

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
                bossController.OnHealthChanged += UpdateHealthUI;
                bossController.OnAngerChanged += UpdateAngerUI;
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
                bossController.OnHealthChanged -= UpdateHealthUI;
                bossController.OnAngerChanged -= UpdateAngerUI;
            }
        }

        public void SetBossController(BossController target)
        {
            if (bossController != null)
            {
                bossController.OnHealthChanged -= UpdateHealthUI;
                bossController.OnAngerChanged -= UpdateAngerUI;
            }

            bossController = target;

            if (isActiveAndEnabled && bossController != null)
            {
                bossController.OnHealthChanged += UpdateHealthUI;
                bossController.OnAngerChanged += UpdateAngerUI;
                RefreshBossName();
                SyncCurrentState();
                SetPanelVisible(true);
            }
            else if (hideWhenNoBoss)
            {
                SetPanelVisible(false);
            }
        }

        private void RefreshBossName()
        {
            string displayName = fallbackBossName;
            if (bossController != null)
            {
                if (!string.IsNullOrWhiteSpace(bossController.gameObject.name))
                {
                    displayName = bossController.gameObject.name;
                }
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

            // 若 BossController 有公開屬性可讀初始值，這裡可安全同步；否則等事件觸發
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
        }

        private void UpdateHealthUI(float current, float max)
        {
            if (healthSlider == null) return;

            healthSlider.value = max > 0.0001f ? Mathf.Clamp01(current / max) : 0f;
        }

        private void UpdateAngerUI(float current, float max, AngerPhase phase)
        {
            if (angerSlider != null)
            {
                angerSlider.value = max > 0.0001f ? Mathf.Clamp01(current / max) : 0f;
            }

            // 依據階段切換憤怒條顏色
            if (angerFillImage != null)
            {
                switch (phase)
                {
                    case AngerPhase.Calm:
                        angerFillImage.color = calmColor;
                        break;
                    case AngerPhase.Berserk:
                        angerFillImage.color = berserkColor;
                        break;
                    case AngerPhase.Angry:
                        angerFillImage.color = angryColor;
                        break;
                    case AngerPhase.Breakdown:
                        angerFillImage.color = breakdownColor;
                        break;
                }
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