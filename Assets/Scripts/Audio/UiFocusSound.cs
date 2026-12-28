using UnityEngine;
using UnityEngine.EventSystems;

namespace Tether.Audio
{
    /// <summary>滑鼠移到按鈕或用方向鍵選到時出聲；由 CombatAudio 自動加到所有按鈕。</summary>
    public class UiFocusSound : MonoBehaviour, IPointerEnterHandler, ISelectHandler
    {
        public void OnPointerEnter(PointerEventData eventData) => GameAudio.Play(Sfx.UI_Move);

        public void OnSelect(BaseEventData eventData)
        {
            // 滑鼠點下去也會觸發選取，那時交給確認音
            if (!(eventData is PointerEventData)) GameAudio.Play(Sfx.UI_Move);
        }
    }
}
