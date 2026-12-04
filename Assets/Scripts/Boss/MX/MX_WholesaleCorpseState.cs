using UnityEngine;

namespace Tether.Boss
{
    public class MX_WholesaleCorpseState : MonoBehaviour
    {
        [SerializeField] private MX_WholesaleCorpse wholesaleCorpse;

        public string StateName => "MX_WholesaleCorpse";
        public bool IsActive => wholesaleCorpse != null && wholesaleCorpse.IsSettling;

        private void Awake()
        {
            if (wholesaleCorpse == null)
            {
                wholesaleCorpse = GetComponent<MX_WholesaleCorpse>() ?? GetComponentInParent<MX_WholesaleCorpse>();
            }
        }

        public void EnterState() => wholesaleCorpse?.StartWholesaleSettlement();
        public void ExitState() => wholesaleCorpse?.StopWholesaleSettlement();
    }
}