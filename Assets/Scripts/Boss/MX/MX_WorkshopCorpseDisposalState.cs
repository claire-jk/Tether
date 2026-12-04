using UnityEngine;

namespace Tether.Boss
{
    public class MX_WorkshopCorpseDisposalState : MonoBehaviour
    {
        [SerializeField] private MX_WorkshopCorpseDisposal disposal;

        public string StateName => "MX_WorkshopCorpseDisposal";
        public bool IsActive => disposal != null && disposal.IsDisposing;

        private void Awake()
        {
            if (disposal == null)
            {
                disposal = GetComponent<MX_WorkshopCorpseDisposal>() ?? GetComponentInParent<MX_WorkshopCorpseDisposal>();
            }
        }

        public void EnterState() => disposal?.StartCorpseDisposal();
        public void ExitState() => disposal?.StopCorpseDisposal();
    }
}